using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace InvoiceLint.Api.Tests;

/// <summary>
/// The optional <c>X-Api-Key</c> check on <c>POST /validate</c> (#29). Most bodies are not XML, so a
/// request that gets past the check answers 400 without running a validation.
/// </summary>
public class ApiKeyTests(ApiFactory factory)
{
    private const HttpStatusCode PastTheCheck = HttpStatusCode.BadRequest;
    private const string Key = "test-key-one";
    private const string NewKey = "test-key-two-is-longer";

    private static async Task<HttpResponseMessage> Post(
        WebApplicationFactory<Program> app, string? key, string body = "not xml")
    {
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/validate") { Content = new StringContent(body) };
        if (key is not null)
            request.Headers.Add("X-Api-Key", key);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task NoKey_401ProblemDetails()
    {
        using var app = factory.WithSettings(("ApiKeys:0", Key));

        using var response = await Post(app, key: null);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(401, json.RootElement.GetProperty("status").GetInt32());
        Assert.Contains("X-Api-Key", json.RootElement.GetProperty("detail").GetString());
        Assert.Equal("ApiKey", response.Headers.WwwAuthenticate.ToString());
    }

    [Theory]
    [InlineData("test-key-onf")]
    [InlineData("test-key-on")]
    [InlineData("test-key-one1")]
    [InlineData("TEST-KEY-ONE")]
    [InlineData("")]
    public async Task WrongKey_SameResponseAsNoKey(string wrong)
    {
        using var app = factory.WithSettings(("ApiKeys:0", Key), ("ApiKeys:1", NewKey));

        using var missing = await Post(app, key: null);
        using var response = await Post(app, wrong);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(await WithoutTraceId(missing), await WithoutTraceId(response));
    }

    private static async Task<string> WithoutTraceId(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var fields = json.RootElement.EnumerateObject().Where(p => p.Name != "traceId").Select(p => p.ToString());
        return $"{response.StatusCode} {response.Headers.WwwAuthenticate} {string.Join(',', fields)}";
    }

    [Fact]
    public async Task ValidKey_200()
    {
        using var app = factory.WithSettings(("ApiKeys:0", Key));
        var invoice = await File.ReadAllTextAsync(
            Path.Combine(ValidateEndpointTests.RepoRoot(), "samples", "demo-invoice.xml"), TestContext.Current.CancellationToken);

        using var response = await Post(app, Key, invoice);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(json.RootElement.GetProperty("isAccepted").GetBoolean());
    }

    [Fact]
    public async Task TwoKeys_EitherWorks()
    {
        using var app = factory.WithSettings(("ApiKeys:0", Key), ("ApiKeys:1", NewKey));

        using var first = await Post(app, Key);
        using var second = await Post(app, NewKey);

        Assert.Equal(PastTheCheck, first.StatusCode);
        Assert.Equal(PastTheCheck, second.StatusCode);
    }

    [Fact]
    public async Task NoKeysConfigured_Open()
    {
        using var without = await Post(factory, key: null);
        using var with = await Post(factory, "any-key");

        Assert.Equal(PastTheCheck, without.StatusCode);
        Assert.Equal(PastTheCheck, with.StatusCode);
    }

    [Fact]
    public async Task Health_NeedsNoKey()
    {
        using var app = factory.WithSettings(("ApiKeys:0", Key));
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task WrongKeys_CountAgainstTheRateLimit()
    {
        // Guessing keys must not be free, so the limit comes before the key check.
        using var app = factory.WithSettings(
            ("ApiKeys:0", Key), ("RateLimit:Enabled", "true"), ("RateLimit:Burst", "2"), ("RateLimit:PerMinute", "1"));

        for (var i = 0; i < 2; i++)
        {
            using var guess = await Post(app, "guess-" + i);
            Assert.Equal(HttpStatusCode.Unauthorized, guess.StatusCode);
        }
        using var third = await Post(app, "guess-3");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public void NoKeysConfigured_OneStartupWarning()
    {
        Assert.Single(StartupWarnings(), w => w.Contains("InvoiceLint:ApiKeys"));
    }

    [Fact]
    public async Task KeysConfigured_NoWarningAndNoKeyInTheLog()
    {
        var log = new CollectingLoggerProvider();
        using var app = WithLog(log, ("ApiKeys:0", Key));

        using var wrong = await Post(app, "wrong-key-value");
        using var right = await Post(app, Key);

        Assert.NotEmpty(log.Entries);
        Assert.DoesNotContain(log.Entries, e => e.Message.Contains("InvoiceLint:ApiKeys"));
        Assert.DoesNotContain(log.Entries, e => e.Message.Contains(Key) || e.Message.Contains("wrong-key-value"));
    }

    private List<string> StartupWarnings()
    {
        var log = new CollectingLoggerProvider();
        using var app = WithLog(log);
        using var client = app.CreateClient();
        return [.. log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message)];
    }

    private WebApplicationFactory<Program> WithLog(CollectingLoggerProvider log, params (string Key, string Value)[] settings) =>
        factory.WithSettings(settings).WithWebHostBuilder(b => b.ConfigureLogging(logging => logging
            .AddProvider(log)
            .AddFilter<CollectingLoggerProvider>(null, LogLevel.Trace)));

    private sealed class CollectingLoggerProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception)));

        public void Dispose() { }
    }
}
