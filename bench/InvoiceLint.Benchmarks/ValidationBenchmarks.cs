using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;

namespace InvoiceLint.Benchmarks;

internal static class Corpus
{
    private static readonly string Root = FindRepoRoot();

    public static byte[] Read(string relative) =>
        File.ReadAllBytes(Path.Combine(Root, "tests", "corpus", "kosit", relative));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}

public sealed class P95Config : ManualConfig
{
    public P95Config() => AddColumn(StatisticColumn.P95);
}

/// <summary>Warm validation: the validator and its compiled rules already exist.</summary>
[MemoryDiagnoser]
[Config(typeof(P95Config))]
public class ValidationBenchmarks
{
    private InvoiceValidator _validator = null!;
    private byte[] _typical = null!;
    private byte[] _comprehensive = null!;
    private byte[] _cii = null!;

    [GlobalSetup]
    public void Setup()
    {
        _validator = new InvoiceValidator();
        _validator.WarmUp();
        _typical = Corpus.Read("business-cases/standard/01.01a-INVOICE_ubl.xml");
        _comprehensive = Corpus.Read("technical-cases/cius/01.01_comprehensive_test_ubl.xml");
        _cii = Corpus.Read("business-cases/standard/01.01a-INVOICE_uncefact.xml");
    }

    [Benchmark(Baseline = true)]
    public ValidationResult Validate_Typical() => _validator.Validate(_typical);

    [Benchmark]
    public ValidationResult Validate_Comprehensive() => _validator.Validate(_comprehensive);

    [Benchmark]
    public ValidationResult Validate_Cii() => _validator.Validate(_cii);

    /// <summary>8 typical invoices validated at the same time on one shared validator.</summary>
    [Benchmark(OperationsPerInvoke = 8)]
    public void Validate_Parallel8() =>
        Parallel.For(0, 8, _ => _validator.Validate(_typical));
}

/// <summary>Cold start: a new validator that compiles every stylesheet.</summary>
[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 5)]
public class ColdStartBenchmarks
{
    [Benchmark]
    public InvoiceValidator ColdStart_WarmUp()
    {
        var validator = new InvoiceValidator();
        validator.WarmUp();
        return validator;
    }
}
