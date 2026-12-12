using System.Xml.Linq;

namespace InvoiceLint.Parity;

/// <summary>The parts of a KoSIT VARL report that parity compares.</summary>
internal sealed record VarlSummary(bool Accepted, string? Scenario, bool? XsdValid, IReadOnlySet<string> SchematronMessages)
{
    private static readonly XNamespace Rep = "http://www.xoev.de/de/validator/varl/1";
    private static readonly XNamespace S = "http://www.xoev.de/de/validator/framework/1/scenarios";

    public static VarlSummary Parse(string reportXml)
    {
        var report = XDocument.Parse(reportXml).Root!;
        var steps = report.Descendants(Rep + "validationStepResult").ToList();
        var xsd = steps.FirstOrDefault(s => (string?)s.Attribute("id") == "val-xsd");
        var messages = steps
            .Where(s => ((string?)s.Attribute("id"))?.StartsWith("val-sch", StringComparison.Ordinal) == true)
            .SelectMany(s => s.Elements(Rep + "message"))
            .Select(m => $"{(string?)m.Attribute("code")}:{(string?)m.Attribute("level")}")
            .ToHashSet();
        return new VarlSummary(
            Accepted: report.Element(Rep + "assessment")?.Element(Rep + "accept") is not null,
            Scenario: report.Element(Rep + "scenarioMatched")?.Element(S + "scenario")?.Element(S + "name")?.Value.Trim(),
            XsdValid: xsd is null ? null : (bool)xsd.Attribute("valid")!,
            SchematronMessages: messages);
    }

    public string Describe() =>
        $"accepted={Accepted}; scenario={Scenario ?? "(none)"}; xsdValid={XsdValid?.ToString() ?? "(n/a)"}; schematron=[{string.Join(", ", SchematronMessages.Order())}]";
}
