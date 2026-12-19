using System.Collections.Concurrent;
using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Pipeline;

/// <summary>Runs a scenario's KoSIT report stylesheet and evaluates its <c>acceptMatch</c>.</summary>
internal sealed class ReportStep
{
    internal const string RepNs = "http://www.xoev.de/de/validator/varl/1";
    private static readonly QName InputDocumentParam = new("input-document");

    private readonly Processor _processor;
    private readonly CompiledRuleCache _cache;
    private readonly ConcurrentDictionary<string, XPathExecutable> _acceptMatches = new();

    public ReportStep(Processor processor, CompiledRuleCache cache)
    {
        _processor = processor;
        _cache = cache;
    }

    /// <param name="document">The invoice; null when it was not well-formed.</param>
    public XdmNode CreateReport(XdmNode input, XdmNode? document, RuleResource reportXsl)
    {
        var transformer = _cache.Get(reportXsl.Location).Load30();
        // The report stylesheet's global variables read createReportInput.
        transformer.GlobalContextItem = input;
        transformer.SetStylesheetParameters(new Dictionary<QName, XdmValue>
        {
            [InputDocumentParam] = document is null ? XdmEmptySequence.Instance : document,
        });
        var destination = new XdmDestination();
        transformer.ApplyTemplates(input, destination);
        return destination.XdmNode;
    }

    /// <summary>True when the report has its <c>rep:report/rep:assessment</c>, the part that holds the verdict.</summary>
    public static bool HasAssessment(XdmNode report) =>
        Child(report, "report") is { } root && Child(root, "assessment") is not null;

    private static XdmNode? Child(XdmNode parent, string localName)
    {
        using var children = parent.EnumerateAxis(XdmAxis.Child);
        while (children.MoveNext())
        {
            var child = children.Current;
            if (child.NodeKind == XdmNodeKind.Element && child.NodeName.LocalName == localName && child.NodeName.Uri == RepNs)
                return child;
        }
        return null;
    }

    public bool IsAccepted(XdmNode report, Scenario? scenario)
    {
        if (scenario is null)
            return false;
        var selector = _acceptMatches.GetOrAdd(scenario.AcceptMatch, expression =>
        {
            var compiler = _processor.NewXPathCompiler();
            compiler.DeclareNamespace("rep", RepNs);
            return compiler.Compile(expression);
        }).Load();
        selector.ContextItem = report;
        return selector.EffectiveBooleanValue();
    }
}
