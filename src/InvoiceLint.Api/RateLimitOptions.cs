using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Sockets;

namespace InvoiceLint.Api;

/// <summary>
/// Limit per client on <c>POST /validate</c>, from <c>InvoiceLint:RateLimit</c>
/// (or <c>InvoiceLint__RateLimit__Enabled</c> …). The numbers are explained in docs/adr/0006-rate-limiting.md.
/// </summary>
public sealed class RateLimitOptions : IValidatableObject
{
    /// <summary>Off by default: a self-hosted API behaves as before.</summary>
    public bool Enabled { get; set; }

    /// <summary>Requests a client may send at once after a quiet period.</summary>
    [Range(1, int.MaxValue)]
    public int Burst { get; set; } = 10;

    /// <summary>Requests per minute a client may keep sending.</summary>
    [Range(1, 60_000)]
    public int PerMinute { get; set; } = 30;

    /// <summary>
    /// Reverse proxies (IP addresses or CIDR networks) whose <c>X-Forwarded-For</c> is believed.
    /// Without this, everyone behind a proxy counts as one client.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    public IEnumerable<System.ComponentModel.DataAnnotations.ValidationResult> Validate(ValidationContext validationContext) =>
        from proxy in TrustedProxies
        where !IsAddress(proxy) && !IsNetwork(proxy)
        select new System.ComponentModel.DataAnnotations.ValidationResult(
            $"TrustedProxies: '{proxy}' is not an IP address or a CIDR network such as 10.0.0.0/8.", [nameof(TrustedProxies)]);

    // .NET also reads "10" (0.0.0.10) and "010.0.0.5" (octal, 8.0.0.5) as IPv4, so a typo would trust another address.
    private static bool IsAddress(string text) =>
        IPAddress.TryParse(text, out var address)
        && (address.AddressFamily != AddressFamily.InterNetwork || address.ToString() == text);

    private static bool IsNetwork(string text) =>
        IPNetwork.TryParse(text, out var network)
        && (network.BaseAddress.AddressFamily != AddressFamily.InterNetwork || network.ToString() == text);
}
