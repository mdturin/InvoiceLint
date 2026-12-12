using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Tests.Rules;

public class ScenarioCatalogTests
{
    private static readonly Processor Processor = new(false);
    private static readonly ScenarioCatalog Catalog = ScenarioCatalog.Load(RulePack.LoadDefault(), Processor);

    private static XdmNode Load(string path) => Processor.NewDocumentBuilder().Build(new Uri(path));

    [Fact]
    public void Load_Finds11Scenarios()
    {
        Assert.Equal(11, Catalog.Scenarios.Count);
    }

    [Fact]
    public void Load_FirstScenarioHasCustomLevels()
    {
        Assert.Equal("warning", Catalog.Scenarios[0].CustomLevels["BR-CL-23"]);
    }

    [Theory]
    [InlineData("business-cases/standard/01.01a-INVOICE_ubl.xml", "EN16931 XRechnung (UBL Invoice)")]
    [InlineData("business-cases/standard/01.01a-INVOICE_uncefact.xml", "EN16931 XRechnung (CII)")]
    [InlineData("business-cases/extension/04.01a-INVOICE_ubl.xml", "EN16931 XRechnung Extension (UBL Invoice)")]
    [InlineData("technical-cases/cvd/02.01a-cvd_INVOICE_ubl.xml", "EN16931 XRechnung CVD (UBL Invoice)")]
    public void Match_PicksScenario(string corpusFile, string expected)
    {
        Assert.Equal(expected, Catalog.Match(Load(TestPaths.Corpus(corpusFile)))?.Name);
    }

    [Fact]
    public void Match_PlainEn16931_PicksPlainScenario()
    {
        Assert.Equal("EN16931 (UBL Invoice)", Catalog.Match(Load(TestPaths.Fixture("plain-en16931-ubl.xml")))?.Name);
    }

    [Fact]
    public void Match_PeppolBis_ReturnsNull()
    {
        Assert.Null(Catalog.Match(Load(TestPaths.Fixture("peppol-bis-ubl.xml"))));
    }
}
