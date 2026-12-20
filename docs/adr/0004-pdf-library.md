# ADR 0004: Read ZUGFeRD / Factur-X PDFs through a small port, with PdfPig behind it

- Status: accepted, 19 Dec 2026; port made lazy and memory-bounded 20 Dec 2026 (#9); deep nesting survived 20 Dec 2026 (#16); encrypted PDFs defined 20 Dec 2026 (#17)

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
  (`MaxEmbeddedFiles`) make the PDF unreadable; an indirect /Filter is resolved as before.
- **Deep nesting (#16).** A stack overflow cannot be caught in .NET; it ends the process. PdfPig
  limits nested arrays, dictionaries and reference chains to 256 (`ParsingOptions.MaxStackDepth`,
  set explicitly), but `PdfDocument.Open` also walks the whole page tree and the `/Names /Dests`
  name tree with unguarded recursion, and the latter does not notice cycles. A page tree 10,000
  levels deep, a `/Dests` tree 5,000 deep, or one `/Dests` node that is its own kid killed the
  process. The adapter therefore never lets PdfPig see the PDF's catalog: it opens a copy with an
  incremental update appended (`CatalogDecoy`), an empty catalog and page tree whose trailer
  points back (`/Prev`) to the original cross-reference data. PdfPig gives the newest trailer
  precedence, so it opens the empty catalog. The original trailer is then picked from
  `CrossReferenceTable.Parts` by PdfPig's own rule (the last section in the file that names a
  catalog), and only the original catalog's EmbeddedFiles tree is walked. An encrypted PDF is
  opened twice: the second copy's trailer carries the original `/Encrypt` and `/ID`, so PdfPig
  decrypts as before. Damaged files keep PdfPig's repairs: with no usable `startxref` the decoy's
  `/Prev` points past the end of the file, so PdfPig searches the whole file as it would have, and
  the appended section, last in the file, still wins; when no cross-reference section names the
  original catalog, the last `trailer` dictionary in the file is used (PdfPig's own last resort,
  tried for the last 8 `trailer` keywords only). A run of 61 hostile and damaged files gave the
  same result as `main` for every file except those that crashed `main` with a stack overflow.
  Applications plug it in through
  `InvoiceValidatorOptions.PdfAttachmentReader`; the CLI does so as its composition root.
- **Contract tests.** `PdfAttachmentReaderContract` (tests/InvoiceLint.Pdf.Tests) states what any
  reader must do: names and bytes, compressed streams, several files, no files, object and xref
  streams, unreadable input, a file over the limit, and hostile PDFs (a flate bomb as the invoice,
  500 bomb attachments, a bomb in the object stream, predictor parameters with huge or overflowing
  rows), each under an 8 MiB allocation ceiling measured after a warm-up, and deep nesting (a page
  tree, a `/Dests` tree and an EmbeddedFiles tree 100,000 levels deep, a `/Dests` node that is its
  own kid, arrays nested 100,000 deep, a deep page tree in an object stream). Adapter tests cover
  what the decoy must keep: encrypted PDFs, an incremental update with a new catalog, bytes before
  the header, and seven kinds of damaged cross-reference data.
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
- Memory for one PDF is bounded by twice its size (the copy with the decoy) plus about twice `MaxInputBytes` (structure budget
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
- PdfPig never reads the PDF's page tree, outlines or named destinations, so it cannot report
  them broken; InvoiceLint did not use them. Object numbers 8,388,000 and 8,388,001 belong to the
  decoy; a PDF that uses them, close to the PDF 1.7 limit of 8,388,607, has those objects hidden.
- Deep nesting in a file the invoice needs (its filespec or stream dictionary) stops at PdfPig's
  limit of 256: the PDF is `PDF_UNREADABLE`, or the file is skipped and the PDF has no invoice.
- A PDF with bytes before the `%PDF-` header (allowed within the first 1024 bytes) is treated as
  XML and rejected as not well-formed.
- Encrypted PDFs that need no password to open (owner password only: RC4-128, AES-128, AES-256,
  and an `/Encrypt` dictionary written into the trailer) are read, and a KoSIT invoice in such a
  PDF gets the same result as its XML. One that needs a user password becomes `PDF_UNREADABLE`
  with InvoiceLint's own message (encrypted, what can be read, then PdfPig's detail), for any
  `PdfDocumentEncryptedException` (#17). Both are in the contract tests; the fixtures in
  `tests/InvoiceLint.Pdf.Tests/Fixtures` come from `make_encrypted.py` (pypdf). No password can be
  passed in.
