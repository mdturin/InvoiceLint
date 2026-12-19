using System.Text;

namespace InvoiceLint.Pdf;

/// <summary>
/// Library-neutral rules for PDF input: how a PDF is recognised and which attachment is the invoice.
/// They live here, not in an <see cref="IPdfAttachmentReader"/>, so every reader behaves the same.
/// </summary>
internal static class PdfInput
{
    /// <summary>File names the ZUGFeRD 1/2, Factur-X and XRechnung specifications give the embedded XML, in order of preference.</summary>
    internal static readonly IReadOnlyList<string> InvoiceFileNames = ["factur-x.xml", "zugferd-invoice.xml", "xrechnung.xml"];

    private const int MaxNamesListed = 10;
    private const int MaxNameLength = 80;

    private static ReadOnlySpan<byte> Magic => "%PDF-"u8;

    /// <summary>True when the input starts with <c>%PDF-</c>. PDFs with bytes before the header are not recognised.</summary>
    public static bool IsPdf(byte[] input) => input.AsSpan().StartsWith(Magic);

    /// <summary>
    /// The attachment with a known invoice file name (case-insensitive, any folder part ignored);
    /// otherwise the only <c>.xml</c> attachment; otherwise null.
    /// </summary>
    public static PdfAttachment? SelectInvoice(IReadOnlyList<PdfAttachment> attachments)
    {
        var known = InvoiceFileNames
            .Select(name => attachments.FirstOrDefault(a => string.Equals(BaseName(a.FileName), name, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(a => a is not null);
        if (known is not null)
            return known;

        var xml = attachments.Where(a => BaseName(a.FileName).EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return xml.Count == 1 ? xml[0] : null;
    }

    public static string NoInvoiceMessage(IReadOnlyList<PdfAttachment> attachments) =>
        "No embedded invoice XML found. Expected one of " + string.Join(", ", InvoiceFileNames)
        + ", or exactly one .xml attachment. " + DescribeAttachments(attachments);

    private static string DescribeAttachments(IReadOnlyList<PdfAttachment> attachments)
    {
        if (attachments.Count == 0)
            return "The PDF has no embedded files.";
        var listed = string.Join(", ", attachments.Take(MaxNamesListed).Select(a => Printable(a.FileName)));
        var more = attachments.Count > MaxNamesListed ? $" and {attachments.Count - MaxNamesListed} more" : "";
        return $"Embedded files: {listed}{more}.";
    }

    private static string BaseName(string fileName) => fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..];

    // Attachment names come from the PDF, so they can hold control characters (terminal escapes) or be huge.
    private static string Printable(string name)
    {
        var clean = new StringBuilder(Math.Min(name.Length, MaxNameLength));
        foreach (var c in name.Take(MaxNameLength))
            clean.Append(char.IsControl(c) ? '?' : c);
        return name.Length > MaxNameLength ? clean + "…" : clean.ToString();
    }
}
