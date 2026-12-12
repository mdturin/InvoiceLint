using Saxon.Api;

namespace InvoiceLint.Rules;

/// <summary>The scenarios of a rule pack's <c>scenarios.xml</c>, in document order.</summary>
public sealed class ScenarioCatalog
{
    internal const string ScenariosNamespace = "http://www.xoev.de/de/validator/framework/1/scenarios";

    private ScenarioCatalog(IReadOnlyList<Scenario> scenarios, RuleResource noScenarioReport)
    {
        Scenarios = scenarios;
        NoScenarioReport = noScenarioReport;
    }

    public IReadOnlyList<Scenario> Scenarios { get; }

    /// <summary>Report stylesheet used when no scenario matches.</summary>
    public RuleResource NoScenarioReport { get; }

    public static ScenarioCatalog Load(RulePack pack, Processor processor)
    {
        var document = processor.NewDocumentBuilder().Build(new Uri(Path.Combine(pack.RootDirectory, "scenarios.xml")));
        var xpath = processor.NewXPathCompiler();
        xpath.DeclareNamespace("s", ScenariosNamespace);

        var scenarios = xpath.Evaluate("/s:scenarios/s:scenario", document)
            .Cast<XdmNode>()
            .Select(node => ReadScenario(node, xpath, processor))
            .ToList();
        var noScenario = ReadResources(xpath, document, "/s:scenarios/s:noScenarioReport/s:resource").Single();
        return new ScenarioCatalog(scenarios, noScenario);
    }

    /// <summary>The first scenario whose <c>match</c> is true for the document, as KoSIT picks it; null if none.</summary>
    public Scenario? Match(XdmNode document)
    {
        foreach (var scenario in Scenarios)
        {
            var selector = scenario.MatchExpression.Load();
            selector.ContextItem = document;
            if (selector.EffectiveBooleanValue())
                return scenario;
        }
        return null;
    }

    private static Scenario ReadScenario(XdmNode node, XPathCompiler xpath, Processor processor)
    {
        var matchCompiler = processor.NewXPathCompiler();
        foreach (var ns in xpath.Evaluate("s:namespace", node).Cast<XdmNode>())
            matchCompiler.DeclareNamespace(ns.GetAttributeValue(new QName("prefix")), ns.StringValue.Trim());

        var customLevels = xpath.Evaluate(".//s:customLevel", node)
            .Cast<XdmNode>()
            .SelectMany(level => level.StringValue
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(code => (code, level: level.GetAttributeValue(new QName("level")))))
            .GroupBy(x => x.code)
            .ToDictionary(g => g.Key, g => g.Last().level);

        return new Scenario(
            Name: Text(xpath, node, "s:name"),
            Schemas: ReadResources(xpath, node, "s:validateWithXmlSchema/s:resource"),
            Schematrons: ReadResources(xpath, node, "s:validateWithSchematron/s:resource"),
            Report: ReadResources(xpath, node, "s:createReport/s:resource").Single(),
            AcceptMatch: Text(xpath, node, "s:acceptMatch"),
            CustomLevels: customLevels)
        {
            Element = node,
            MatchExpression = matchCompiler.Compile(Text(xpath, node, "s:match")),
        };
    }

    private static List<RuleResource> ReadResources(XPathCompiler xpath, XdmNode context, string path) =>
        xpath.Evaluate(path, context)
            .Cast<XdmNode>()
            .Select(r => new RuleResource(Text(xpath, r, "s:name"), Text(xpath, r, "s:location")))
            .ToList();

    private static string Text(XPathCompiler xpath, XdmNode context, string path) =>
        string.Join(" ", xpath.EvaluateSingle($"normalize-space(string({path}))", context).ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
