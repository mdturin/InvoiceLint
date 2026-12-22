using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace InvoiceLint.Api;

/// <summary>Lets a request through only with a configured key in the <c>X-Api-Key</c> header.</summary>
internal static class ApiKeyCheck
{
    private const string Header = "X-Api-Key";
    private const string Setting = $"{ApiOptions.Section}:{nameof(ApiOptions.ApiKeys)}";

    public static void AddApiKeyCheck(this IServiceCollection services) =>
        // Both mistakes could leave the API open or a client locked out. The messages never contain a key.
        services.AddOptions<ApiOptions>()
            .Validate<IConfiguration>(
                // An empty value without keys may be a variable nobody filled in. A JSON [] looks the same.
                (api, config) => config[Setting] is null || (config[Setting] == "" && api.ApiKeys.Length > 0),
                $"{Setting} is a list: set {Setting}:0, {Setting}:1 and so on (InvoiceLint__ApiKeys__0), or leave it out to need no key.")
            .Validate(
                api => api.ApiKeys.All(key => !string.IsNullOrEmpty(key) && key.All(c => c is > ' ' and <= '~')),
                $"Every key in {Setting} needs at least one character, and only visible ASCII characters without spaces.");

    /// <summary>Asks for a key when any is configured; otherwise the endpoint stays open, with a warning in the log.</summary>
    public static RouteHandlerBuilder RequireApiKey(this RouteHandlerBuilder endpoint, WebApplication app)
    {
        var keys = app.Services.GetRequiredService<IOptions<ApiOptions>>().Value.ApiKeys;
        if (keys.Length == 0)
        {
            app.Logger.LogWarning("No keys in {Setting}: anyone who can reach this API can use POST /validate.", Setting);
            return endpoint;
        }

        var hashes = Array.ConvertAll(keys, Hash);
        return endpoint.AddEndpointFilter((context, next) =>
            IsKnown(context.HttpContext.Request.Headers[Header].ToString(), hashes)
                ? next(context)
                : ValueTask.FromResult<object?>(Unauthorized(context.HttpContext)));
    }

    private static bool IsKnown(string key, byte[][] hashes)
    {
        // Hashes have one length, so the comparison takes the same time however close a guess is,
        // and every key is compared, so the time does not tell which one matched either.
        var hash = Hash(key);
        var known = false;
        foreach (var candidate in hashes)
            known |= CryptographicOperations.FixedTimeEquals(hash, candidate);
        return known;
    }

    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary>The same answer for a missing and a wrong key.</summary>
    private static IResult Unauthorized(HttpContext http)
    {
        http.Response.Headers.WWWAuthenticate = "ApiKey"; // HTTP asks for this header with every 401.
        return Results.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "API key needed",
            detail: $"Send a valid API key in the {Header} header.");
    }
}
