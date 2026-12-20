using ModelContextProtocol.Protocol;

namespace InvoiceLint.Mcp;

/// <summary>The InvoiceLint MCP server without a transport, so tests can host it on in-memory streams.</summary>
public static class McpSetup
{
    public const string ServerName = "invoicelint";

    public static IMcpServerBuilder AddInvoiceLintMcp(this IServiceCollection services)
    {
        // One validator per process: it is thread-safe, and building one compiles the rules.
        services.AddSingleton(_ => new InvoiceValidator());
        return services
            .AddMcpServer(o => o.ServerInfo = new Implementation
            {
                Name = ServerName,
                Version = typeof(McpSetup).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
            })
            .WithTools([typeof(InvoiceTools)]);
    }
}
