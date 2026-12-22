using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace InvoiceLint.Api;

/// <summary>Settings from the <c>InvoiceLint</c> configuration section (appsettings, or <c>InvoiceLint__MaxInputBytes</c>).</summary>
public sealed class ApiOptions
{
    public const string Section = "InvoiceLint";

    /// <summary>Largest request body accepted, in bytes; larger requests get 413. Default 10 MiB.</summary>
    [Range(1, int.MaxValue - 1)]
    public int MaxInputBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>
    /// Keys that may call <c>POST /validate</c>, sent as <c>X-Api-Key</c>. Empty (the default): no key needed.
    /// </summary>
    public string[] ApiKeys { get; set; } = [];

    /// <summary>Limit per client on <c>POST /validate</c>; off by default.</summary>
    [ValidateObjectMembers]
    public RateLimitOptions RateLimit { get; set; } = new();
}
