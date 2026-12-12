using InvoiceLint.Hints;
using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Pipeline;

/// <summary>Turns the <c>rep:message</c> elements of a KoSIT report into <see cref="Finding"/>s.</summary>
internal sealed class FindingReader
{
    private static readonly QName CodeAttr = new("code");
    private static readonly QName LevelAttr = new("level");
    private static readonly QName XPathAttr = new("xpathLocation");
    private static readonly QName LineAttr = new("lineNumber");
    private static readonly QName ColumnAttr = new("columnNumber");
    private static readonly QName IdAttr = new("id");

    private readonly Processor _processor;
    private readonly XPathExecutable _messages;

    public FindingReader(Processor processor)
    {
        _processor = processor;
        var compiler = processor.NewXPathCompiler();
        compiler.DeclareNamespace("rep", ReportStep.RepNs);
        _messages = compiler.Compile("//rep:message");
    }

    public IReadOnlyList<Finding> Read(XdmNode report, Scenario? scenario, XdmNode? document)
    {
        var selector = _messages.Load();
        selector.ContextItem = report;
        return selector.Cast<XdmNode>().Select(m => ToFinding(m, scenario, document)).ToList();
    }

    private Finding ToFinding(XdmNode message, Scenario? scenario, XdmNode? document)
    {
        var source = SourceOf(message);
        var code = message.GetAttributeValue(CodeAttr) ?? "UNSPECIFIC";
        if (code == "generic-error")
            code = source == FindingSource.XmlSchema ? "XSD" : "XML";

        var level = scenario is not null && scenario.CustomLevels.TryGetValue(code, out var custom)
            ? custom
            : message.GetAttributeValue(LevelAttr);
        var xpath = message.GetAttributeValue(XPathAttr);
        var (line, column) = Position(message, xpath, document);

        return new Finding(
            code,
            level switch { "information" => FindingSeverity.Information, "warning" => FindingSeverity.Warning, _ => FindingSeverity.Error },
            string.Join(" ", message.StringValue.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
            xpath,
            line,
            column,
            source,
            RuleHints.Default.For(code));
    }

    private static FindingSource SourceOf(XdmNode message)
    {
        var id = message.GetAttributeValue(IdAttr) ?? "";
        return id switch
        {
            _ when id.Contains("processing-error") => FindingSource.Processing,
            _ when id.StartsWith("val-xsd") => FindingSource.XmlSchema,
            _ when id.StartsWith("val-xml") => FindingSource.Wellformedness,
            _ when id.StartsWith("val-sch") => FindingSource.Schematron,
            _ => FindingSource.Processing,
        };
    }

    private (int? Line, int? Column) Position(XdmNode message, string? xpath, XdmNode? document)
    {
        if (int.TryParse(message.GetAttributeValue(LineAttr), out var line))
            return (line, int.TryParse(message.GetAttributeValue(ColumnAttr), out var col) ? col : null);
        if (xpath is null || document is null)
            return (null, null);
        try
        {
            // SVRL locations are absolute paths with namespace-uri() predicates, so no prefixes are needed.
            if (_processor.NewXPathCompiler().EvaluateSingle(xpath, document) is XdmNode node && node.LineNumber > 0)
                return (node.LineNumber, node.ColumnNumber > 0 ? node.ColumnNumber : null);
        }
        catch (SaxonApiException)
        {
            // An unusual location expression only costs the line number.
        }
        return (null, null);
    }
}
