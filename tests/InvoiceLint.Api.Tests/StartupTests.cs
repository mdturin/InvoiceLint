using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace InvoiceLint.Api.Tests;

public class StartupTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public void InvalidMaxInputBytes_FailsAtStartup(string value)
    {
        // Options are validated before the validator is built, so this starts no second validator (#10).
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("InvoiceLint:MaxInputBytes", value));

        var ex = Record.Exception(() => app.CreateClient());

        Assert.IsType<OptionsValidationException>(ex);
        Assert.Contains("MaxInputBytes", ex.Message);
    }

    [Theory]
    [InlineData("Burst", "0")]
    [InlineData("PerMinute", "0")]
    [InlineData("PerMinute", "-1")]
    [InlineData("PerMinute", "2000000000")] // the time between two tokens would round down to zero
    [InlineData("TrustedProxies:0", "nginx")]
    [InlineData("TrustedProxies:0", "10.0.0.0/33")]
    [InlineData("TrustedProxies:0", "")]
    [InlineData("TrustedProxies:0", "10")] // .NET reads this as 0.0.0.10
    [InlineData("TrustedProxies:0", "010.0.0.5")] // and this as octal, 8.0.0.5
    [InlineData("TrustedProxies:0", "010.0.0.0/8")]
    [InlineData("TrustedProxies", "10.0.0.5")] // not a list, so the binder would drop it without a word
    public void InvalidRateLimit_FailsAtStartup(string key, string value)
    {
        // Checked even while the limit is off, so a typo does not surface on the day it is turned on.
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("InvoiceLint:RateLimit:" + key, value));

        var ex = Record.Exception(() => app.CreateClient());

        Assert.IsType<OptionsValidationException>(ex);
        Assert.Contains(key.Split(':')[0], ex.Message);
    }

    [Fact]
    public void RateLimitWithForwardedHeadersFromAnyone_FailsAtStartup()
    {
        // ASPNETCORE_FORWARDEDHEADERS_ENABLED believes every X-Forwarded-For, so clients could dodge the limit.
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseSetting("InvoiceLint:RateLimit:Enabled", "true")
            .UseSetting("ForwardedHeaders_Enabled", "true"));

        var ex = Record.Exception(() => app.CreateClient());

        Assert.IsType<OptionsValidationException>(ex);
        Assert.Contains("ASPNETCORE_FORWARDEDHEADERS_ENABLED", ex.Message);
    }
}
