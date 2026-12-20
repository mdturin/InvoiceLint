namespace InvoiceLint.Pdf;

/// <summary>The files embedded in one opened PDF. Dispose it when done.</summary>
public interface IPdfAttachments : IDisposable
{
    /// <summary>The file names as stored in the PDF, e.g. <c>factur-x.xml</c>; empty when there are none.</summary>
    IReadOnlyList<string> FileNames { get; }

    /// <summary>
    /// Decompresses one file. Returns null as soon as it would exceed the <c>maxDecodedBytes</c>
    /// given to <see cref="IPdfAttachmentReader.Open"/>, without decompressing the rest.
    /// </summary>
    /// <param name="index">An index into <see cref="FileNames"/>.</param>
    /// <exception cref="PdfAttachmentReadException">The file cannot be read.</exception>
    byte[]? Read(int index);
}
