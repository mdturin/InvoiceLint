using System.Text.RegularExpressions;
using InvoiceLint.Hints;
using InvoiceLint.Rules;

namespace InvoiceLint.Tests.Hints;

public partial class RuleHintsTests
{
    [Fact]
    public void For_BrDe15_ReturnsHint()
    {
        Assert.Contains("BuyerReference", RuleHints.Default.For("BR-DE-15"));
    }

    [Fact]
    public void For_Unknown_ReturnsNull()
    {
        Assert.Null(RuleHints.Default.For("NOT-A-RULE"));
    }

    [Fact]
    public void Validator_FindingHasHint()
    {
        var result = new InvoiceValidator().Validate(TestInvoices.UblWithout(TestInvoices.Cbc + "BuyerReference"));

        Assert.NotNull(result.Findings.Single(f => f.Code == "BR-DE-15").Hint);
    }

    [Fact]
    public void HintsFile_EveryKeyIsAKnownRuleId()
    {
        var root = RulePack.LoadDefault().RootDirectory;
        var ids = Directory.EnumerateFiles(root, "*.xsl", SearchOption.AllDirectories)
            .SelectMany(f => AssertId().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet();

        Assert.All(RuleHints.Default.Codes, code => Assert.Contains(code, ids));
    }

    [GeneratedRegex("<svrl:failed-assert[^>]*\\bid=\"([^\"]+)\"")]
    private static partial Regex AssertId();
}
