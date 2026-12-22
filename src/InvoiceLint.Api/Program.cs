using System.Text.Json;
using System.Text.Json.Serialization;
using InvoiceLint;
using InvoiceLint.Api;
using InvoiceLint.Rules;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<ApiOptions>()
    .Bind(builder.Configuration.GetSection(ApiOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
// One validator per process: it is thread-safe, and building one compiles the rules.
builder.Services.AddSingleton(sp => new InvoiceValidator(new InvoiceValidatorOptions
{
    MaxInputBytes = sp.GetRequiredService<IOptions<ApiOptions>>().Value.MaxInputBytes,
}));
builder.Services.AddProblemDetails();
builder.Services.AddClientRateLimit();
builder.Services.AddApiKeyCheck();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddOptions<KestrelServerOptions>()
    .Configure<IOptions<ApiOptions>>((kestrel, api) =>
        // One byte over the limit, so the endpoint sees the overflow and answers 413 itself.
        kestrel.Limits.MaxRequestBodySize = api.Value.MaxInputBytes + 1L);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseClientRateLimit();

// The limit is middleware and the key check an endpoint filter, so wrong keys count against the limit.
app.MapPost("/validate", ValidateEndpoint.HandleAsync)
    .RequireRateLimiting(ClientRateLimit.Policy)
    .RequireApiKey(app);
// The API always uses the embedded default rule pack (the validator above gets no RulePack option).
var rulePackVersion = RulePack.LoadDefault().Version;
app.MapGet("/health", () => Results.Ok(new { Status = "ok", RulePackVersion = rulePackVersion }));

// Compile every stylesheet before accepting traffic, so /health means ready and the first request is fast.
app.Services.GetRequiredService<InvoiceValidator>().WarmUp();

app.Run();

/// <summary>Entry point; public so integration tests can host the app.</summary>
public partial class Program;
