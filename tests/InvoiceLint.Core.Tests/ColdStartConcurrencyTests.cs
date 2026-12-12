using System.Diagnostics;

namespace InvoiceLint.Tests;

public class ColdStartConcurrencyTests
{
    // SaxonCS's one-time static setup is not thread-safe: validators built at the same time in a
    // cold process could compile a scenario match wrongly and reject every valid invoice.
    [Fact]
    public async Task ValidatorsBuiltInParallelInAColdProcess_AllAcceptAValidInvoice()
    {
        var probe = Path.Combine(AppContext.BaseDirectory, "InvoiceLint.ConcurrencyProbe.dll");
        var invoice = TestPaths.Corpus("business-cases/standard/01.01a-INVOICE_ubl.xml");

        // The race hit about half of all cold processes before the fix; three runs catch it reliably.
        for (var run = 0; run < 3; run++)
        {
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(probe);
            start.ArgumentList.Add(invoice);
            using var process = Process.Start(start)!;
            var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);

            Assert.True(process.ExitCode == 0, $"run {run}: exit {process.ExitCode}\n{output}\n{error}");
        }
    }
}
