# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

InvoiceLint validates German XRechnung e-invoices (UBL Invoice, UBL CreditNote, CII) in pure .NET 10 and must give **the same verdicts as the KoSIT Java validator 1.6.3**. It does this by running KoSIT's own rule files (XSD + Schematron compiled to XSLT 2.0) on SaxonCS-HE, not by re-implementing rules. Fidelity to KoSIT is the product; never hand-port or "fix" a rule in C#.

## Commands

Build settings (`Directory.Build.props`): net10.0, nullable on, `TreatWarningsAsErrors=true`, central package versions in `Directory.Packages.props`. Tests use xUnit v3 on Microsoft.Testing.Platform (`global.json`), so `dotnet test` takes `--project`/`--solution`, not a positional path.

```bash
dotnet build InvoiceLint.slnx
dotnet test --solution InvoiceLint.slnx                        # everything (parity tests skip locally without oracle reports)
dotnet test --project tests/InvoiceLint.Core.Tests             # library unit tests
dotnet test --project tests/InvoiceLint.Cli.Tests              # CLI tests
dotnet test --project tests/InvoiceLint.Pdf.Tests              # PDF reader contract + ZUGFeRD end to end
dotnet test --project tests/InvoiceLint.Api.Tests              # HTTP API (WebApplicationFactory)
dotnet test --project tests/InvoiceLint.Mcp.Tests              # MCP server (in-process client over pipes)
dotnet test --project tests/InvoiceLint.Core.Tests --filter-method "*For_BrDe15_ReturnsHint"   # single test
dotnet test --project tests/InvoiceLint.Core.Tests --filter-class "*RuleHintsTests"             # single class

# Parity gate (needs Java 11+, bash): run KoSIT over the corpus, then compare
scripts/kosit-oracle.sh                                        # writes artifacts/kosit/**-report.xml
dotnet test --project tests/InvoiceLint.Parity

# Regenerate the negative corpus after editing tests/corpus/mutations.json
dotnet run --project tools/InvoiceLint.Mutator -- tests/corpus/mutations.json tests/corpus/kosit tests/corpus/generated

# Benchmarks (CI runs the Dry job as a smoke test)
dotnet run -c Release --project bench/InvoiceLint.Benchmarks -- --filter '*' --job Dry

# Container image of the API (needs Docker to run, not to build), then its smoke test
dotnet publish src/InvoiceLint.Api -c Release -t:PublishContainer -p ContainerImageTag=dev
docker run -d -p 8080:8080 mdturin/invoicelint:dev && scripts/container-smoke.sh http://localhost:8080

# Run the CLI from source
dotnet run --project src/InvoiceLint.Cli -- validate invoice.xml [--format json] [--report-dir out]
dotnet run --project src/InvoiceLint.Cli -- explain BR-DE-15
```

CLI exit codes: `0` all accepted, `1` any rejected, `2` usage error or unreadable file.

## Architecture

`InvoiceValidator` (src/InvoiceLint.Core) mirrors the KoSIT pipeline step by step, driven by KoSIT's `scenarios.xml`:

1. `XmlInput` loads the bytes safely (no DTD, no external resolution, max nesting depth, size limit) into a Saxon `XdmNode`. Malformed input becomes findings, never exceptions.
2. `ScenarioCatalog` matches the document against each scenario's XPath `match` → `Scenario` (schemas, Schematron XSLs, report XSL, acceptMatch). No match → `NO_SCENARIO`.
3. `XmlSchemaStep` validates with `System.Xml.Schema`. As in KoSIT, **Schematron is skipped when XSD fails**.
4. `SchematronStep` runs each Schematron XSLT (compiled once via `CompiledRuleCache`) and yields SVRL.
5. `CreateReportInputBuilder` builds KoSIT's `createReportInput` document; `ReportStep` runs KoSIT's report XSL to produce the VARL report, and evaluates the scenario's `acceptMatch` for the verdict.
6. `FindingReader` turns VARL messages into `Finding`s; `SvrlLocation` resolves line/column by walking KoSIT's `/Q{ns}name[n]` paths (deliberately *not* compiling an XPath per finding, see known issues); `RuleHints` attaches plain-English hints from `Hints/hints.en.json`.

**PDF input** (ADR 0004): `Validate` checks for `%PDF-` first. `PdfInput` picks the embedded invoice (`factur-x.xml`, `zugferd-invoice.xml`, `xrechnung.xml`, else the only `.xml`) from what `InvoiceValidatorOptions.PdfAttachmentReader` returns, then validates that XML. Core never references a PDF library; `src/InvoiceLint.Pdf.PdfPig` is the only adapter, and every adapter's tests inherit `PdfAttachmentReaderContract` (tests/InvoiceLint.Pdf.Tests). Keep PDF-library types out of Core.

**HTTP API** (`src/InvoiceLint.Api`, not packed): minimal API with one singleton `InvoiceValidator`, warmed up before `app.Run`. `POST /validate` reads the body itself (bounded by `InvoiceLint:MaxInputBytes`; Kestrel's limit is one byte more so the endpoint answers 413), returns 400 problem details for non-XML, 200 with the result otherwise. `ClientRateLimit` (ADR 0006, off by default) puts a token bucket per client address on `/validate` and believes `X-Forwarded-For` only from the configured proxies; never add `UseForwardedHeaders` with empty proxy lists, that trusts everyone. `ApiKeyCheck` (off without keys in `InvoiceLint:ApiKeys`) is an endpoint filter on `/validate`, so it runs after the limiter and wrong keys count against the limit; never put a key in a log or error message. Tests share one app via an assembly fixture: never give a test class its own factory (two validators in one process can hit #10). A test that needs other settings uses `factory.WithSettings`, which borrows the shared app's validator.

**MCP server** (`src/InvoiceLint.Mcp`, stdio, packed as the .NET tool `Mdturin.InvoiceLint.Mcp` with NuGet package type `McpServer`): `McpSetup.AddInvoiceLintMcp` registers one singleton `InvoiceValidator` and the tools in `InvoiceTools` (`validate_invoice`, `explain_rule`); `Program` adds the stdio transport and warms the validator up before `RunAsync`. stdout is the protocol, so logs go to stderr only. Tests host the same setup on in-memory pipes (`WithStreamServerTransport`) in one assembly fixture, for the same reason as the API tests. `.mcp/server.json` is a template: the pack target `WriteMcpServerJson` fills in `$(Version)`, so its versions always match the package. `PackedToolTests` check the .nupkg and start it with `dotnet dnx`; they skip unless `INVOICELINT_MCP_PACKAGE_DIR` is set, and `scripts/mcp-package-test.sh <dir>` (CI and release) fails if they skipped.

`ValidationResult` carries the verdict, scenario, findings, the full VARL `ReportXml` and `RulePackVersion`. Rule-processing failures (`SaxonApiException`, `RuleProcessingException`) become a `PROCESSING_ERROR` finding rather than throwing.

**Rule pack** (`Rules/RulePack.cs`, ADR 0003): `rules/*.zip` is embedded in Core.dll, checked against a pinned SHA-256 (`ExpectedSha256`), and extracted atomically to a per-user cache (`%LOCALAPPDATA%\InvoiceLint\rules\<sha256>`), re-verified on each process start. Changing the zip requires `scripts/update-rules.sh <tag>`, which rewrites the zip name, hash and version string everywhere (`RulePack.cs`, Core csproj, oracle script) — don't edit those by hand.

**Thread-safety invariants** (docs/known-issues.md): one `InvoiceValidator` is thread-safe and meant to be shared. `XsltExecutable` is cached and shared; transformers and `XsltCompiler` are created per use. Validator *construction* is serialized under a process-wide lock and the first instance evaluates every scenario match once, because SaxonCS's one-time static setup is not thread-safe. `ColdStartConcurrencyTests` guards this by spawning `tests/InvoiceLint.ConcurrencyProbe` as a cold child process — keep that lock and warm-up when touching the constructor.

## Parity gate

ADR 0002 defines what "identical to KoSIT" means: same verdict, same scenario, same XSD step pass/fail (messages differ: .NET vs Xerces wording), and the same *set* of Schematron `(code, level)` pairs. `tests/InvoiceLint.Parity` compares both VARL reports with one parser (`VarlSummary`). Locally, missing oracle reports make parity tests **skip**; with `CI=true` they fail. Accepted differences go only in `tests/parity-allowlist.json` with a reason and issue link (currently empty).

Corpus: `tests/corpus/kosit` is the vendored KoSIT test suite (don't edit). `tests/corpus/generated` is produced by `tools/InvoiceLint.Mutator` from `tests/corpus/mutations.json` (one remove/change per entry against a valid KoSIT invoice). `MutationsTests.Generated_UpToDate` fails if the committed files are stale, and the parity suite requires ≥30 distinct error codes in the generated corpus. After adding a mutation: regenerate, rerun `scripts/kosit-oracle.sh`, rerun parity.

`RuleHintsTests.HintsFile_EveryKeyIsAKnownRuleId` checks that every key in `hints.en.json` exists in the rule pack.

## CI / release

`.github/workflows/ci.yml`: `build-test` (all test projects, benchmark dry run), `container` (builds the API image, runs it read-only, `scripts/container-smoke.sh`) and `parity` (Java 21, KoSIT oracle, Parity tests). `release.yml` runs on `v*` tags; the tag must match `<Version>` in `Directory.Build.props` or the release fails. Its `image` job then pushes `ghcr.io/mdturin/invoicelint` per architecture, smoke-tests each pushed image, and joins them with `docker buildx imagetools create` (not the SDK's multi-RID publish, which truncates labels: ADR 0005). The image base is `noble-chiseled-extra`: SaxonCS needs ICU, so never switch to `InvariantGlobalization`.

Docs to update alongside behavior changes: `CHANGELOG.md` (Keep a Changelog), ADRs in `docs/adr`, `docs/known-issues.md`. `docs/` and the changelog are history and are intentionally not rewritten by `update-rules.sh`.
