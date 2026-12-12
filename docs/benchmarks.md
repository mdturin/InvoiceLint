# Benchmarks

Measured 12 Dec 2026 with BenchmarkDotNet 0.15.8:

- **Machine:** 12th Gen Intel Core i7-12700 (12 cores / 20 threads), Windows 11
- **Runtime:** .NET 10.0.12 (SDK 10.0.401), x64 RyuJIT, Release build
- **Rule pack:** `xrechnung-3.0.2-2026-08-31`

Reproduce with `dotnet run -c Release --project bench/InvoiceLint.Benchmarks -- --filter '*'`.

## Warm validation (shared, warmed-up `InvoiceValidator`)

| Benchmark | Input | Mean | P95 | Allocated |
|---|---|---:|---:|---:|
| `Validate_Typical` | KoSIT `01.01a` UBL invoice (2 lines) | 2.93 ms | 2.95 ms | 6.4 MB |
| `Validate_Cii` | KoSIT `01.01a` CII invoice | 3.15 ms | 3.18 ms | 6.9 MB |
| `Validate_Comprehensive` | KoSIT `01.01_comprehensive_test` UBL (all fields) | 21.9 ms | 22.9 ms | 33.0 MB |
| `Validate_Parallel8` | 8 typical invoices at once, per invoice | 1.10 ms | 1.13 ms | 6.2 MB |

Each validation runs the full KoSIT pipeline:
1. XML Schema validation.
2. The EN 16931 and XRechnung Schematron stylesheets.
3. KoSIT's report stylesheet.

## Cold start

| Benchmark | What it does | Mean |
|---|---|---:|
| `ColdStart_WarmUp` | `new InvoiceValidator()` plus `WarmUp()`, compiling every stylesheet in the rule pack | 0.82 s |

The first run in a process is slower (about 2 s), because the .NET JIT also compiles SaxonCS.

## Against the targets in the design doc

| Target | Limit | Result |
|---|---|---|
| Compile all rules at startup | < 15 s | 0.82 s |
| Typical invoice, warm, p95 | < 250 ms | 2.95 ms |
