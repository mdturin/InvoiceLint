using Saxon.Api;

namespace InvoiceLint.Rules;

/// <summary>A file the rule pack refers to; <see cref="Location"/> is relative to <see cref="RulePack.RootDirectory"/>.</summary>
public sealed record RuleResource(string Name, string Location);

/// <summary>One KoSIT validation scenario: which invoices it applies to and how they are checked.</summary>
public sealed record Scenario(
    string Name,
    IReadOnlyList<RuleResource> Schemas,
    IReadOnlyList<RuleResource> Schematrons,
    RuleResource Report,
    string AcceptMatch,
    IReadOnlyDictionary<string, string> CustomLevels)
{
    /// <summary>The original <c>s:scenario</c> element, copied into KoSIT's report input.</summary>
    internal XdmNode Element { get; init; } = null!;

    /// <summary>The compiled <c>s:match</c> expression with the scenario's namespaces.</summary>
    internal XPathExecutable MatchExpression { get; init; } = null!;
}
