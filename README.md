# InvoiceLint

**Validate German e-invoices (XRechnung) in pure .NET, with the same verdicts as the KoSIT validator.**

[![CI](https://github.com/mdturin/InvoiceLint/actions/workflows/ci.yml/badge.svg)](https://github.com/mdturin/InvoiceLint/actions/workflows/ci.yml)
[![KoSIT parity](https://img.shields.io/badge/KoSIT%20parity-135%2F135%20files-brightgreen)](docs/adr/0002-parity-scope.md)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)

> Results mirror the KoSIT XRechnung rules; this is not legal advice.

## Why

Germany is moving all B2B invoicing to structured e-invoices (EN 16931: XRechnung or ZUGFeRD):

- **Since 1 Jan 2025** every domestic business must be able to *receive* e-invoices.
- **From 1 Jan 2027** companies with prior-year turnover above €800,000 must *issue* them.
- **From 1 Jan 2028** all B2B companies must issue them.

The reference validator from KoSIT (the German public-sector IT standards office) is a Java
application. .NET shops end up running a JVM sidecar, calling a remote service, or trusting a
partial port of the rules. InvoiceLint runs KoSIT's own rule files inside .NET, so there is no
Java and no network call, and the results match KoSIT's.

## Parity with KoSIT

CI runs **KoSIT validator 1.6.3** and InvoiceLint on the same corpus and fails on any difference:

| Corpus | Files | Identical to KoSIT |
|---|---:|---:|
| KoSIT XRechnung test suite (UBL and CII, all scenarios) | 86 | 86 |
| Generated negative cases, one edit each (42 distinct error codes in total) | 46 | 46 |
| Generated documents that match no scenario | 3 | 3 |
| **Total** | **135** | **135** |

"Identical" means the same accept/reject verdict, the same matched scenario, the same XML Schema
result, and the same set of Schematron findings (rule code and level). See
[How parity is checked](#how-parity-is-checked).

## Performance

Measured on an Intel Core i7-12700 with .NET 10.0.12 and a warmed-up, shared validator
([details](docs/benchmarks.md)):

| Invoice | Mean | P95 | Allocated |
|---|---:|---:|---:|
| Typical UBL invoice (KoSIT `01.01a`) | 2.93 ms | 2.95 ms | 6.4 MB |
| Typical CII invoice | 3.15 ms | 3.18 ms | 6.9 MB |
| Comprehensive UBL invoice (every field) | 21.9 ms | 22.9 ms | 33.0 MB |
| 8 typical invoices in parallel, per invoice | 1.10 ms | 1.13 ms | 6.2 MB |
| Cold start: compile every rule stylesheet | 0.82 s | | |

## Quick start

The packages are not on nuget.org yet. Download them from the
[v0.1.0 release](https://github.com/mdturin/InvoiceLint/releases/tag/v0.1.0) into a `packages` folder:

```bash
gh release download v0.1.0 -R mdturin/InvoiceLint -p "*.nupkg" -D packages
```

From the next release on, the packages are called `Mdturin.InvoiceLint` (library) and
`Mdturin.InvoiceLint.Cli` (tool). The id `InvoiceLint.Core` on nuget.org belongs to an unrelated
project. The v0.1.0 files below still use the old names.

### Library

```bash
dotnet nuget add source "$PWD/packages" --name invoicelint-local
dotnet add package InvoiceLint.Core --version 0.1.0
```

```csharp
using InvoiceLint;

// Create once and share: the validator is thread-safe and caches the compiled rules.
var validator = new InvoiceValidator();
validator.WarmUp(); // optional: compile the rules at startup instead of on the first invoice

ValidationResult result = validator.Validate(File.ReadAllBytes("invoice.xml"));

Console.WriteLine(result.IsAccepted ? "accepted" : "rejected");
Console.WriteLine($"scenario: {result.ScenarioName}, rules: {result.RulePackVersion}");
foreach (var f in result.Findings)
    Console.WriteLine($"{f.Severity} {f.Code} line {f.Line}: {f.Message}\n  {f.Hint}");

// result.ReportXml holds the full KoSIT-style VARL report.
```

`ValidateAsync(Stream)` reads at most `InvoiceValidatorOptions.MaxInputBytes` (10 MiB by default).

### Command line

```bash
dotnet tool install --global InvoiceLint.Cli --version 0.1.0 --add-source packages

invoicelint validate invoice.xml                      # human-readable
invoicelint validate *.xml --format json              # machine-readable
invoicelint validate invoice.xml --report-dir out     # also write KoSIT-style reports
invoicelint explain BR-DE-15                          # what a rule means and how to fix it
invoicelint --version                                 # tool and rule-pack version
```

```text
✖ REJECTED invoice.xml (EN16931 XRechnung (UBL Invoice))
  error   BR-DE-15      line 2    [BR-DE-15] Das Element "Buyer reference" (BT-10) muss übermittelt werden.
          hint: XRechnung needs the buyer reference (the Leitweg-ID for public buyers): add cbc:BuyerReference (UBL) or ram:BuyerReference (CII).
```

Exit codes: `0` all files accepted, `1` at least one rejected, `2` usage error or unreadable file.

### From source

```bash
git clone https://github.com/mdturin/InvoiceLint && cd InvoiceLint
dotnet test --solution InvoiceLint.slnx
dotnet pack src/InvoiceLint.Cli -c Release -o artifacts/pkg
dotnet tool install --global Mdturin.InvoiceLint.Cli --add-source artifacts/pkg
```

## How it works

InvoiceLint follows the same steps as the KoSIT validator, using KoSIT's own configuration files:

```mermaid
flowchart LR
    IN[/Invoice XML/] --> S1
    S1["1 · Load safely<br/>well-formed, no DTD,<br/>size limit"] --> S2
    S2["2 · Match scenario<br/>scenarios.xml XPath:<br/>UBL Invoice, CreditNote, CII"] --> S3
    S3["3 · XML Schema<br/>UBL 2.1 / CII D16B"] --> S4
    S4["4 · Schematron<br/>EN 16931 + XRechnung rules,<br/>XSLT 2.0 on SaxonCS-HE"] --> S5
    S5["5 · KoSIT report<br/>createReportInput →<br/>report XSL → VARL"] --> S6
    S6["6 · Accept rule<br/>scenario acceptMatch →<br/>verdict, findings, hints"] --> OUT[/ValidationResult/]
    S2 -. no scenario .-> S5
    S3 -. schema errors .-> S5
```

As in KoSIT, Schematron is skipped when the XML Schema step fails, and a document that matches
no scenario (for example a Peppol BIS invoice without the XRechnung customization ID) is
rejected with a `NO_SCENARIO` finding. Architecture decisions are in [`docs/adr`](docs/adr).

## How parity is checked

1. `scripts/kosit-oracle.sh` downloads KoSIT validator 1.6.3 (SHA-256 pinned), runs it over
   `tests/corpus/kosit` and `tests/corpus/generated`, and stores its reports.
2. `tests/InvoiceLint.Parity` validates the same files with InvoiceLint and compares both VARL
   reports with one parser: verdict, scenario, schema validity, and the set of Schematron
   `(code, level)` pairs.
3. The negative corpus is generated from `tests/corpus/mutations.json`: each entry removes or
   changes one element of a valid KoSIT invoice, aimed at one rule (an edit often trips
   related rules too). CI also checks that the corpus
   covers at least 30 distinct error codes (it covers 42).
4. Any difference fails the `parity` CI job. A known, accepted difference can only be listed in
   `tests/parity-allowlist.json` with a reason and an issue link. The list is empty.

XML Schema *messages* are worded by .NET instead of Xerces, so only the step's pass/fail is
compared ([ADR 0002](docs/adr/0002-parity-scope.md)).

## Updating the rules

The rules ship inside `InvoiceLint.Core` and are pinned by SHA-256
([ADR 0003](docs/adr/0003-embedded-rule-pack.md)). To move to a new KoSIT release:

```bash
scripts/update-rules.sh v2026-08-31        # the release tag from itplr-kosit/validator-configuration-xrechnung
scripts/kosit-oracle.sh                    # regenerate the KoSIT reference reports
dotnet test --solution InvoiceLint.slnx    # unit, CLI and parity tests
```

## Limits and roadmap

**v0.1 (this release)** validates XRechnung 3.0.2 (rule pack `xrechnung-3.0.2-2026-08-31`):
UBL Invoice, UBL CreditNote and CII, plus the extension and CVD scenarios KoSIT defines.

Not yet:

- **ZUGFeRD / Factur-X PDFs.** Extracting the embedded XML is planned for v1.1. Validate the XML part for now.
- **Other countries' CIUS** and Peppol BIS rules beyond what KoSIT's configuration includes.
- XML Schema messages are .NET's wording, not Xerces'.
- One unexplained `AccessViolationException` inside SaxonCS was seen once during benchmarking
  ([known issues](docs/known-issues.md)).

**v1 (planned, Feb 2027):** an HTTP API, an MCP server so AI assistants can validate invoices,
an Angular web UI, and a hosted demo.

## Credits

- [KoSIT](https://github.com/itplr-kosit): the XRechnung
  [validator configuration](https://github.com/itplr-kosit/validator-configuration-xrechnung),
  [test suite](https://github.com/itplr-kosit/xrechnung-testsuite) and
  [validator](https://github.com/itplr-kosit/validator) (Apache-2.0).
- [SaxonCS-HE](https://www.saxonica.com/) by Saxonica (MPL-2.0) runs the XSLT 2.0 rules.
- [BenchmarkDotNet](https://benchmarkdotnet.org/), [System.CommandLine](https://github.com/dotnet/command-line-api)
  and [xUnit](https://xunit.net/).

InvoiceLint is not affiliated with or endorsed by KoSIT. See [NOTICE](NOTICE).

## License

[Apache-2.0](LICENSE) © 2026 Md. Mujahedul Azad
