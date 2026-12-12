using InvoiceLint.Rules;

namespace InvoiceLint;

public sealed class InvoiceValidatorOptions
{
    /// <summary>Inputs larger than this are rejected without being parsed. Default 10 MiB.</summary>
    public int MaxInputBytes { get; init; } = 10 * 1024 * 1024;

    /// <summary>The rule pack to use; defaults to the embedded KoSIT XRechnung configuration.</summary>
    public RulePack? RulePack { get; init; }
}
