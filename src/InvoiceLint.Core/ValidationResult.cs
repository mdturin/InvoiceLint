namespace InvoiceLint;

/// <summary>The outcome of validating one invoice.</summary>
/// <param name="IsAccepted">KoSIT's verdict: true when the invoice may be accepted.</param>
/// <param name="ScenarioName">The KoSIT scenario that matched, or null when none did.</param>
/// <param name="Findings">Every message in the report, in report order.</param>
/// <param name="ReportXml">The full KoSIT-style VARL report; empty if no report could be built.</param>
/// <param name="RulePackVersion">The rule set used, e.g. <c>xrechnung-3.0.2-2026-08-31</c>.</param>
public sealed record ValidationResult(
    bool IsAccepted,
    string? ScenarioName,
    IReadOnlyList<Finding> Findings,
    string ReportXml,
    string RulePackVersion);
