namespace InvoiceLint.Pdf;

/// <summary>
/// Thrown by an <see cref="IPdfAttachmentReader"/> when a PDF cannot be read. Implementations wrap
/// their library's own exceptions in this one, so no PDF library type reaches the validator.
/// </summary>
public sealed class PdfAttachmentReadException : Exception
{
    public PdfAttachmentReadException(string message)
        : base(message)
    {
    }

    public PdfAttachmentReadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
