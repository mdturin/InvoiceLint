using System.Diagnostics;

namespace InvoiceLint.Tests;

public class ColdStartConcurrencyTests
{
    // SaxonCS's one-time static setup is not thread-safe: validators built at the same time in a
    // cold process could compile a scenario match wrongly and reject every valid invoice.
    [Fact]
    public async Task ValidatorsBuiltInParallelInAColdProcess_AllAcceptAValidInvoice()
    {
        // The race hit about half of all cold processes before the fix; three runs catch it reliably.
        for (var run = 0; run < 3; run++)
            await AssertProbeAccepts($"run {run}", Invoice());
    }

    // #10: a validator that runs its report stylesheet for the first time while another validator
    // in the same cold process is still compiling its rules could get a report with no
    // rep:assessment, so a valid invoice was rejected without any error finding.
    [Fact]
    public async Task SecondValidatorStartingWhileTheFirstCompiles_AcceptsAValidInvoice()
    {
        // Before the fix 7 of 10 cold processes failed with this invoice at 200 ms (24 of 60 over all
        // invoice mixes and delays); six runs at three delays catch it with well over 95 % probability.
        foreach (var delayMs in new[] { 100, 200, 300, 100, 200, 300 })
            await AssertProbeAccepts($"delay {delayMs} ms", "--staggered", Invoice(), delayMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string Invoice() => TestPaths.Corpus("business-cases/standard/01.01a-INVOICE_ubl.xml");

    private static async Task AssertProbeAccepts(string label, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "InvoiceLint.ConcurrencyProbe.dll"));
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.True(process.ExitCode == 0, $"{label}: exit {process.ExitCode}\n{output}\n{error}");
    }
}
