namespace InvoiceLint.Pdf;

/// <summary>
/// Reads the files embedded in a PDF. This is the only thing InvoiceLint needs from a PDF
/// library, so the library can be swapped by writing another implementation
/// (see <c>docs/adr/0004-pdf-library.md</c>). <c>Mdturin.InvoiceLint.Pdf.PdfPig</c> provides one.
/// </summary>
/// <remarks>
/// <para>
/// The PDF is untrusted input. A few kilobytes of compressed data can inflate to gigabytes, so a
/// reader must never decompress more than <c>maxDecodedBytes</c> for one call: neither for the
/// PDF's own structure (object and xref streams) nor for one embedded file. Opening only lists the
/// files; the validator then picks the invoice and reads just that one.
/// </para>
/// <para>
/// One <see cref="InvoiceValidator"/> is shared across threads, so implementations must be
/// thread-safe. The PDF is already in memory, so the methods are synchronous.
/// </para>
/// </remarks>
public interface IPdfAttachmentReader
{
    /// <summary>Opens the PDF and lists its embedded files without decompressing them.</summary>
    /// <param name="pdf">The whole PDF.</param>
    /// <param name="maxDecodedBytes">
    /// The most the reader may decompress for the PDF's structure, and again for each file read.
    /// </param>
    /// <exception cref="PdfAttachmentReadException">
    /// The PDF cannot be read, or its structure decompresses to more than <paramref name="maxDecodedBytes"/>.
    /// </exception>
    IPdfAttachments Open(byte[] pdf, int maxDecodedBytes);
}
