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

Packages on nuget.org: `Mdturin.InvoiceLint` (library), `Mdturin.InvoiceLint.Cli`
(command-line tool) and `Mdturin.InvoiceLint.Pdf.PdfPig` (optional ZUGFeRD / Factur-X PDF input).
All need .NET 10.

### Library

```bash
dotnet add package Mdturin.InvoiceLint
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

### ZUGFeRD / Factur-X PDFs

A ZUGFeRD or Factur-X invoice is a PDF with the CII XML embedded as a file. Add the PDF package
and plug its reader in; the PDF then gets exactly the result its embedded XML would get.

```bash
dotnet add package Mdturin.InvoiceLint.Pdf.PdfPig
```

```csharp
using InvoiceLint;
using InvoiceLint.Pdf.PdfPig;

var validator = new InvoiceValidator(new InvoiceValidatorOptions
{
    PdfAttachmentReader = new PdfPigAttachmentReader(),
});
ValidationResult result = validator.Validate(File.ReadAllBytes("invoice.pdf")); // XML still works too
```

The embedded file is found by name (`factur-x.xml`, `zugferd-invoice.xml`, `xrechnung.xml`,
case-insensitive), or else it must be the PDF's only `.xml` attachment. Only the XML is validated:
PDF/A-3 conformance and whether the visible PDF matches the XML are not checked. Without a reader,
PDF input is rejected with `PDF_READER_MISSING`; an unreadable PDF gives `PDF_UNREADABLE`, and a PDF
without invoice XML gives `PDF_NO_INVOICE`. An encrypted PDF that opens without a password (only an
owner password restricts editing or printing; RC4 and AES up to 256 bits) is validated like any
other. One that needs a password to open gives `PDF_UNREADABLE`, saying it is encrypted.

The core library depends only on the small `IPdfAttachmentReader` interface, so XML-only users
don't pull in a PDF library, and the PDF library can be replaced
([ADR 0004](docs/adr/0004-pdf-library.md)).

### Command line

```bash
dotnet tool install --global Mdturin.InvoiceLint.Cli

invoicelint validate invoice.xml                      # human-readable
invoicelint validate invoice.pdf                      # ZUGFeRD / Factur-X PDF (embedded XML)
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

### HTTP API

`src/InvoiceLint.Api` is a small ASP.NET Core service. Run the container image
(linux-x64 and linux-arm64, non-root, published on every release):

```bash
docker run --rm -p 8080:8080 ghcr.io/mdturin/invoicelint

curl -X POST http://localhost:8080/validate \
     -H "Content-Type: application/xml" --data-binary @samples/demo-invoice.xml
curl http://localhost:8080/health
```

The image also runs with a read-only root filesystem if `/tmp` is writable
(`docker run --read-only --tmpfs /tmp …`); the rules are unpacked there at startup.
From source: `dotnet run -c Release --project src/InvoiceLint.Api --urls http://localhost:5080`;
build the image yourself with `dotnet publish src/InvoiceLint.Api -t:PublishContainer`
([ADR 0005](docs/adr/0005-container-image.md)).

```json
{
  "isAccepted": false,
  "scenarioName": "EN16931 XRechnung (UBL Invoice)",
  "rulePackVersion": "xrechnung-3.0.2-2026-08-31",
  "findings": [
    { "code": "BR-DE-15", "severity": "error", "line": 2, "column": 2, "source": "schematron",
      "message": "[BR-DE-15] Das Element \"Buyer reference\" (BT-10) muss übermittelt werden.",
      "xPath": "/Q{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice[1]",
      "hint": "XRechnung needs the buyer reference …" }
  ]
}
```

| Response | When |
|---|---|
| `200` with the result above | the invoice was validated, accepted or not (malformed XML is a finding, as in KoSIT) |
| `400` problem details | empty body, or the body is not XML (JSON, text, a PDF) |
| `401` problem details | the `X-Api-Key` header is missing or wrong (only when keys are set, see below) |
| `413` problem details | body larger than `InvoiceLint:MaxInputBytes` (default 10 MiB; env `InvoiceLint__MaxInputBytes`) |
| `429` problem details with `Retry-After` | the client is over the rate limit (only when it is turned on, see below) |

`GET /health` answers once the rules are compiled at startup. It needs no key and is never limited.

**API keys.** Without keys, anyone who can reach the API can use it, and the startup log says so.
Set one or more keys, and `POST /validate` needs one of them in the `X-Api-Key` header:

```bash
export INVOICELINT_KEY="$(openssl rand -hex 32)"
docker run --rm -p 8080:8080 -e InvoiceLint__ApiKeys__0="$INVOICELINT_KEY" ghcr.io/mdturin/invoicelint

curl -X POST http://localhost:8080/validate -H "X-Api-Key: $INVOICELINT_KEY" \
     -H "Content-Type: application/xml" --data-binary @samples/demo-invoice.xml
```

Keys are read at startup. To change one, add the new key as `InvoiceLint__ApiKeys__1` and restart;
both work while you move the clients over, then remove the old one and restart. The key is sent as
it is, so use HTTPS (a reverse proxy) outside a private network.

**Rate limit.** Off by default. When it is on, each client address may send `Burst` requests to
`POST /validate` at once and then `PerMinute` a minute. Requests with a wrong API key count too.

| Setting (`InvoiceLint__RateLimit__…`) | Default | Meaning |
|---|---|---|
| `Enabled` | `false` | turns the limit on |
| `Burst` | `10` | requests a client may send at once |
| `PerMinute` | `30` | requests a minute after that |
| `TrustedProxies__0`, `__1`, … | none | reverse proxies (IP address or CIDR network) whose `X-Forwarded-For` is believed |

```bash
# A public instance behind a reverse proxy at 10.0.0.5, with invoices up to 1 MiB
docker run --rm -p 8080:8080 \
  -e InvoiceLint__MaxInputBytes=1048576 \
  -e InvoiceLint__RateLimit__Enabled=true \
  -e InvoiceLint__RateLimit__TrustedProxies__0=10.0.0.5 \
  ghcr.io/mdturin/invoicelint
```

Behind a proxy, set `TrustedProxies`, or all clients share one limit. Use the address the API sees,
which in Docker can be the network's gateway instead of the proxy's own address. The API does not
start with the limit on and `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, because that believes
`X-Forwarded-For` from anyone. The limit counts requests, not CPU time, and a 10 MB invoice takes
seconds, so lower `MaxInputBytes` on a public instance too ([ADR 0006](docs/adr/0006-rate-limiting.md)).

### MCP server (AI assistants)

`src/InvoiceLint.Mcp` is an [MCP](https://modelcontextprotocol.io) server over stdio, so an AI
assistant (Claude Desktop, Claude Code, VS Code) can check the invoices it writes or reviews. It
has two read-only tools:

| Tool | Input | Output |
|---|---|---|
| `validate_invoice` | the invoice XML as text | `isAccepted`, `scenarioName`, `rulePackVersion` and the findings (`code`, `level`, `message`, `line`, `column`, `hint`), as structured content and as JSON text |
| `explain_rule` | a rule code such as `BR-DE-15` | the plain-English hint for that rule |

It is published on NuGet as the .NET tool `Mdturin.InvoiceLint.Mcp` (from v0.4.0). With the
.NET 10 SDK installed, `dnx` downloads and starts it, so there is nothing to install by hand:

```bash
# Claude Code
claude mcp add invoicelint -- dnx Mdturin.InvoiceLint.Mcp --yes
```

Claude Desktop (`claude_desktop_config.json`; in VS Code's `.vscode/mcp.json` the key is
`servers` instead of `mcpServers`):

```json
{
  "mcpServers": {
    "invoicelint": {
      "command": "dnx",
      "args": ["Mdturin.InvoiceLint.Mcp", "--yes"]
    }
  }
}
```

Add `@<version>` to the package id (`Mdturin.InvoiceLint.Mcp@0.4.0`) to pin a version. From a
clone instead: `dotnet publish src/InvoiceLint.Mcp -c Release -o ~/invoicelint-mcp`, then use
`dotnet` as the command and the absolute path of `InvoiceLint.Mcp.dll` as the argument.

The server compiles the rules when it starts (about 3 s), then answers a validation in tens of
milliseconds. It logs to stderr only. Invoices up to 10 MiB are validated; a document that declares
another encoding than UTF-8 (ISO-8859-1, UTF-16) is read as declared. A short example:

> **You:** Is this XRechnung OK to send? *(pastes the invoice XML)*
>
> **Assistant** calls `validate_invoice` and gets `isAccepted: false` with one error,
> `BR-DE-15`, line 2.
>
> **Assistant:** Not yet: it would be rejected. The buyer reference (BT-10) is missing; for a
> public buyer that is the Leitweg-ID. Add it as `<cbc:BuyerReference>`, and the invoice
> passes (the other message, `BR-DE-TMP-32`, is only
> information).

PDF input and an HTTP transport are not part of the MCP server; use the CLI or the HTTP API for
PDFs.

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

**v0.1** validates XRechnung 3.0.2 (rule pack `xrechnung-3.0.2-2026-08-31`):
UBL Invoice, UBL CreditNote and CII, plus the extension and CVD scenarios KoSIT defines.
**v0.2** adds ZUGFeRD / Factur-X PDF input (the embedded XML is validated), an HTTP API and its container image.
**v0.3** hardens PDF input: decompression is bounded by `MaxInputBytes`, deeply nested PDFs cannot crash the process, and a PDF that needs a password gets a clear finding.
**v0.4** adds an MCP server for AI assistants (on NuGet, started with `dnx`), and an optional rate limit and API keys for the HTTP API.

Not yet:

- **PDF checks beyond the XML.** PDF/A-3 conformance and whether the visible PDF matches the
  embedded XML are not checked.
- **Untrusted PDFs.** Decompression is bounded by `MaxInputBytes` and deeply nested PDFs cannot
  crash the process, but CPU time is not limited; validate untrusted PDFs in a process you can
  restart.
- **Passwords.** There is no way to pass a password for a PDF that needs one to open.
- **Other countries' CIUS** and Peppol BIS rules beyond what KoSIT's configuration includes.
- XML Schema messages are .NET's wording, not Xerces'.
- One unexplained `AccessViolationException` inside SaxonCS was seen once during benchmarking
  ([known issues](docs/known-issues.md)).

**v1 (planned, Feb 2027):** an Angular web UI and a hosted demo. The MCP server for AI
assistants is in (see above).

## Credits

- [KoSIT](https://github.com/itplr-kosit): the XRechnung
  [validator configuration](https://github.com/itplr-kosit/validator-configuration-xrechnung),
  [test suite](https://github.com/itplr-kosit/xrechnung-testsuite) and
  [validator](https://github.com/itplr-kosit/validator) (Apache-2.0).
- [SaxonCS-HE](https://www.saxonica.com/) by Saxonica (MPL-2.0) runs the XSLT 2.0 rules.
- [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0) reads the XML embedded in ZUGFeRD / Factur-X PDFs.
- [BenchmarkDotNet](https://benchmarkdotnet.org/), [System.CommandLine](https://github.com/dotnet/command-line-api)
  and [xUnit](https://xunit.net/).

InvoiceLint is not affiliated with or endorsed by KoSIT. See [NOTICE](NOTICE).

## License

[Apache-2.0](LICENSE) © 2026 Md. Mujahedul Azad
