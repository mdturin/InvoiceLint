# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.4.0] - 2026-12-22

### Added

- MCP server `src/InvoiceLint.Mcp` (stdio) with the read-only tools `validate_invoice` (verdict,
  scenario and findings as structured content) and `explain_rule` (the hint for a rule code), so AI
  assistants can validate invoices (#7). The XML text is encoded as its declaration says.
  Built on the official MCP C# SDK.
- The MCP server is published as the .NET tool `Mdturin.InvoiceLint.Mcp` (NuGet package type
  `McpServer`, with `.mcp/server.json`), so clients start it with `dnx Mdturin.InvoiceLint.Mcp --yes` (#24).
  CI and the release test the packed tool through `dnx` (`scripts/mcp-package-test.sh`).
- HTTP API: optional rate limit per client address on `POST /validate` (#28), off by default
  (`InvoiceLint:RateLimit:Enabled`, `Burst`, `PerMinute`). Over the limit the API answers `429`
  problem details with `Retry-After`; `/health` is never limited. `X-Forwarded-For` is only
  believed from the proxies in `InvoiceLint:RateLimit:TrustedProxies` (ADR 0006).
- HTTP API: optional API keys (#29). With one or more keys in `InvoiceLint:ApiKeys`,
  `POST /validate` answers `401` problem details unless the `X-Api-Key` header has one of them;
  `/health` stays open. Without keys the API is open as before and logs a warning at startup.

## [0.3.0] - 2026-12-20

### Changed

- **Breaking:** `IPdfAttachmentReader` is lazy (#9). `Open(byte[] pdf, int maxDecodedBytes)`
  returns `IPdfAttachments`: the file names, and `Read(index)` to decompress one file (null when it
  is larger than the limit). `PdfAttachment` is removed. The validator picks the invoice by name
  and reads only that file, so other attachments are never decompressed.
- A PDF whose invoice or internal streams use a filter other than FlateDecode, whose predictor
  parameters are invalid, or that has more than 1,000 embedded files gets `PDF_UNREADABLE`.

### Fixed

- A hostile PDF could make the PDF reader allocate far more memory than the PDF's size (#9). The
  PdfPig reader now decompresses at most `MaxInputBytes` for the PDF's structure and again for the
  invoice, predictor rows included. In the tests, 256 MiB flate bombs with a 1 MiB limit allocate
  about 0.3 MB instead of about 1 GB, and predictor parameters that made PdfPig allocate about
  700 MB are refused before any row is allocated. A bomb as the invoice gives `INPUT_TOO_LARGE`, a
  bomb in an object stream `PDF_UNREADABLE`, and a large unrelated attachment is never
  decompressed. What remains grows with the PDF's own size (PdfPig's parsed objects).
- A PDF with a deep page tree or `/Names /Dests` tree could crash the process with a stack
  overflow, which .NET cannot catch (#16). A page tree 10,000 levels deep was enough, and a
  `/Dests` node listing itself as its own kid took a few hundred bytes. The PdfPig reader now opens
  the PDF behind an empty decoy catalog, so PdfPig never walks those trees, and the invoice is read
  as usual. Arrays or dictionaries nested deeper than 256 still give `PDF_UNREADABLE`. Encrypted
  PDFs without a user password are still read (now tested with RC4 and AES files).
- A PDF that needs a password to open gave PdfPig's raw message (#17). `PDF_UNREADABLE` now says
  the PDF is encrypted and that only encrypted PDFs which open without a password (owner password
  only) can be read. Those are validated like any other PDF; this is now in the contract tests,
  with RC4, AES-128, AES-256 and a real KoSIT invoice.

## [0.2.0] - 2026-12-19

### Added

- ZUGFeRD / Factur-X PDF input (#4). `InvoiceValidator.Validate` recognises a PDF, takes the
  embedded invoice XML (`factur-x.xml`, `zugferd-invoice.xml`, `xrechnung.xml`, or the only
  `.xml` attachment) and validates it exactly like the XML. New findings: `PDF_READER_MISSING`,
  `PDF_UNREADABLE`, `PDF_NO_INVOICE`.
- `IPdfAttachmentReader` and `InvoiceValidatorOptions.PdfAttachmentReader`: Core stays free of any
  PDF library; the new package `Mdturin.InvoiceLint.Pdf.PdfPig` provides a reader built on PdfPig
  (ADR 0004).
- The CLI validates `.pdf` files.
- HTTP API (#5): `src/InvoiceLint.Api`, `POST /validate` (invoice XML in, result JSON out),
  `GET /health`; 400 for an empty or non-XML body, 413 above `InvoiceLint:MaxInputBytes`.
- Container image of the HTTP API (#6): `ghcr.io/mdturin/invoicelint`, linux-x64 and linux-arm64,
  non-root, chiseled Ubuntu base with ICU, built with `dotnet publish -t:PublishContainer`
  (ADR 0005). The release workflow pushes `<version>` and `latest`; CI smoke-tests the image on
  every pull request (`scripts/container-smoke.sh`).

### Fixed

- A valid invoice could be rejected when several validators started at the same time in a cold
  process: the KoSIT report lost its `rep:assessment`, or a Schematron stylesheet compiled or ran
  wrongly (#10). The first validator in a process now validates a non-invoice and a sample UBL
  and CII invoice while it is built (about 1 s more at startup for single-syntax apps), and a
  report without an assessment always gives a `PROCESSING_ERROR` finding.

### Changed

- Input starting with `%PDF-` now gets `PDF_*` findings instead of an XML well-formedness error.

### Known issues

- Reading a hostile PDF can use much more memory than the PDF's size (#9).

## [0.1.1] - 2026-12-18

First release on nuget.org. Validation behaviour is the same as 0.1.0.

### Changed

- NuGet package ids are now `Mdturin.InvoiceLint` (was `InvoiceLint.Core`) and
  `Mdturin.InvoiceLint.Cli` (was `InvoiceLint.Cli`), because the id `InvoiceLint.Core` on
  nuget.org belongs to an unrelated project. Namespaces, assembly names and the `invoicelint`
  command are unchanged.
- Releases are pushed to nuget.org from GitHub Actions with Trusted Publishing (short-lived
  OIDC-based key, no stored API key).

## [0.1.0] - 2026-12-12

### Added

- `InvoiceLint.Core`: validates XRechnung 3.0.2 invoices (UBL Invoice, UBL CreditNote, CII) in
  pure .NET 10. It runs KoSIT's own pipeline: scenario match, XML Schema, Schematron (XSLT via
  SaxonCS-HE) and the KoSIT report, and returns the same verdict.
- Findings with rule code, severity, message, line and column, plus plain-English hints for
  31 common rules.
- KoSIT-style VARL report XML for every validation.
- Embedded rule pack `xrechnung-3.0.2-2026-08-31`, SHA-256 checked (ADR 0003).
- `invoicelint` CLI (`dotnet tool`): `validate` (text or JSON, optional report files),
  `explain <code>`, `--version`.
- Parity gate in CI against KoSIT validator 1.6.3: 135 of 135 corpus files identical
  (86 KoSIT test-suite invoices, 49 generated negative cases covering 42 error codes).
- BenchmarkDotNet suite: typical invoice p95 2.95 ms, cold start 0.82 s.
- Hardened input handling: DTDs prohibited, 10 MiB default size limit, nesting limited to 256
  levels, no external resolution; corrupted input is rejected, never thrown.

[Unreleased]: https://github.com/mdturin/InvoiceLint/compare/v0.4.0...HEAD
[0.4.0]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.4.0
[0.3.0]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.3.0
[0.2.0]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.2.0
[0.1.1]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.1.1
[0.1.0]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.1.0
