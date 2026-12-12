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

    private readonly XPathExecutable _messages;

    public FindingReader(Processor processor)
    {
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

    private static Finding ToFinding(XdmNode message, Scenario? scenario, XdmNode? document)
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

    private static (int? Line, int? Column) Position(XdmNode message, string? xpath, XdmNode? document)
    {
        if (int.TryParse(message.GetAttributeValue(LineAttr), out var line))
            return (line, int.TryParse(message.GetAttributeValue(ColumnAttr), out var col) ? col : null);
        if (xpath is null || document is null)
            return (null, null);
        // Walk the tree instead of compiling an XPath per finding: faster, and it keeps Saxon's
        // XPath compiler off the hot path (see docs/known-issues.md).
        var node = SvrlLocation.Resolve(document, xpath);
        return node is { LineNumber: > 0 }
            ? (node.LineNumber, node.ColumnNumber > 0 ? node.ColumnNumber : null)
            : (null, null);
    }
}
