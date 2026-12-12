namespace InvoiceLint;

public enum FindingSeverity
{
    Information,
    Warning,
    Error,
}

public enum FindingSource
{
    Wellformedness,
    XmlSchema,
    Schematron,
    Processing,
}

/// <summary>One problem found in an invoice.</summary>
/// <param name="Code">Rule id such as <c>BR-DE-15</c>; <c>XML</c> or <c>XSD</c> for syntax problems.</param>
/// <param name="Severity">Effective level, after the rule pack's custom levels are applied.</param>
/// <param name="Message">The rule's own message.</param>
/// <param name="XPath">Where the rule fired, as reported by the Schematron step.</param>
/// <param name="Line">1-based line in the input, when known.</param>
/// <param name="Column">1-based column in the input, when known.</param>
/// <param name="Source">Which validation step produced it.</param>
/// <param name="Hint">A plain-English suggestion for common rules, or null.</param>
public sealed record Finding(
    string Code,
    FindingSeverity Severity,
    string Message,
    string? XPath,
    int? Line,
    int? Column,
    FindingSource Source,
    string? Hint);
