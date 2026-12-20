using System.IO.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace InvoiceLint.Mcp.Tests;

/// <summary>
/// The real server setup (<see cref="McpSetup.AddInvoiceLintMcp"/>) hosted on in-memory pipes instead of
/// stdio, and an MCP client connected to it. Shared by all test classes (see AssemblyInfo.cs).
/// </summary>
public sealed class McpServerFixture : IAsyncLifetime
{
    private readonly Pipe _clientToServer = new();
    private readonly Pipe _serverToClient = new();
    private IHost? _host;

    public McpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddInvoiceLintMcp()
            .WithStreamServerTransport(_clientToServer.Reader.AsStream(), _serverToClient.Writer.AsStream());
        _host = builder.Build();
        await _host.StartAsync();

        Client = await McpClient.CreateAsync(
            new StreamClientTransport(_clientToServer.Writer.AsStream(), _serverToClient.Reader.AsStream()));
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
    }
}
