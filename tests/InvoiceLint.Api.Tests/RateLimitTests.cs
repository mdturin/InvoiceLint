using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace InvoiceLint.Api.Tests;

/// <summary>
/// The per-client limit on <c>POST /validate</c> (#28). Bodies are not XML, so a request that gets past
/// the limiter answers 400 without running a validation.
/// </summary>
public class RateLimitTests(ApiFactory factory)
{
    private const int PastTheLimiter = StatusCodes.Status400BadRequest;
    private const int Limited = StatusCodes.Status429TooManyRequests;
    private const string Client = "203.0.113.10";
    private const string OtherClient = "203.0.113.20";
    private const string Proxy = "10.0.0.5";

    /// <summary>
    /// The app with the limit on: two requests at once, then one a minute, so nothing refills during a
    /// test. It borrows the shared app's validator instead of building a second one (#10).
    /// </summary>
    private WebApplicationFactory<Program> LimitedApp(params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("InvoiceLint:RateLimit:Enabled", "true");
            b.UseSetting("InvoiceLint:RateLimit:Burst", "2");
            b.UseSetting("InvoiceLint:RateLimit:PerMinute", "1");
            foreach (var (key, value) in settings)
                b.UseSetting("InvoiceLint:RateLimit:" + key, value);
            b.ConfigureTestServices(s => s.AddSingleton(factory.Services.GetRequiredService<InvoiceValidator>()));
        });

    private static Task<HttpContext> Send(
        WebApplicationFactory<Program> app, string method, string path, string? remoteIp, string? forwardedFor = null) =>
        app.Server.SendAsync(c =>
        {
            c.Request.Method = method;
            c.Request.Path = path;
            c.Request.Body = new MemoryStream("not xml"u8.ToArray());
            c.Connection.RemoteIpAddress = remoteIp is null ? null : IPAddress.Parse(remoteIp);
            if (forwardedFor is not null)
                c.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }, TestContext.Current.CancellationToken);

    private static async Task<int> Post(WebApplicationFactory<Program> app, string? remoteIp, string? forwardedFor = null) =>
        (await Send(app, "POST", "/validate", remoteIp, forwardedFor)).Response.StatusCode;

    private static async Task UseUpTheBurst(WebApplicationFactory<Program> app, string? remoteIp, string? forwardedFor = null)
    {
        Assert.Equal(PastTheLimiter, await Post(app, remoteIp, forwardedFor));
        Assert.Equal(PastTheLimiter, await Post(app, remoteIp, forwardedFor));
    }

    [Fact]
    public async Task OverTheLimit_429ProblemDetailsWithRetryAfter()
    {
        using var app = LimitedApp();
        await UseUpTheBurst(app, Client);

        var response = (await Send(app, "POST", "/validate", Client)).Response;
        using var json = await JsonDocument.ParseAsync(response.Body, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Limited, response.StatusCode);
        Assert.Equal("application/problem+json", response.ContentType);
        Assert.Equal(429, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("detail").GetString()));
        // One token a minute, so the next one is at most 60 s away.
        Assert.InRange(int.Parse(response.Headers.RetryAfter.ToString(), CultureInfo.InvariantCulture), 1, 60);
    }

    [Fact]
    public async Task OneClientOverTheLimit_OthersStillServed()
    {
        using var app = LimitedApp();
        await UseUpTheBurst(app, Client);

        Assert.Equal(Limited, await Post(app, Client));
        Assert.Equal(PastTheLimiter, await Post(app, OtherClient));
    }

    [Fact]
    public async Task AfterRetryAfter_ServedAgain()
    {
        // One token every 5 s: long enough that a slow CI machine sends the second request in time.
        using var app = LimitedApp(("Burst", "1"), ("PerMinute", "12"));
        await Post(app, OtherClient); // the first request to a new app is slow
        Assert.Equal(PastTheLimiter, await Post(app, Client));
        var limited = (await Send(app, "POST", "/validate", Client)).Response;
        Assert.Equal(Limited, limited.StatusCode);
        Assert.Equal("5", limited.Headers.RetryAfter.ToString());

        var clock = Stopwatch.StartNew();
        int status;
        do
        {
            await Task.Delay(200, TestContext.Current.CancellationToken);
            status = await Post(app, Client);
        }
        while (status == Limited && clock.Elapsed < TimeSpan.FromSeconds(30));

        Assert.Equal(PastTheLimiter, status);
    }

    [Fact]
    public async Task Health_NeverLimited()
    {
        using var app = LimitedApp();
        await UseUpTheBurst(app, Client);
        Assert.Equal(Limited, await Post(app, Client));

        for (var i = 0; i < 5; i++)
            Assert.Equal(StatusCodes.Status200OK, (await Send(app, "GET", "/health", Client)).Response.StatusCode);
    }

    [Fact]
    public async Task NotConfigured_NoLimit()
    {
        // The shared app has no RateLimit settings, like a self-hosted instance after an upgrade.
        for (var i = 0; i < 200; i++)
            Assert.Equal(PastTheLimiter, await Post(factory, Client));
    }

    [Fact]
    public async Task ForwardedFor_NoTrustedProxies_Ignored()
    {
        using var app = LimitedApp();
        await UseUpTheBurst(app, Client, forwardedFor: "198.51.100.1");

        Assert.Equal(Limited, await Post(app, Client, forwardedFor: "198.51.100.2"));
    }

    [Theory]
    [InlineData(Client)]
    [InlineData("127.0.0.1")] // ASP.NET Core trusts loopback by default; only the configured proxies count here.
    [InlineData("::1")]
    public async Task ForwardedFor_FromAnUntrustedAddress_Ignored(string remoteIp)
    {
        using var app = LimitedApp(("TrustedProxies:0", Proxy));
        await UseUpTheBurst(app, remoteIp, forwardedFor: "198.51.100.1");

        Assert.Equal(Limited, await Post(app, remoteIp, forwardedFor: "198.51.100.2"));
    }

    [Theory]
    [InlineData(Proxy, Proxy)]
    [InlineData("10.0.0.0/8", Proxy)]
    [InlineData(Proxy, "::ffff:10.0.0.5")] // how a dual-stack socket reports an IPv4 peer
    [InlineData("2001:db8:aaaa::/48", "2001:db8:aaaa::5")]
    public async Task ForwardedFor_FromATrustedProxy_LimitsTheRealClient(string trusted, string proxyIp)
    {
        using var app = LimitedApp(("TrustedProxies:0", trusted));
        await UseUpTheBurst(app, proxyIp, forwardedFor: Client);

        Assert.Equal(Limited, await Post(app, proxyIp, forwardedFor: Client));
        Assert.Equal(PastTheLimiter, await Post(app, proxyIp, forwardedFor: OtherClient));
    }

    [Fact]
    public async Task ForwardedFor_ClientAddsItsOwnEntry_StillLimited()
    {
        using var app = LimitedApp(("TrustedProxies:0", Proxy));
        // A proxy appends the address it saw, so only the last entry is real; the rest is the client's claim.
        await UseUpTheBurst(app, Proxy, forwardedFor: $"198.51.100.1, {Client}");

        Assert.Equal(Limited, await Post(app, Proxy, forwardedFor: $"198.51.100.2, {Client}"));
    }

    [Fact]
    public async Task ForwardedFor_ThroughTwoTrustedProxies_LimitsTheRealClient()
    {
        using var app = LimitedApp(("TrustedProxies:0", Proxy), ("TrustedProxies:1", "192.0.2.7"));
        await UseUpTheBurst(app, Proxy, forwardedFor: $"{Client}, 192.0.2.7");

        Assert.Equal(Limited, await Post(app, Proxy, forwardedFor: $"{Client}, 192.0.2.7"));
        Assert.Equal(PastTheLimiter, await Post(app, Proxy, forwardedFor: $"{OtherClient}, 192.0.2.7"));
    }

    [Theory]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9")] // one IPv6 customer gets a whole /64
    [InlineData(Client, "::ffff:203.0.113.10")]
    public async Task TwoAddressesOfOneClient_ShareTheLimit(string first, string second)
    {
        using var app = LimitedApp();
        await UseUpTheBurst(app, first);

        Assert.Equal(Limited, await Post(app, second));
    }

    [Fact]
    public async Task DifferentIpv6Networks_LimitedSeparately()
    {
        using var app = LimitedApp();
        await UseUpTheBurst(app, "2001:db8:1:2::1");

        Assert.Equal(Limited, await Post(app, "2001:db8:1:2::1"));
        Assert.Equal(PastTheLimiter, await Post(app, "2001:db8:1:3::1"));
    }

    [Fact]
    public async Task NoPeerAddress_StillLimited()
    {
        using var app = LimitedApp();
        await UseUpTheBurst(app, remoteIp: null); // Kestrel on a Unix socket

        Assert.Equal(Limited, await Post(app, remoteIp: null));
    }

    [Fact]
    public async Task NoPeerAddress_WithTrustedProxies_LimitsTheRealClient()
    {
        // A proxy on a Unix socket is on the same machine; ASP.NET Core believes its header once any proxy is trusted.
        using var app = LimitedApp(("TrustedProxies:0", Proxy));
        await UseUpTheBurst(app, remoteIp: null, forwardedFor: Client);

        Assert.Equal(Limited, await Post(app, remoteIp: null, forwardedFor: Client));
        Assert.Equal(PastTheLimiter, await Post(app, remoteIp: null, forwardedFor: OtherClient));
    }

    [Fact]
    public async Task ForwardedHeadersFromAnyone_LimitOff_StillStarts()
    {
        using var app = LimitedApp(("Enabled", "false")).WithWebHostBuilder(b => b.UseSetting("ForwardedHeaders_Enabled", "true"));

        Assert.Equal(PastTheLimiter, await Post(app, Client));
    }
}
