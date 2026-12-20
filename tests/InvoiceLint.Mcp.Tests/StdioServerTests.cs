using ModelContextProtocol.Client;

namespace InvoiceLint.Mcp.Tests;

/// <summary>The real entry point in its own process: stdout must carry nothing but the protocol.</summary>
public class StdioServerTests
{
    [Fact]
    public async Task RealServerProcess_ValidatesOverStdio()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "invoicelint",
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "InvoiceLint.Mcp.dll")],
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);

        var result = await client.CallToolAsync(
            "validate_invoice", new Dictionary<string, object?> { ["xml"] = Corpus.NoBuyerReference }, cancellationToken: ct);

        Assert.Equal(McpSetup.ServerName, client.ServerInfo?.Name);
        Assert.False(result.StructuredContent!.Value.GetProperty("isAccepted").GetBoolean());
    }
}
