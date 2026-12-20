namespace InvoiceLint.Mcp;

/// <summary>The result of <c>validate_invoice</c>: the validation result without the raw KoSIT report.</summary>
/// <param name="IsAccepted">KoSIT's verdict: true when the invoice may be accepted.</param>
/// <param name="ScenarioName">The KoSIT scenario that matched, or null when none did.</param>
/// <param name="RulePackVersion">The rule set used, e.g. <c>xrechnung-3.0.2-2026-08-31</c>.</param>
/// <param name="Findings">Every finding, in report order.</param>
public sealed record InvoiceReport(
    bool IsAccepted,
    string? ScenarioName,
    string RulePackVersion,
    IReadOnlyList<InvoiceFinding> Findings)
{
    public static InvoiceReport From(ValidationResult result) => new(
        result.IsAccepted,
        result.ScenarioName,
        result.RulePackVersion,
        [.. result.Findings.Select(InvoiceFinding.From)]);
}

/// <summary>One finding of <c>validate_invoice</c>.</summary>
/// <param name="Code">Rule id such as <c>BR-DE-15</c>; <c>XML</c> or <c>XSD</c> for syntax problems.</param>
/// <param name="Level"><c>error</c>, <c>warning</c> or <c>information</c>.</param>
/// <param name="Message">The rule's own message.</param>
/// <param name="Line">1-based line in the input, when known.</param>
/// <param name="Column">1-based column in the input, when known.</param>
/// <param name="Hint">A plain-English fix for common rules, or null.</param>
public sealed record InvoiceFinding(string Code, string Level, string Message, int? Line, int? Column, string? Hint)
{
    public static InvoiceFinding From(Finding f) => new(
        f.Code,
        f.Severity switch
        {
            FindingSeverity.Error => "error",
            FindingSeverity.Warning => "warning",
            _ => "information",
        },
        f.Message,
        f.Line,
        f.Column,
        f.Hint);
}
