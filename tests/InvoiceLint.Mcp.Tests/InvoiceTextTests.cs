using System.Text;

namespace InvoiceLint.Mcp.Tests;

/// <summary>The tool gets the invoice as text; the bytes it validates must match the XML declaration.</summary>
public class InvoiceTextTests(McpServerFixture server)
{
    [Fact]
    public void NoDeclaration_Utf8() =>
        Assert.Equal(Encoding.UTF8.GetBytes("<a>ä</a>"), InvoiceTools.ToBytes("<a>ä</a>"));

    [Fact]
    public void Utf8Declaration_Utf8() =>
        Assert.Equal(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?><a>ä</a>"),
            InvoiceTools.ToBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?><a>ä</a>"));

    [Theory]
    [InlineData("ISO-8859-1")]
    [InlineData("iso-8859-1")]
    [InlineData("latin1")]
    public void Latin1Declaration_EncodedAsDeclared(string name)
    {
        var xml = $"<?xml version='1.0' encoding='{name}'?><a>ä</a>";
        Assert.Equal(Encoding.Latin1.GetBytes(xml), InvoiceTools.ToBytes(xml));
    }

    [Fact]
    public void UnknownDeclaredEncoding_Utf8() =>
        Assert.Equal(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"x-nope\"?><a/>"),
            InvoiceTools.ToBytes("<?xml version=\"1.0\" encoding=\"x-nope\"?><a/>"));

    [Fact]
    public async Task ValidInvoiceDeclaredUtf16_Accepted()
    {
        var xml = Corpus.ValidUbl.Replace("encoding=\"UTF-8\"", "encoding=\"UTF-16\"", StringComparison.Ordinal);
        var result = await server.Client.CallToolAsync(
            "validate_invoice",
            new Dictionary<string, object?> { ["xml"] = xml },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.StructuredContent!.Value.GetProperty("isAccepted").GetBoolean());
    }
}
