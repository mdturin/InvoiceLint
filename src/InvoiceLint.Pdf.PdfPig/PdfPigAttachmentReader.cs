using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace InvoiceLint.Pdf.PdfPig;

/// <summary>
/// Reads a PDF's embedded files with PdfPig. Plug it in with
/// <c>new InvoiceValidatorOptions { PdfAttachmentReader = new PdfPigAttachmentReader() }</c>.
/// </summary>
public sealed class PdfPigAttachmentReader : IPdfAttachmentReader
{
    public IReadOnlyList<PdfAttachment> ReadAttachments(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        try
        {
            using var document = PdfDocument.Open(pdf);
            return document.Advanced.TryGetEmbeddedFiles(out var files) && files is not null
                ? [.. files.Select(ToAttachment)]
                : [];
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            // PdfPig throws several exception types for malformed or encrypted files; none of them
            // may reach the validator, which only knows PdfAttachmentReadException.
            throw new PdfAttachmentReadException(ex.Message, ex);
        }
    }

    // The file specification (/UF or /F) is the real file name; the name-tree key is usually the same.
    private static PdfAttachment ToAttachment(EmbeddedFile file) => new(
        string.IsNullOrEmpty(file.FileSpecification) ? file.Name : file.FileSpecification,
        file.Memory.ToArray());
}
