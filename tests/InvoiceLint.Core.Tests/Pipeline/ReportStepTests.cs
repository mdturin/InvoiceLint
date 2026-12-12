using InvoiceLint.Pipeline;
using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Tests.Pipeline;

public class ReportStepTests
{
    private static readonly Processor Processor = new(false);
    private static readonly RulePack Pack = RulePack.LoadDefault();
    private static readonly ScenarioCatalog Catalog = ScenarioCatalog.Load(Pack, Processor);
    private static readonly CompiledRuleCache Cache = new(Processor, Pack);
    private static readonly SchematronStep Schematron = new(Cache);
    private static readonly XmlSchemaStep Xsd = new(Pack);
    private static readonly ReportStep Report = new(Processor, Cache);
    private const string RepNs = "http://www.xoev.de/de/validator/varl/1";

    private static (XdmNode Report, bool Accepted) Run(byte[] bytes, Func<Scenario, XdmNode, IReadOnlyList<(RuleResource, XdmNode)>>? svrlOverride = null)
    {
        var doc = XmlInput.Load(bytes, Processor);
        var scenario = Catalog.Match(doc.Node!);
        if (scenario is null)
        {
            var noScenarioInput = CreateReportInputBuilder.Build(Processor, doc, null, null, [], [], null, DateTimeOffset.UnixEpoch);
            var noScenarioReport = Report.CreateReport(noScenarioInput, doc.Node, Catalog.NoScenarioReport);
            return (noScenarioReport, Report.IsAccepted(noScenarioReport, null));
        }
        var xsdErrors = Xsd.Validate(bytes, scenario.Schemas);
        var svrl = svrlOverride?.Invoke(scenario, doc.Node!)
            ?? scenario.Schematrons.Select(x => (x, Schematron.Run(doc.Node!, x))).ToList();
        var input = CreateReportInputBuilder.Build(Processor, doc, scenario, xsdErrors, scenario.Schemas, svrl, null, DateTimeOffset.UnixEpoch);
        var report = Report.CreateReport(input, doc.Node, scenario.Report);
        return (report, Report.IsAccepted(report, scenario));
    }

    private static bool Has(XdmNode report, string xpath)
    {
        var compiler = Processor.NewXPathCompiler();
        compiler.DeclareNamespace("rep", RepNs);
        return compiler.EvaluateSingle($"boolean({xpath})", report).ToString() == "true";
    }

    [Fact]
    public void Report_KositSample_Accepted()
    {
        Assert.True(Run(TestInvoices.UblSample()).Accepted);
    }

    [Fact]
    public void Report_MissingBuyerReference_RejectedWithBrDe15Message()
    {
        var (report, accepted) = Run(TestInvoices.UblWithout(TestInvoices.Cbc + "BuyerReference"));

        Assert.False(accepted);
        Assert.True(Has(report, "//rep:message[@code='BR-DE-15']"));
    }

    [Fact]
    public void Report_NoScenario_RejectedWithNoScenarioMatched()
    {
        var (report, accepted) = Run(File.ReadAllBytes(TestPaths.Fixture("peppol-bis-ubl.xml")));

        Assert.False(accepted);
        Assert.True(Has(report, "/rep:report/rep:noScenarioMatched"));
    }

    [Fact]
    public void Report_CustomLevel_BrCl23IsNotRejecting()
    {
        const string svrl = """
            <svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl">
              <svrl:failed-assert id="BR-CL-23" flag="fatal" location="/*[1]" test="false()">
                <svrl:text>Unit code must be from UN/ECE Rec 20.</svrl:text>
              </svrl:failed-assert>
            </svrl:schematron-output>
            """;
        var builder = Processor.NewDocumentBuilder();
        builder.BaseUri = new Uri("urn:test:svrl");
        var svrlNode = builder.Build(new StringReader(svrl));

        var (_, accepted) = Run(TestInvoices.UblSample(), (scenario, _) => [(scenario.Schematrons[0], svrlNode)]);

        Assert.True(accepted);
    }
}
