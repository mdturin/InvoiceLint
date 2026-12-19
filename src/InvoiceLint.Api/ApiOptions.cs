using System.ComponentModel.DataAnnotations;

namespace InvoiceLint.Api;

/// <summary>Settings from the <c>InvoiceLint</c> configuration section (appsettings, or <c>InvoiceLint__MaxInputBytes</c>).</summary>
public sealed class ApiOptions
{
    public const string Section = "InvoiceLint";

    /// <summary>Largest request body accepted, in bytes; larger requests get 413. Default 10 MiB.</summary>
    [Range(1, int.MaxValue - 1)]
    public int MaxInputBytes { get; set; } = 10 * 1024 * 1024;
}
