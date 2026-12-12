using System.Collections.Frozen;
using System.Text.Json;

namespace InvoiceLint.Hints;

/// <summary>Plain-English fixes for the most common rules, keyed by rule id.</summary>
public sealed class RuleHints
{
    private const string ResourceName = "InvoiceLint.Hints.en.json";
    private static readonly Lazy<RuleHints> Lazy = new(Load);
    private readonly FrozenDictionary<string, string> _hints;

    private RuleHints(FrozenDictionary<string, string> hints) => _hints = hints;

    public static RuleHints Default => Lazy.Value;

    public IReadOnlyCollection<string> Codes => _hints.Keys;

    public string? For(string code) => _hints.GetValueOrDefault(code);

    private static RuleHints Load()
    {
        using var stream = typeof(RuleHints).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        var hints = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException("Hints file is empty.");
        return new RuleHints(hints.ToFrozenDictionary());
    }
}
