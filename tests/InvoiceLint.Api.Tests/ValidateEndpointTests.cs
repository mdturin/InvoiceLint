using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace InvoiceLint.Api.Tests;

public class ValidateEndpointTests(ApiFactory factory)
{
    private static readonly string Corpus = Path.Combine(RepoRoot(), "tests", "corpus");
    private static readonly byte[] ValidUbl = File.ReadAllBytes(Path.Combine(Corpus, "kosit", "business-cases", "standard", "01.01a-INVOICE_ubl.xml"));
    private static readonly byte[] NoBuyerReference = File.ReadAllBytes(Path.Combine(Corpus, "generated", "ubl-no-buyer-reference.xml"));

    private readonly HttpClient _client = factory.CreateClient();

    private static ByteArrayContent Xml(byte[] body)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        return content;
    }

    private async Task<(HttpStatusCode Status, JsonElement Json, string? MediaType)> Post(HttpContent content)
    {
        using var response = await _client.PostAsync("/validate", content, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(text);
        return (response.StatusCode, json.RootElement.Clone(), response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Post_ValidInvoice_200Accepted()
    {
        var (status, json, mediaType) = await Post(Xml(ValidUbl));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("application/json", mediaType);
        Assert.True(json.GetProperty("isAccepted").GetBoolean());
        Assert.Equal("EN16931 XRechnung (UBL Invoice)", json.GetProperty("scenarioName").GetString());
        Assert.False(string.IsNullOrEmpty(json.GetProperty("rulePackVersion").GetString()));
    }

    [Fact]
    public async Task Post_InvalidInvoice_200RejectedWithFindings()
    {
        var (status, json, _) = await Post(Xml(NoBuyerReference));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(json.GetProperty("isAccepted").GetBoolean());
        var finding = Assert.Single(json.GetProperty("findings").EnumerateArray(), f => f.GetProperty("code").GetString() == "BR-DE-15");
        Assert.Equal("error", finding.GetProperty("severity").GetString());
        Assert.Equal("schematron", finding.GetProperty("source").GetString());
        Assert.True(finding.GetProperty("line").GetInt32() > 0);
        Assert.False(string.IsNullOrEmpty(finding.GetProperty("message").GetString()));
        Assert.False(string.IsNullOrEmpty(finding.GetProperty("hint").GetString()));
    }

    [Fact]
    public async Task Post_Response_HasNoReportXml()
    {
        var (_, json, _) = await Post(Xml(ValidUbl));

        Assert.False(json.TryGetProperty("reportXml", out _));
    }

    [Fact]
    public async Task Post_MalformedXml_200RejectedWithFinding()
    {
        var (status, json, _) = await Post(Xml("<Invoice><unclosed>"u8.ToArray()));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(json.GetProperty("isAccepted").GetBoolean());
        Assert.Contains(json.GetProperty("findings").EnumerateArray(), f => f.GetProperty("source").GetString() == "wellformedness");
    }

    [Fact]
    public async Task Post_WithBomAndLeadingWhitespace_IsValidated()
    {
        var (status, json, _) = await Post(Xml([0xEF, 0xBB, 0xBF, .. "\r\n  "u8.ToArray(), .. ValidUbl]));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(json.TryGetProperty("isAccepted", out _));
    }

    [Fact]
    public async Task Post_WithoutContentType_IsValidated()
    {
        var (status, json, _) = await Post(new ByteArrayContent(ValidUbl));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(json.GetProperty("isAccepted").GetBoolean());
    }

    public static TheoryData<string, byte[]> NotXml => new()
    {
        { "empty", [] },
        { "whitespace", "  \r\n\t "u8.ToArray() },
        { "text", "hello"u8.ToArray() },
        { "json", "{\"invoice\":1}"u8.ToArray() },
        { "pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n") },
    };

    [Theory]
    [MemberData(nameof(NotXml))]
    public async Task Post_NotXml_400ProblemDetails(string name, byte[] body)
    {
        var (status, json, mediaType) = await Post(Xml(body));

        Assert.True(status == HttpStatusCode.BadRequest, $"{name}: {status}");
        Assert.Equal("application/problem+json", mediaType);
        Assert.Equal(400, json.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(json.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task Post_OverTheSizeLimit_413ProblemDetails()
    {
        var body = new byte[ApiFactory.MaxInputBytes + 1];
        body.AsSpan().Fill((byte)' ');
        body[0] = (byte)'<';

        var (status, json, mediaType) = await Post(Xml(body));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
        Assert.Equal("application/problem+json", mediaType);
        Assert.Contains(ApiFactory.MaxInputBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Post_ExactlyAtTheSizeLimit_IsValidated()
    {
        var body = new byte[ApiFactory.MaxInputBytes];
        body.AsSpan().Fill((byte)' ');
        ValidUbl.CopyTo(body, 0);

        var (status, json, _) = await Post(Xml(body));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(json.GetProperty("isAccepted").GetBoolean());
    }

    [Fact]
    public async Task Post_ParallelRequests_AllAccepted()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Post(Xml(ValidUbl))));

        Assert.All(responses, r => Assert.True(r.Json.GetProperty("isAccepted").GetBoolean()));
    }

    [Fact]
    public async Task Get_Validate_405()
    {
        using var response = await _client.GetAsync("/validate", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Contains("POST", response.Content.Headers.Allow);
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (InvoiceLint.slnx) not found.");
    }
}
