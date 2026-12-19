using System.CommandLine;
using System.CommandLine.Invocation;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using InvoiceLint.Hints;
using InvoiceLint.Pdf.PdfPig;
using InvoiceLint.Rules;

namespace InvoiceLint.Cli;

/// <summary>The <c>invoicelint</c> command line. Exit codes: 0 all accepted, 1 any rejected, 2 usage or file error.</summary>
public static partial class CliApp
{
    public const int Accepted = 0;
    public const int Rejected = 1;
    public const int UsageError = 2;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr, CancellationToken ct = default)
    {
        var root = BuildCommand(stdout, stderr);
        var parsed = root.Parse(args);
        if (parsed.Errors.Count > 0)
        {
            foreach (var error in parsed.Errors)
                await stderr.WriteLineAsync(error.Message);
            await stderr.WriteLineAsync("Run 'invoicelint --help' for usage.");
            return UsageError;
        }
        return await parsed.InvokeAsync(new InvocationConfiguration { Output = stdout, Error = stderr }, ct);
    }

    private static RootCommand BuildCommand(TextWriter stdout, TextWriter stderr)
    {
        var files = new Argument<FileInfo[]>("files") { Description = "Invoice files: XML (UBL or CII) or ZUGFeRD / Factur-X PDF.", Arity = ArgumentArity.OneOrMore };
        var format = new Option<string>("--format") { Description = "Output format.", DefaultValueFactory = _ => "text" };
        format.AcceptOnlyFromAmong("text", "json");
        var reportDir = new Option<DirectoryInfo?>("--report-dir") { Description = "Write a KoSIT-style report (<name>-report.xml) per file into this directory." };

        var validate = new Command("validate", "Validate invoices against the XRechnung rules.") { files, format, reportDir };
        validate.SetAction((result, token) => ValidateAsync(
            result.GetValue(files)!, result.GetValue(format)!, result.GetValue(reportDir), stdout, stderr, token));

        var code = new Argument<string>("code") { Description = "Rule code, e.g. BR-DE-15." };
        var explain = new Command("explain", "Explain a rule in plain English.") { code };
        explain.SetAction(result =>
        {
            var rule = result.GetValue(code)!;
            stdout.WriteLine(RuleHints.Default.For(rule) ?? $"No hint yet for {rule}; see the KoSIT report message.");
            return Accepted;
        });

        var root = new RootCommand("Validate German e-invoices (XRechnung). Results mirror the KoSIT validator; this is not legal advice.")
        {
            validate,
            explain,
        };
        foreach (var option in root.Options.OfType<VersionOption>())
            option.Action = new PrintVersion(stdout);
        return root;
    }

    private static async Task<int> ValidateAsync(
        FileInfo[] files, string format, DirectoryInfo? reportDir, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        // The CLI is the composition root: it picks the PDF library; Core only knows IPdfAttachmentReader.
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { PdfAttachmentReader = new PdfPigAttachmentReader() });
        var results = new List<(FileInfo File, ValidationResult Result)>();
        var hadFileError = false;

        foreach (var file in files)
        {
            try
            {
                await using var stream = file.OpenRead();
                results.Add((file, await validator.ValidateAsync(stream, ct)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await stderr.WriteLineAsync($"Cannot read {file}: {e.Message}");
                hadFileError = true;
            }
        }

        if (reportDir is not null)
            await WriteReportsAsync(reportDir, results, ct);

        if (format == "json")
            await stdout.WriteLineAsync(JsonSerializer.Serialize(results.Select(r => JsonResult.From(r.Result)), Json));
        else
            foreach (var (file, result) in results)
                await WriteTextAsync(stdout, file, result);

        if (hadFileError)
            return UsageError;
        return results.All(r => r.Result.IsAccepted) ? Accepted : Rejected;
    }

    private static async Task WriteReportsAsync(DirectoryInfo dir, List<(FileInfo File, ValidationResult Result)> results, CancellationToken ct)
    {
        dir.Create();
        // Files from different folders can share a name; number the later ones instead of overwriting.
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, result) in results.Where(r => r.Result.ReportXml.Length > 0))
        {
            var stem = Path.GetFileNameWithoutExtension(file.Name);
            var name = stem + "-report.xml";
            for (var n = 2; !used.Add(name); n++)
                name = $"{stem}-{n}-report.xml";
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, name), result.ReportXml, ct);
        }
    }

    private static async Task WriteTextAsync(TextWriter stdout, FileInfo file, ValidationResult result)
    {
        var name = file.ToString();
        await stdout.WriteLineAsync(result.IsAccepted
            ? $"✔ ACCEPTED {name} ({result.ScenarioName})"
            : $"✖ REJECTED {name}" + (result.ScenarioName is null ? "" : $" ({result.ScenarioName})"));

        var codeWidth = result.Findings.Select(f => f.Code.Length).DefaultIfEmpty(0).Max();
        foreach (var finding in result.Findings)
        {
            var line = finding.Line is { } n ? $"line {n}" : "";
            await stdout.WriteLineAsync($"  {SeverityLabel(finding.Severity),-7} {finding.Code.PadRight(codeWidth)}  {line,-9} {Whitespace().Replace(finding.Message, " ").Trim()}");
            if (finding.Hint is not null)
                await stdout.WriteLineAsync($"          hint: {finding.Hint}");
        }
    }

    private static string SeverityLabel(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Error => "error",
        FindingSeverity.Warning => "warning",
        _ => "info",
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    private sealed record JsonResult(bool IsAccepted, string? ScenarioName, IReadOnlyList<Finding> Findings, string RulePackVersion)
    {
        public static JsonResult From(ValidationResult r) => new(r.IsAccepted, r.ScenarioName, r.Findings, r.RulePackVersion);
    }

    private sealed class PrintVersion(TextWriter stdout) : SynchronousCommandLineAction
    {
        public override int Invoke(ParseResult parseResult)
        {
            var informational = typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            stdout.WriteLine($"invoicelint {informational.Split('+')[0]} (rules {RulePack.LoadDefault().Version})");
            return Accepted;
        }
    }
}
