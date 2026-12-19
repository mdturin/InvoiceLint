using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace InvoiceLint.Api.Tests;

public class StartupTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public void InvalidMaxInputBytes_FailsAtStartup(string value)
    {
        // Options are validated before the validator is built, so this starts no second validator (#10).
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("InvoiceLint:MaxInputBytes", value));

        var ex = Record.Exception(() => app.CreateClient());

        Assert.IsType<OptionsValidationException>(ex);
        Assert.Contains("MaxInputBytes", ex.Message);
    }
}
