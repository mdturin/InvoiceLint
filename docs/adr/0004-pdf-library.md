# ADR 0004: Read ZUGFeRD / Factur-X PDFs through a small port, with PdfPig behind it

- Status: accepted, 19 Dec 2026; port made lazy and memory-bounded 20 Dec 2026 (#9)

## Context

Many German invoices arrive as ZUGFeRD or Factur-X: a PDF/A-3 with the CII XML embedded as a
file (issue #4). InvoiceLint validates XML, so it needs to take that file out of the PDF. Any PDF
library can do that one job, and PDF libraries differ in licence, maintenance and API stability,
so the choice should be cheap to change. XML-only users should not pay for a PDF dependency.

## Decision

- **Port in Core.** Core defines `IPdfAttachmentReader.Open(byte[] pdf, int maxDecodedBytes)`
  returning `IPdfAttachments` (the file names, and `Read(index)` to decompress one file), and
  `PdfAttachmentReadException` for unreadable PDFs. No PDF library type appears in Core's API, and
  Core references no PDF library.
- **Lazy and bounded (#9).** A PDF is untrusted, and a few KB of compressed data can inflate to
  gigabytes. Opening lists the files without decompressing them; Core picks the invoice by name
  and reads only that file. A reader may decompress at most `maxDecodedBytes` (Core passes
  `MaxInputBytes`) for the PDF's structure, and again for the file read; `Read` returns null when
  the file is larger, which Core reports as `INPUT_TOO_LARGE`. The first version returned every
  file already decompressed, so a large unrelated attachment or a flate bomb cost its full size.
- **Rules stay in Core.** Recognising a PDF (`%PDF-` at byte 0), choosing the invoice attachment
  (by name, any folder part ignored, first match wins; else the only `.xml`), the size limit and
  the `PDF_*` findings live in `PdfInput` and `InvoiceValidator`. A reader only lists attachments,
  so a new reader cannot behave differently. `AFRelationship` is not checked.
- **Readers are untrusted.** Any exception from a reader (not only `PdfAttachmentReadException`),
  or a null result, becomes `PDF_UNREADABLE`; attachment names are cleaned of control characters,
  shortened and capped before they appear in a finding.
- **Port shape.** Synchronous and `byte[]`, because the PDF is already in memory and the XML path
  works the same way. Implementations must be thread-safe, since one validator is shared.
- **Adapter in its own package.** `Mdturin.InvoiceLint.Pdf.PdfPig` implements the port with
  PdfPig 0.1.16 and wraps every PdfPig exception in `PdfAttachmentReadException`. It does not use
  PdfPig's `Advanced.TryGetEmbeddedFiles`, which decompresses every file at once: it walks the
  EmbeddedFiles name tree itself (iteratively, each node once) and decodes one stream on `Read`.
  It plugs a filter provider into PdfPig (`ParsingOptions.FilterProvider`) that counts every
  FlateDecode output against a budget before keeping it, by inflating once into a small buffer,
  and refuses all other filters (ZUGFeRD files, object streams and xref streams use FlateDecode;
  LZW or RunLength can expand without a cheap bound). A PNG/TIFF predictor makes PdfPig allocate
  and pad rows sized by /Columns, /Colors and /BitsPerComponent whatever the data, so the row
  length is computed first (as a `long`), charged, and values PdfPig would overflow on stop the
  decode. Because PdfPig catches some exceptions while repairing a PDF, the budget also records why
  it stopped, and the reader checks that afterwards. More than 1,000 embedded files
  (`MaxEmbeddedFiles`) make the PDF unreadable; an indirect /Filter is resolved as before. Applications plug it in through
  `InvoiceValidatorOptions.PdfAttachmentReader`; the CLI does so as its composition root.
- **Contract tests.** `PdfAttachmentReaderContract` (tests/InvoiceLint.Pdf.Tests) states what any
  reader must do: names and bytes, compressed streams, several files, no files, object and xref
  streams, unreadable input, a file over the limit, and hostile PDFs (a flate bomb as the invoice,
  500 bomb attachments, a bomb in the object stream, predictor parameters with huge or overflowing
  rows), each under an 8 MiB allocation ceiling measured after a warm-up.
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
- Memory for one PDF is bounded by its size plus about twice `MaxInputBytes` (structure budget
  and one file), plus PdfPig's parsed objects, which grow with the PDF's size, not with what its
  streams inflate to. Measured on 256 MiB flate bombs with a 1 MiB limit: about 0.3 MB allocated,
  where the first version allocated about 1 GB. Each FlateDecode stream that fits is inflated
  twice (count, then decode); that costs CPU, not memory.
- A PDF whose embedded invoice or structure uses a filter other than FlateDecode is now
  `PDF_UNREADABLE`. No such ZUGFeRD file is known; if one turns up, add that filter with a bound.
- `IPdfAttachmentReader` changed shape in 0.3.0 (breaking for anyone who implemented it) and
  `PdfAttachment` is gone. The port was one day old and had no known third-party implementation.
- A name that appears twice in the EmbeddedFiles tree is listed twice and the first match wins;
  PdfPig's dictionary kept the last. Such a PDF is malformed, so this was not kept compatible.
- Deeply nested PDFs (stack overflow) are #16, encrypted PDFs #17.
- A PDF with bytes before the `%PDF-` header (allowed within the first 1024 bytes) is treated as
  XML and rejected as not well-formed.
- Encrypted PDFs are not covered by the contract tests yet (#17), so their behaviour is
  unverified; any exception PdfPig raises for them becomes `PDF_UNREADABLE`.
