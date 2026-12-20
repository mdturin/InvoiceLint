using InvoiceLint.Hints;
using ModelContextProtocol.Protocol;

namespace InvoiceLint.Mcp.Tests;

public class ExplainRuleToolTests(McpServerFixture server)
{
    private async Task<string> Explain(string code)
    {
        var result = await server.Client.CallToolAsync(
            "explain_rule",
            new Dictionary<string, object?> { ["code"] = code },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        return Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
    }

    [Fact]
    public async Task KnownRule_ReturnsItsHint() =>
        Assert.Equal($"BR-DE-15: {RuleHints.Default.For("BR-DE-15")}", await Explain("BR-DE-15"));

    [Theory]
    [InlineData("br-de-15")]
    [InlineData("  BR-DE-15 ")]
    public async Task Code_IgnoresCaseAndSpaces(string code) =>
        Assert.StartsWith("BR-DE-15: ", await Explain(code));

    [Fact]
    public async Task UnknownRule_SaysThereIsNoHint() =>
        Assert.StartsWith("No hint yet for XX-99.", await Explain("XX-99"));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyCode_AsksForOne(string code) =>
        Assert.Equal("Give a rule code from a finding, for example BR-DE-15.", await Explain(code));
}
