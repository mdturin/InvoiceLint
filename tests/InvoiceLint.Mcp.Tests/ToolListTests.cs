namespace InvoiceLint.Mcp.Tests;

public class ToolListTests(McpServerFixture server)
{
    [Fact]
    public void ServerInfo_IsInvoiceLint() =>
        Assert.Equal(McpSetup.ServerName, server.Client.ServerInfo?.Name);

    [Fact]
    public async Task ListTools_HasBothToolsAsReadOnly()
    {
        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["explain_rule", "validate_invoice"], tools.Select(t => t.Name).Order());
        Assert.All(tools, t =>
        {
            Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
        });
    }

    [Fact]
    public async Task ListTools_ValidateInvoiceAdvertisesItsOutputSchema()
    {
        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        var schema = Assert.Single(tools, t => t.Name == "validate_invoice").ProtocolTool.OutputSchema;
        Assert.NotNull(schema);
        var properties = schema.Value.GetProperty("properties");
        Assert.True(properties.TryGetProperty("isAccepted", out _));
        Assert.True(properties.TryGetProperty("findings", out _));
    }
}
