using UglyToad.PdfPig;

namespace InvoiceLint.Pdf.PdfPig;

/// <summary>
/// Reads a PDF's embedded files with PdfPig. Plug it in with
/// <c>new InvoiceValidatorOptions { PdfAttachmentReader = new PdfPigAttachmentReader() }</c>.
/// </summary>
/// <remarks>
/// Hostile PDFs are bounded: everything PdfPig decompresses for the PDF's structure counts against
/// <c>maxDecodedBytes</c>, each file read gets the same budget again, and only FlateDecode streams
/// are read. See <c>docs/adr/0004-pdf-library.md</c>.
/// </remarks>
public sealed class PdfPigAttachmentReader : IPdfAttachmentReader
{
    /// <summary>A PDF with more embedded files than this is unreadable: no invoice needs them, and each costs memory.</summary>
    public const int MaxEmbeddedFiles = 1000;

    public IPdfAttachments Open(byte[] pdf, int maxDecodedBytes)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDecodedBytes);

        var structure = new DecodeBudget(maxDecodedBytes);
        PdfDocument? document = null;
        try
        {
            document = PdfDocument.Open(pdf, new ParsingOptions { FilterProvider = new BudgetedFilterProvider(structure) });
            var files = EmbeddedFileTree.Find(document);
            if (structure.Problem is { } problem)
                throw new PdfAttachmentReadException(problem);
            return new PdfPigAttachments(document, files, maxDecodedBytes);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            document?.Dispose();
            // PdfPig throws several exception types for malformed or encrypted files; none of them
            // may reach the validator, which only knows PdfAttachmentReadException. A stopped
            // decode is the real cause even when PdfPig reports something else after catching it.
            if (ex is PdfAttachmentReadException)
                throw;
            throw new PdfAttachmentReadException(structure.Problem ?? ex.Message, ex);
        }
    }
}
