using System.Text.Json;
using System.Xml.Linq;

namespace InvoiceLint.Parity;

/// <summary>
/// Compares InvoiceLint with the KoSIT validator on every corpus file. The KoSIT reports come
/// from scripts/kosit-oracle.sh. See docs/adr/0002-parity-scope.md for what is compared.
/// </summary>
public class ParityTests
{
    private static readonly InvoiceValidator Validator = new();
    private static readonly string Root = FindRepoRoot();
    private static readonly string Artifacts = Path.Combine(Root, "artifacts", "kosit");

    private static readonly (string CorpusDir, string ReportDir)[] Sets =
    [
        ("tests/corpus/kosit/business-cases/standard", "kosit/business-cases/standard"),
        ("tests/corpus/kosit/business-cases/extension", "kosit/business-cases/extension"),
        ("tests/corpus/kosit/technical-cases/cius", "kosit/technical-cases/cius"),
        ("tests/corpus/kosit/technical-cases/cvd", "kosit/technical-cases/cvd"),
        ("tests/corpus/generated", "generated"),
    ];

    public static TheoryData<string> CorpusFiles()
    {
        var data = new TheoryData<string>();
        foreach (var (dir, _) in Sets)
            foreach (var file in Directory.GetFiles(Path.Combine(Root, dir), "*.xml").Order())
                data.Add(Path.GetRelativePath(Root, file).Replace('\\', '/'));
        return data;
    }

    [Theory]
    [MemberData(nameof(CorpusFiles))]
    public void MatchesKosit(string corpusFile)
    {
        var reportPath = KositReportFor(corpusFile);
        RequireOracle(reportPath);

        var expected = VarlSummary.Parse(File.ReadAllText(reportPath));
        var actual = VarlSummary.Parse(Validator.Validate(File.ReadAllBytes(Path.Combine(Root, corpusFile))).ReportXml);

        if (expected != actual && !SummariesEqual(expected, actual) && !IsAllowListed(corpusFile))
            Assert.Fail($"{corpusFile}\n  KoSIT:       {expected.Describe()}\n  InvoiceLint: {actual.Describe()}");
    }

    [Fact]
    public void GeneratedCorpus_CoversAtLeast30ErrorCodes()
    {
        var dir = Path.Combine(Artifacts, "generated");
        RequireOracle(dir);
        XNamespace rep = "http://www.xoev.de/de/validator/varl/1";

        var codes = Directory.GetFiles(dir, "*-report.xml")
            .SelectMany(f => XDocument.Load(f).Descendants(rep + "message"))
            .Where(m => (string?)m.Attribute("level") == "error" && ((string?)m.Attribute("id"))?.StartsWith("val-sch") == true)
            .Select(m => (string)m.Attribute("code")!)
            .ToHashSet();

        Assert.True(codes.Count >= 30, $"{codes.Count} distinct error codes: {string.Join(", ", codes.Order())}");
    }

    private static bool SummariesEqual(VarlSummary a, VarlSummary b) =>
        a.Accepted == b.Accepted && a.Scenario == b.Scenario && a.XsdValid == b.XsdValid && a.SchematronMessages.SetEquals(b.SchematronMessages);

    private static string KositReportFor(string corpusFile)
    {
        var (dir, reportDir) = Sets.Single(s => corpusFile.StartsWith(s.CorpusDir + "/", StringComparison.Ordinal));
        return Path.Combine(Artifacts, reportDir, Path.GetFileNameWithoutExtension(corpusFile) + "-report.xml");
    }

    private static void RequireOracle(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            return;
        var message = $"KoSIT report missing: {path}. Run scripts/kosit-oracle.sh first.";
        if (Environment.GetEnvironmentVariable("CI") == "true")
            Assert.Fail(message);
        Assert.Skip(message);
    }

    private static bool IsAllowListed(string corpusFile)
    {
        var entries = JsonSerializer.Deserialize<List<AllowListEntry>>(File.ReadAllText(Path.Combine(Root, "tests", "parity-allowlist.json")), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        return entries.Any(e => e.File == corpusFile && !string.IsNullOrWhiteSpace(e.Reason) && !string.IsNullOrWhiteSpace(e.Issue));
    }

    private sealed record AllowListEntry(string File, string Reason, string Issue);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
