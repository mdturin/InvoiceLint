using InvoiceLint.Pipeline;
using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Tests.Pipeline;

public class SchematronStepTests
{
    private static readonly Processor Processor = new(false);
    private static readonly RulePack Pack = RulePack.LoadDefault();
    private static readonly Scenario UblXRechnung = ScenarioCatalog.Load(Pack, Processor).Scenarios[0];
    private static readonly CompiledRuleCache Cache = new(Processor, Pack);
    private static readonly SchematronStep Step = new(Cache);

    private static List<(string Id, string Flag)> FailedAsserts(byte[] invoice, IEnumerable<RuleResource> stylesheets)
    {
        var node = XmlInput.Load(invoice, Processor).Node!;
        var xpath = Processor.NewXPathCompiler();
        xpath.DeclareNamespace("svrl", "http://purl.oclc.org/dsdl/svrl");
        return stylesheets
            .SelectMany(xsl => xpath.Evaluate("//svrl:failed-assert", Step.Run(node, xsl)).Cast<XdmNode>())
            .Select(fa => (fa.GetAttributeValue(new QName("id")), fa.GetAttributeValue(new QName("flag"))))
            .ToList();
    }

    [Fact]
    public void Run_KositSample_NoFailedAsserts()
    {
        var fatal = FailedAsserts(TestInvoices.UblSample(), UblXRechnung.Schematrons).Where(f => f.Flag == "fatal");

        Assert.Empty(fatal);
    }

    [Fact]
    public void Run_MissingBuyerReference_FiresBrDe15()
    {
        var xrechnungXsl = UblXRechnung.Schematrons.Single(s => s.Location.Contains("XRechnung-UBL"));

        var asserts = FailedAsserts(TestInvoices.UblWithout(TestInvoices.Cbc + "BuyerReference"), [xrechnungXsl]);

        Assert.Contains(asserts, f => f.Id == "BR-DE-15");
    }

    [Fact]
    public void Get_SameLocationTwice_ReturnsSameInstance()
    {
        var location = UblXRechnung.Schematrons[0].Location;

        Assert.Same(Cache.Get(location), Cache.Get(location));
    }
}
