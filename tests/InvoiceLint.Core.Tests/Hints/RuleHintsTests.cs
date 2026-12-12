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

    // The 20 rules that fire most often across tests/corpus/generated (KoSIT reports, 12 Dec 2026).
    [Theory]
    [InlineData("BR-CO-15"), InlineData("BR-S-08"), InlineData("BR-CO-16"), InlineData("BR-CO-10"), InlineData("BR-CL-04")]
    [InlineData("PEPPOL-EN16931-R054"), InlineData("BR-Z-01"), InlineData("BR-Z-05"), InlineData("BR-07"), InlineData("BR-DE-15")]
    [InlineData("BR-DE-19"), InlineData("BR-DE-23-a"), InlineData("BR-DE-1"), InlineData("BR-DE-3"), InlineData("BR-DE-2")]
    [InlineData("BR-06"), InlineData("BR-CO-13"), InlineData("BR-CO-14"), InlineData("BR-03"), InlineData("BR-TMP-7")]
    public void For_MostCommonRules_HasHint(string code)
    {
        Assert.NotNull(RuleHints.Default.For(code));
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
