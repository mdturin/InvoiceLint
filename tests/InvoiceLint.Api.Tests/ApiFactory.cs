using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace InvoiceLint.Api.Tests;

/// <summary>The app under test, shared by all test classes (see AssemblyInfo.cs).</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Small enough that a test can exceed it cheaply, big enough for every corpus invoice.</summary>
    public const int MaxInputBytes = 512 * 1024;

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("InvoiceLint:MaxInputBytes", MaxInputBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// A second app with other settings (keys below <c>InvoiceLint:</c>). It borrows this app's validator
    /// instead of building another one in the same process (#10).
    /// </summary>
    public WebApplicationFactory<Program> WithSettings(params (string Key, string Value)[] settings) =>
        WithWebHostBuilder(b =>
        {
            foreach (var (key, value) in settings)
                b.UseSetting("InvoiceLint:" + key, value);
            b.ConfigureTestServices(s => s.AddSingleton(Services.GetRequiredService<InvoiceValidator>()));
        });
}
