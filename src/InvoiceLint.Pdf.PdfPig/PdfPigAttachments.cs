using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace InvoiceLint.Pdf.PdfPig;

/// <summary>The embedded files of one PDF opened with PdfPig; each is decompressed only when read.</summary>
internal sealed class PdfPigAttachments(PdfDocument document, List<(string Name, StreamToken Stream)> files, int maxDecodedBytes)
    : IPdfAttachments
{
    private bool _disposed;

    public IReadOnlyList<string> FileNames { get; } = [.. files.Select(f => f.Name)];

    public byte[]? Read(int index)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var stream = files[index].Stream;
        var budget = new DecodeBudget(maxDecodedBytes);
        try
        {
            var content = stream.Decode(new BudgetedFilterProvider(budget), document.Structure.TokenScanner);
            return content.Length > maxDecodedBytes ? null : content.ToArray();
        }
        catch (DecodeStoppedException ex) when (ex.Budget == budget && budget.IsExceeded)
        {
            return null; // larger than the limit: the caller reports it as too large
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            throw new PdfAttachmentReadException(PdfPigAttachmentReader.Describe(ex), ex);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        document.Dispose();
    }
}
