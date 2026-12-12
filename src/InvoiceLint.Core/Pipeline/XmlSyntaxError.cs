namespace InvoiceLint.Pipeline;

public enum XmlSeverity
{
    Warning,
    Error,
    FatalError,
}

/// <summary>A well-formedness or XML Schema problem. Row and column are 1-based, or -1 when unknown (as in KoSIT).</summary>
public sealed record XmlSyntaxError(string Message, XmlSeverity Severity, int Row, int Column);
