namespace InvoiceLint.Pdf;

/// <summary>
/// Reads the files embedded in a PDF. This is the only thing InvoiceLint needs from a PDF
/// library, so the library can be swapped by writing another implementation
/// (see <c>docs/adr/0004-pdf-library.md</c>). <c>Mdturin.InvoiceLint.Pdf.PdfPig</c> provides one.
/// </summary>
/// <remarks>
/// One <see cref="InvoiceValidator"/> is shared across threads, so implementations must be
/// thread-safe. The PDF is already in memory, so the method is synchronous.
/// </remarks>
public interface IPdfAttachmentReader
{
    /// <summary>Returns every embedded file; an empty list when there are none.</summary>
    /// <exception cref="PdfAttachmentReadException">The PDF cannot be read.</exception>
    IReadOnlyList<PdfAttachment> ReadAttachments(byte[] pdf);
}
