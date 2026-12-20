using System.IO.Compression;
using System.Text.Json;
using ModelContextProtocol.Client;

namespace InvoiceLint.Mcp.Tests;

/// <summary>
/// The NuGet package as a client gets it: started with <c>dotnet dnx</c> from a folder that holds the packed
/// .nupkg. Runs only when <c>INVOICELINT_MCP_PACKAGE_DIR</c> names that folder (CI packs and sets it).
/// </summary>
public class PackedToolTests
{
    private const string PackageId = "Mdturin.InvoiceLint.Mcp";
    private static readonly string? PackageDir = Environment.GetEnvironmentVariable("INVOICELINT_MCP_PACKAGE_DIR");
    private static readonly string Version = typeof(McpSetup).Assembly.GetName().Version!.ToString(3);

    private static string Nupkg()
    {
        Assert.SkipWhen(PackageDir is null, "INVOICELINT_MCP_PACKAGE_DIR is not set; run `dotnet pack src/InvoiceLint.Mcp -o <dir>` and set it.");
        var path = Path.Combine(PackageDir!, $"{PackageId}.{Version}.nupkg");
        Assert.True(File.Exists(path), $"{path} not found");
        return path;
    }

    [Fact]
    public void Package_IsAnMcpServerToolWithMatchingServerJson()
    {
        using var zip = ZipFile.OpenRead(Nupkg());

        var nuspec = new StreamReader(zip.GetEntry($"{PackageId}.nuspec")!.Open()).ReadToEnd();
        Assert.Contains("<packageType name=\"McpServer\" />", nuspec);
        Assert.Contains("<packageType name=\"DotnetTool\" />", nuspec);

        using var json = JsonDocument.Parse(zip.GetEntry(".mcp/server.json")!.Open());
        var root = json.RootElement;
        Assert.Equal(Version, root.GetProperty("version").GetString());
        var package = Assert.Single(root.GetProperty("packages").EnumerateArray());
        Assert.Equal("nuget", package.GetProperty("registryType").GetString());
        Assert.Equal(PackageId, package.GetProperty("identifier").GetString());
        Assert.Equal(Version, package.GetProperty("version").GetString());
        Assert.Equal("stdio", package.GetProperty("transport").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Dnx_StartsThePackageAndValidates()
    {
        Nupkg();
        var ct = TestContext.Current.CancellationToken;
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "invoicelint-dnx",
            Command = "dotnet",
            Arguments = ["dnx", $"{PackageId}@{Version}", "--yes", "--add-source", PackageDir!],
            // The first start downloads and unpacks the tool.
            ShutdownTimeout = TimeSpan.FromSeconds(10),
        });
        await using var client = await McpClient.CreateAsync(
            transport, new McpClientOptions { InitializationTimeout = TimeSpan.FromMinutes(2) }, cancellationToken: ct);

        var result = await client.CallToolAsync(
            "validate_invoice", new Dictionary<string, object?> { ["xml"] = Corpus.NoBuyerReference }, cancellationToken: ct);

        Assert.Equal(Version, client.ServerInfo?.Version);
        Assert.False(result.StructuredContent!.Value.GetProperty("isAccepted").GetBoolean());
    }
}
