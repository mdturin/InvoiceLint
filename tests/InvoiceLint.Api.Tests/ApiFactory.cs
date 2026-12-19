using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InvoiceLint.Api.Tests;

/// <summary>The app under test, shared by all test classes (see AssemblyInfo.cs).</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Small enough that a test can exceed it cheaply, big enough for every corpus invoice.</summary>
    public const int MaxInputBytes = 512 * 1024;

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("InvoiceLint:MaxInputBytes", MaxInputBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
