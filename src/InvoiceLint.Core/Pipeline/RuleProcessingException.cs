namespace InvoiceLint.Pipeline;

/// <summary>A rule-pack stylesheet could not be compiled or run.</summary>
internal sealed class RuleProcessingException(string message, Exception inner) : Exception(message, inner);
