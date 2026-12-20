using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using InvoiceLint.Hints;

namespace InvoiceLint.Mcp;

/// <summary>The tools the MCP server offers.</summary>
[McpServerToolType]
public static partial class InvoiceTools
{
    [McpServerTool(Name = "validate_invoice", Title = "Validate an XRechnung invoice",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Validates a German e-invoice (XRechnung, UBL Invoice, UBL CreditNote or CII) with the official KoSIT rules "
        + "and returns the verdict, the matched KoSIT scenario and every finding with its rule code, level, message, "
        + "line and a fix hint for common rules. The invoice is accepted only if isAccepted is true.")]
    public static InvoiceReport ValidateInvoice(
        InvoiceValidator validator,
        [Description("The complete invoice XML document as text (UTF-8, as XRechnung requires).")] string xml) =>
        InvoiceReport.From(validator.Validate(ToBytes(xml)));

    [McpServerTool(Name = "explain_rule", Title = "Explain an e-invoice rule",
        ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Explains in plain English how to fix a finding of a validation rule, for example BR-DE-15 or BR-CO-10.")]
    public static string ExplainRule(
        [Description("The rule code from a finding, for example BR-DE-15.")] string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
            return "Give a rule code from a finding, for example BR-DE-15.";
        var hints = RuleHints.Default;
        var key = hints.Codes.FirstOrDefault(c => string.Equals(c, trimmed, StringComparison.OrdinalIgnoreCase));
        return key is not null
            ? $"{key}: {hints.For(key)}"
            : $"No hint yet for {trimmed}. The message of the finding in the validation result says what the rule checks.";
    }

    /// <summary>
    /// The invoice as the bytes it would have in a file: encoded as its XML declaration says, so a document that
    /// declares ISO-8859-1 or UTF-16 is not read as mislabelled UTF-8. Without a declaration, or with an encoding
    /// .NET does not know, UTF-8; the parser then reports a wrong declaration as a finding.
    /// </summary>
    internal static byte[] ToBytes(string xml)
    {
        var declared = DeclaredEncoding().Match(xml);
        var encoding = Encoding.UTF8;
        if (declared.Success)
        {
            try
            {
                encoding = Encoding.GetEncoding(declared.Groups[1].Value);
            }
            catch (ArgumentException)
            {
                // Unknown name: keep UTF-8.
            }
        }
        return encoding.GetBytes(xml);
    }

    [GeneratedRegex("""^\uFEFF?<\?xml[^>]*?\sencoding\s*=\s*["']([A-Za-z][A-Za-z0-9._-]*)["']""")]
    private static partial Regex DeclaredEncoding();
}
