using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace InvoiceLint.Mcp.Tests;

public class ValidateInvoiceToolTests(McpServerFixture server)
{
    private async Task<JsonElement> Validate(string xml)
    {
        var result = await server.Client.CallToolAsync(
            "validate_invoice",
            new Dictionary<string, object?> { ["xml"] = xml },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.NotNull(result.StructuredContent);
        return result.StructuredContent.Value;
    }

    [Fact]
    public async Task ValidInvoice_Accepted()
    {
        var report = await Validate(Corpus.ValidUbl);

        Assert.True(report.GetProperty("isAccepted").GetBoolean());
        Assert.Equal("EN16931 XRechnung (UBL Invoice)", report.GetProperty("scenarioName").GetString());
        Assert.False(string.IsNullOrEmpty(report.GetProperty("rulePackVersion").GetString()));
        Assert.DoesNotContain(report.GetProperty("findings").EnumerateArray(), f => f.GetProperty("level").GetString() == "error");
    }

    [Fact]
    public async Task InvalidInvoice_RejectedWithRuleCodeLevelMessageAndHint()
    {
        var report = await Validate(Corpus.NoBuyerReference);

        Assert.False(report.GetProperty("isAccepted").GetBoolean());
        var finding = Assert.Single(report.GetProperty("findings").EnumerateArray(), f => f.GetProperty("code").GetString() == "BR-DE-15");
        Assert.Equal("error", finding.GetProperty("level").GetString());
        Assert.False(string.IsNullOrEmpty(finding.GetProperty("message").GetString()));
        Assert.False(string.IsNullOrEmpty(finding.GetProperty("hint").GetString()));
        Assert.True(finding.GetProperty("line").GetInt32() > 0);
    }

    [Fact]
    public async Task NotXml_RejectedWithXmlFinding()
    {
        var report = await Validate("this is not an invoice");

        Assert.False(report.GetProperty("isAccepted").GetBoolean());
        Assert.Contains(report.GetProperty("findings").EnumerateArray(), f => f.GetProperty("code").GetString() == "XML");
    }

    [Fact]
    public async Task Result_AlsoHasTheReportAsText()
    {
        var result = await server.Client.CallToolAsync(
            "validate_invoice",
            new Dictionary<string, object?> { ["xml"] = Corpus.NoBuyerReference },
            cancellationToken: TestContext.Current.CancellationToken);

        // Clients that ignore structured content still get the report.
        var text = Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
        Assert.Contains("BR-DE-15", text);
    }
}
