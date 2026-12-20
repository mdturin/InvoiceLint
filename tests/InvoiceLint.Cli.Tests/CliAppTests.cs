using System.Text.Json;
using InvoiceLint.Cli;
using InvoiceLint.Hints;

namespace InvoiceLint.Cli.Tests;

public class CliAppTests
{
    private static readonly string Root = FindRepoRoot();
    private static readonly string Valid = Path.Combine(Root, "tests", "corpus", "kosit", "business-cases", "standard", "01.01a-INVOICE_ubl.xml");
    private static readonly string NoBuyerReference = Path.Combine(Root, "tests", "corpus", "generated", "ubl-no-buyer-reference.xml");

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await CliApp.RunAsync(args, stdout, stderr, TestContext.Current.CancellationToken);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public async Task Validate_Valid_Exit0AndAccepted()
    {
        var (exit, output, error) = await Run("validate", Valid);

        Assert.True(exit == 0, $"exit {exit}\n{output}\n{error}");
        Assert.Contains("ACCEPTED", output);
        Assert.Contains("EN16931 XRechnung (UBL Invoice)", output);
    }

    [Fact]
    public async Task Validate_Invalid_Exit1AndListsBrDe15()
    {
        var (exit, output, _) = await Run("validate", NoBuyerReference);

        Assert.Equal(1, exit);
        Assert.Contains("REJECTED", output);
        Assert.Matches(@"error\s+BR-DE-15", output);
    }

    [Fact]
    public async Task Validate_MissingFile_Exit2()
    {
        var (exit, _, error) = await Run("validate", Path.Combine(Root, "does-not-exist.xml"));

        Assert.Equal(2, exit);
        Assert.Contains("does-not-exist.xml", error);
    }

    [Fact]
    public async Task Validate_ZugferdPdf_Exit0AndAcceptedAsCii()
    {
        var cii = File.ReadAllBytes(Path.Combine(Root, "tests", "corpus", "kosit", "business-cases", "standard", "01.01a-INVOICE_uncefact.xml"));
        var pdf = Path.Combine(Directory.CreateTempSubdirectory("invoicelint-cli-").FullName, "invoice.pdf");
        File.WriteAllBytes(pdf, InvoiceLint.Pdf.Tests.TestPdf.With(new InvoiceLint.Pdf.Tests.TestPdf.File("factur-x.xml", cii, Compress: true)));

        var (exit, output, error) = await Run("validate", pdf);

        Assert.True(exit == 0, $"exit {exit}\n{output}\n{error}");
        Assert.Contains("ACCEPTED", output);
        Assert.Contains("EN16931 XRechnung (CII)", output);
    }

    // #10: this CLI test runs in parallel with CliReportNameTests, so two validators race in one process.
    [Fact]
    public async Task Validate_CiiXml_Exit0AndAccepted()
    {
        var (exit, output, error) = await Run("validate", Path.Combine(Root, "tests", "corpus", "kosit", "business-cases", "standard", "01.01a-INVOICE_uncefact.xml"));

        Assert.True(exit == 0, $"exit {exit}\n{output}\n{error}");
        Assert.Contains("ACCEPTED", output);
    }

    [Fact]
    public async Task Validate_Json_IsParseableAndHasFindings()
    {
        var (exit, output, _) = await Run("validate", NoBuyerReference, "--format", "json");

        Assert.Equal(1, exit);
        using var json = JsonDocument.Parse(output);
        var result = Assert.Single(json.RootElement.EnumerateArray());
        Assert.False(result.GetProperty("isAccepted").GetBoolean());
        Assert.False(result.TryGetProperty("reportXml", out _));
        Assert.Contains(result.GetProperty("findings").EnumerateArray(), f => f.GetProperty("code").GetString() == "BR-DE-15");
    }

    [Fact]
    public async Task Validate_NoReportDir_WritesNoFiles()
    {
        var dir = Directory.CreateTempSubdirectory("invoicelint-cli-").FullName;
        var file = Path.Combine(dir, "invoice.xml");
        File.Copy(Valid, file);

        await Run("validate", file);

        Assert.Equal([file], Directory.GetFileSystemEntries(dir));
    }

    [Fact]
    public async Task Validate_ReportDir_WritesVarlReport()
    {
        var dir = Directory.CreateTempSubdirectory("invoicelint-cli-").FullName;

        await Run("validate", Valid, "--report-dir", dir);

        var report = Path.Combine(dir, "01.01a-INVOICE_ubl-report.xml");
        Assert.True(File.Exists(report));
        Assert.Contains("http://www.xoev.de/de/validator/varl/1", File.ReadAllText(report));
    }

    [Fact]
    public async Task Explain_Known_PrintsHint()
    {
        var (exit, output, _) = await Run("explain", "BR-DE-15");

        Assert.Equal(0, exit);
        Assert.Equal(RuleHints.Default.For("BR-DE-15"), output.Trim());
    }

    [Fact]
    public async Task Explain_Unknown_SaysNoHintYet()
    {
        var (exit, output, _) = await Run("explain", "BR-NOPE-1");

        Assert.Equal(0, exit);
        Assert.Contains("No hint yet for BR-NOPE-1; see the KoSIT report message.", output);
    }

    [Fact]
    public async Task Version_PrintsRulePackVersion()
    {
        var (exit, output, _) = await Run("--version");

        Assert.Equal(0, exit);
        Assert.Contains("0.3.0", output);
        Assert.Contains("xrechnung-3.0.2-2026-08-31", output);
    }

    [Fact]
    public async Task UnknownCommand_Exit2()
    {
        var (exit, _, _) = await Run("frobnicate");

        Assert.Equal(2, exit);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}

public class CliReportNameTests
{
    // Finding 7: same file name in two folders must not overwrite a report.
    [Fact]
    public async Task Validate_ReportDir_SameNameInTwoFolders_WritesBothReports()
    {
        var root = Directory.CreateTempSubdirectory("invoicelint-cli-").FullName;
        var source = Path.Combine(AppContext.BaseDirectory.Split("tests")[0], "tests", "corpus", "kosit", "business-cases", "standard", "01.01a-INVOICE_ubl.xml");
        foreach (var dir in new[] { "a", "b" })
        {
            Directory.CreateDirectory(Path.Combine(root, dir));
            File.Copy(source, Path.Combine(root, dir, "inv.xml"));
        }
        var reports = Path.Combine(root, "reports");

        string[] args = ["validate", Path.Combine(root, "a", "inv.xml"), Path.Combine(root, "b", "inv.xml"), "--report-dir", reports];

        await CliApp.RunAsync(args, new StringWriter(), new StringWriter(), TestContext.Current.CancellationToken);

        Assert.Equal(2, Directory.GetFiles(reports, "*-report.xml").Length);
    }
}
