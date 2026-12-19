namespace InvoiceLint.Pdf;

/// <summary>One file embedded in a PDF.</summary>
public sealed class PdfAttachment
{
    public PdfAttachment(string fileName, byte[] content)
    {
        FileName = fileName ?? throw new ArgumentNullException(nameof(fileName));
        Content = content ?? throw new ArgumentNullException(nameof(content));
    }

    /// <summary>The attachment's file name as stored in the PDF, e.g. <c>factur-x.xml</c>.</summary>
    public string FileName { get; }

    /// <summary>The attachment's bytes, already decompressed.</summary>
    public byte[] Content { get; }
}
