using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using IPNetwork = System.Net.IPNetwork;

namespace InvoiceLint.Api;

/// <summary>One token bucket per client address, see docs/adr/0006-rate-limiting.md.</summary>
internal static class ClientRateLimit
{
    /// <summary>Name of the policy; endpoints opt in with <c>RequireRateLimiting</c>.</summary>
    public const string Policy = "per-client";

    public static void AddClientRateLimit(this IServiceCollection services)
    {
        // Two mistakes that would otherwise go unnoticed until clients are limited wrongly.
        services.AddOptions<ApiOptions>()
            .Validate<IConfiguration>(
                (_, config) => string.IsNullOrEmpty(config[$"{ApiOptions.Section}:RateLimit:TrustedProxies"]),
                "RateLimit:TrustedProxies is a list: set TrustedProxies:0, TrustedProxies:1 and so on (InvoiceLint__RateLimit__TrustedProxies__0).")
            .Validate<IConfiguration>(
                (api, config) => !api.RateLimit.Enabled || !string.Equals(config["ForwardedHeaders_Enabled"], "true", StringComparison.OrdinalIgnoreCase),
                "ASPNETCORE_FORWARDEDHEADERS_ENABLED believes X-Forwarded-For from anyone, so clients could dodge the rate limit. "
                + "Turn it off and list the proxies in RateLimit:TrustedProxies.");

        services.AddRateLimiter(limiter => limiter.OnRejected = RejectAsync);
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<ApiOptions>>((limiter, api) =>
        {
            var limit = api.Value.RateLimit;
            limiter.AddPolicy(Policy, http => RateLimitPartition.GetTokenBucketLimiter(
                ClientKey(http.Connection.RemoteIpAddress),
                _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = limit.Burst,
                    // One token at a time, so Retry-After is the wait for one request and not the rest of a window.
                    TokensPerPeriod = 1,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1) / limit.PerMinute,
                    QueueLimit = 0,
                }));
        });
    }

    /// <summary>Adds the limiter when it is configured; without it the policy on an endpoint does nothing.</summary>
    public static void UseClientRateLimit(this WebApplication app)
    {
        var limit = app.Services.GetRequiredService<IOptions<ApiOptions>>().Value.RateLimit;
        if (!limit.Enabled)
            return;

        // With no known proxy at all, the middleware would believe everyone, so leave it out.
        if (limit.TrustedProxies.Length > 0)
            app.UseForwardedHeaders(TrustOnly(limit.TrustedProxies));
        app.UseRateLimiter();
    }

    private static ForwardedHeadersOptions TrustOnly(string[] proxies)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor,
            // Walk back through every trusted proxy and stop at the first address that is not one.
            ForwardLimit = null,
        };
        // Loopback is trusted by default; trust only what is configured.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in proxies)
        {
            if (IPAddress.TryParse(proxy, out var address))
                options.KnownProxies.Add(address);
            else
                options.KnownIPNetworks.Add(IPNetwork.Parse(proxy));
        }
        return options;
    }

    /// <summary>The address a client is counted under.</summary>
    private static IPAddress ClientKey(IPAddress? address)
    {
        if (address is null)
            return IPAddress.None; // No peer address (a Unix socket): all such requests share one bucket.
        if (address.IsIPv4MappedToIPv6)
            return address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return address;

        // One IPv6 customer usually has a whole /64 and could switch address for every request.
        var bytes = address.GetAddressBytes();
        bytes.AsSpan(8).Clear();
        return new IPAddress(bytes);
    }

    private static async ValueTask RejectAsync(OnRejectedContext rejected, CancellationToken ct)
    {
        if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
            rejected.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        await Results.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too many requests",
            detail: "This client is over the request limit. Wait for the number of seconds in the Retry-After header, then try again.")
            .ExecuteAsync(rejected.HttpContext);
    }
}
