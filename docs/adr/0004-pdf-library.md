# ADR 0004: Read ZUGFeRD / Factur-X PDFs through a small port, with PdfPig behind it

- Status: accepted, 19 Dec 2026

## Context

Many German invoices arrive as ZUGFeRD or Factur-X: a PDF/A-3 with the CII XML embedded as a
file (issue #4). InvoiceLint validates XML, so it needs to take that file out of the PDF. Any PDF
library can do that one job, and PDF libraries differ in licence, maintenance and API stability,
so the choice should be cheap to change. XML-only users should not pay for a PDF dependency.

## Decision

- **Port in Core.** Core defines `IPdfAttachmentReader.ReadAttachments(byte[] pdf)` returning
  `PdfAttachment(FileName, Content)`, and `PdfAttachmentReadException` for unreadable PDFs. No PDF
  library type appears in Core's API, and Core references no PDF library.
- **Rules stay in Core.** Recognising a PDF (`%PDF-` at byte 0), choosing the invoice attachment
  (by name, any folder part ignored, first match wins; else the only `.xml`), the size limit and
  the `PDF_*` findings live in `PdfInput` and `InvoiceValidator`. A reader only lists attachments,
  so a new reader cannot behave differently. `AFRelationship` is not checked.
- **Readers are untrusted.** Any exception from a reader (not only `PdfAttachmentReadException`),
  or a null list, becomes `PDF_UNREADABLE`; attachment names are cleaned of control characters,
  shortened and capped before they appear in a finding.
- **Port shape.** Synchronous and `byte[]`, because the PDF is already in memory and the XML path
  works the same way. Implementations must be thread-safe, since one validator is shared.
- **Adapter in its own package.** `Mdturin.InvoiceLint.Pdf.PdfPig` implements the port with
  PdfPig 0.1.16 (`Advanced.TryGetEmbeddedFiles`) and wraps every PdfPig exception in
  `PdfAttachmentReadException`. Applications plug it in through
  `InvoiceValidatorOptions.PdfAttachmentReader`; the CLI does so as its composition root.
- **Contract tests.** `PdfAttachmentReaderContract` (tests/InvoiceLint.Pdf.Tests) states what any
  reader must do: names and bytes, compressed streams, several files, no files, unreadable input.
  `TestPdf` writes the test PDFs, so no third-party sample files are needed.

## Alternatives considered

- **PDFsharp 6 (MIT).** No embedded-file API found; walking the catalog's name tree by hand is
  more code to maintain. Kept as the first fallback if PdfPig stops being maintained.
- **PROBIS-ZUGFeRD.PDF / ZUGFeRD-csharp (Apache-2.0).** Brings a full ZUGFeRD object model we do
  not need; InvoiceLint validates the XML itself. The original ZUGFeRD-csharp says it has reached
  the end of active development.
- **iText (AGPL), Aspose, Syncfusion, Nutrient (commercial).** Licences do not fit an Apache-2.0
  library.

## Consequences

- PdfPig is below 1.0, so minor versions may change its API. The version is pinned centrally
  (`Directory.Packages.props`), and the contract tests catch a change on upgrade.
- Swapping the library means a new adapter project whose tests inherit the contract; Core and its
  users' code do not change.
- PdfPig decompresses every embedded file fully in memory before Core checks `MaxInputBytes`, so a
  hostile PDF (decompression bomb, many attachments, deep nesting) can cost far more memory than
  its size. Until #9 bounds this, callers that accept untrusted PDFs should validate them in a
  process with a memory limit.
- A PDF with bytes before the `%PDF-` header (allowed within the first 1024 bytes) is treated as
  XML and rejected as not well-formed.
- Encrypted PDFs are not covered by the contract tests yet, so their behaviour is unverified; any
  exception PdfPig raises for them becomes `PDF_UNREADABLE`.
