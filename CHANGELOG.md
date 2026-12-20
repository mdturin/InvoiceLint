# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/).

## [Unreleased]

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

[Unreleased]: https://github.com/mdturin/InvoiceLint/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.2.0
[0.1.1]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.1.1
[0.1.0]: https://github.com/mdturin/InvoiceLint/releases/tag/v0.1.0
