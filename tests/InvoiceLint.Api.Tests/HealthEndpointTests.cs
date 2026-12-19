using System.Net;
using System.Text.Json;

namespace InvoiceLint.Api.Tests;

public class HealthEndpointTests(ApiFactory factory)
{
    [Fact]
    public async Task Get_Health_200WithRulePackVersion()
    {
        using var response = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("rulePackVersion").GetString()));
    }
}
