using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace InvoiceLint.Pdf.PdfPig;

/// <summary>
/// Keeps PdfPig away from the parts of a PDF that can overflow the stack (#16).
/// </summary>
/// <remarks>
/// <para>
/// <c>PdfDocument.Open</c> walks the whole page tree and the <c>/Names /Dests</c> name tree before
/// any caller code runs. Both walks recurse without a depth limit, and the name tree walk does not
/// notice cycles, so a PDF with a page tree some thousands of levels deep, or a <c>/Dests</c> node
/// that lists itself as its own kid, overflows the stack. .NET cannot catch a stack overflow: the
/// process dies.
/// </para>
/// <para>
/// InvoiceLint needs neither tree. It appends an incremental update to a copy of the PDF: an empty
/// catalog with an empty page tree, and a trailer whose <c>/Root</c> points there and whose
/// <c>/Prev</c> points to the original cross-reference data. PdfPig gives the newest trailer
/// precedence, so it opens the empty catalog; the original catalog is then found in the original
/// trailer and only its EmbeddedFiles name tree is walked, by <see cref="EmbeddedFileTree"/>.
/// </para>
/// </remarks>
internal static class CatalogDecoy
{
    // Far above the object numbers real files use (the PDF 1.7 implementation limit is 8,388,607).
    private const int CatalogNumber = 8_388_000;

    // A /Prev beyond the end of any input. PdfPig gives up on reading the cross-reference chain at
    // once (no nearby offset is tried) and searches the whole file instead, as it would have for
    // the original PDF.
    private const long NoSuchOffset = 999_999_999_999;

    // How many "trailer" keywords, from the end, are tried when no cross-reference section names
    // the catalog. Each try parses a dictionary; a hostile file could hold millions of them.
    private const int TrailerKeywordsTried = 8;

    /// <summary>
    /// A copy of <paramref name="pdf"/> with the decoy appended, and the offset of the decoy's
    /// cross-reference table. <paramref name="original"/> is the original trailer, read from an
    /// earlier copy; its <c>/Encrypt</c> and <c>/ID</c> are carried over, so PdfPig still decrypts
    /// the original objects.
    /// </summary>
    public static (byte[] Pdf, long XrefOffset) Append(byte[] pdf, DictionaryToken? original = null)
    {
        var update = new StringBuilder("\n");
        long Offset() => pdf.Length + update.Length; // the update is ASCII: one byte per char

        var catalogOffset = Offset();
        update.Append(CultureInfo.InvariantCulture, $"{CatalogNumber} 0 obj\n<< /Type /Catalog /Pages {CatalogNumber + 1} 0 R >>\nendobj\n");
        var pagesOffset = Offset();
        update.Append(CultureInfo.InvariantCulture, $"{CatalogNumber + 1} 0 obj\n<< /Type /Pages /Kids [] /Count 0 >>\nendobj\n");

        var xrefOffset = Offset();
        update.Append(CultureInfo.InvariantCulture, $"xref\n{CatalogNumber} 2\n{catalogOffset:D10} 00000 n \n{pagesOffset:D10} 00000 n \n");
        update.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {CatalogNumber + 2} /Root {CatalogNumber} 0 R /Prev {FindStartXref(pdf) ?? NoSuchOffset}");
        if (original is not null)
            AppendEncryption(update, original);
        update.Append(CultureInfo.InvariantCulture, $" >>\nstartxref\n{xrefOffset}\n%%EOF\n");

        var copy = new byte[pdf.Length + update.Length];
        pdf.CopyTo(copy, 0);
        Encoding.ASCII.GetBytes(update.ToString(), copy.AsSpan(pdf.Length));
        return (copy, xrefOffset);
    }

    /// <summary>
    /// The trailer PdfPig would have used without the decoy, by PdfPig's own rules: of the other
    /// cross-reference sections, the last one in the file that names a catalog; failing that, the
    /// last "trailer" dictionary in <paramref name="original"/>, which PdfPig's brute-force search
    /// keeps for a file whose cross-reference data it cannot read.
    /// </summary>
    public static DictionaryToken OriginalTrailer(PdfDocument document, long decoyXrefOffset, byte[] original)
    {
        DictionaryToken? trailer = null;
        foreach (var part in document.Structure.CrossReferenceTable.Parts
            .Where(p => p.Offset != decoyXrefOffset && p.Dictionary is not null)
            .OrderBy(p => p.Offset))
        {
            if (part.Dictionary.ContainsKey(NameToken.Root) || trailer is null || !trailer.ContainsKey(NameToken.Root))
                trailer = part.Dictionary;
        }
        if (trailer is not null && trailer.ContainsKey(NameToken.Root))
            return trailer;
        return LastTrailerKeywordDictionary(original)
            ?? throw new PdfAttachmentReadException("The PDF has no trailer that names its catalog.");
    }

    private static DictionaryToken? LastTrailerKeywordDictionary(byte[] pdf)
    {
        var scanner = new CoreTokenScanner(new MemoryInputBytes(pdf), true, new StackDepthGuard(PdfPigAttachmentReader.MaxNestingDepth));
        var end = pdf.Length;
        for (var tries = 0; tries < TrailerKeywordsTried; tries++)
        {
            var at = pdf.AsSpan(0, end).LastIndexOf("trailer"u8);
            if (at < 0)
                return null;
            end = at;
            scanner.Seek(at + "trailer".Length);
            try
            {
                if (scanner.TryReadToken(out DictionaryToken? dictionary) && dictionary is not null
                    && dictionary.TryGet(NameToken.Root, out var root) && root is IndirectReferenceToken)
                {
                    return dictionary;
                }
            }
            catch (Exception ex) when (ex is PdfDocumentFormatException or PdfDocumentStackDepthException)
            {
                // not a dictionary after all, or nested too deeply: try the one before
            }
        }
        return null;
    }

    // The offset after the last "startxref" (or its known misspelling "startref"), where PdfPig
    // starts reading too; null if there is none or no number follows.
    private static long? FindStartXref(byte[] pdf)
    {
        var startxref = pdf.AsSpan().LastIndexOf("startxref"u8);
        var startref = pdf.AsSpan().LastIndexOf("startref"u8);
        var (at, length) = startref > startxref ? (startref, "startref".Length) : (startxref, "startxref".Length);
        if (at < 0)
            return null;
        var rest = pdf.AsSpan(at + length);
        var start = 0;
        while (start < rest.Length && IsWhiteSpace(rest[start]))
            start++;
        var end = start;
        while (end < rest.Length && end - start < 19 && rest[end] is >= (byte)'0' and <= (byte)'9')
            end++;
        return long.TryParse(rest[start..end], NumberStyles.None, CultureInfo.InvariantCulture, out var offset) ? offset : null;
    }

    private static bool IsWhiteSpace(byte b) => b is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t' or (byte)'\f' or 0;

    // /Encrypt must stay an indirect reference or a dictionary; /ID is written in hex, byte for byte.
    private static void AppendEncryption(StringBuilder trailer, DictionaryToken original)
    {
        if (!original.TryGet(NameToken.Encrypt, out var encrypt))
            return;
        trailer.Append(" /Encrypt ");
        switch (encrypt)
        {
            case IndirectReferenceToken reference:
                trailer.Append(CultureInfo.InvariantCulture, $"{reference.Data.ObjectNumber} {reference.Data.Generation} R");
                break;
            case DictionaryToken dictionary:
                WriteDirect(trailer, dictionary);
                break;
            default:
                throw new PdfAttachmentReadException("The PDF's /Encrypt entry is neither a dictionary nor a reference to one.");
        }

        if (original.TryGet(NameToken.Id, out var idToken) && idToken is ArrayToken id)
        {
            trailer.Append(" /ID [");
            foreach (var token in id.Data)
            {
                if (token is HexToken or StringToken)
                    trailer.Append(' ').Append(Hex(token));
            }
            trailer.Append(" ]");
        }
    }

    // Writes a direct object back as PDF syntax. Its depth is bounded by PdfPig's nesting limit.
    private static void WriteDirect(StringBuilder output, IToken token)
    {
        switch (token)
        {
            case NameToken name:
                output.Append('/');
                foreach (var b in Encoding.UTF8.GetBytes(name.Data))
                    output.Append(b is > 0x20 and < 0x7F and not ((byte)'#' or (byte)'/' or (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'%')
                        ? ((char)b).ToString()
                        : $"#{b:X2}");
                break;
            case NumericToken number:
                output.Append(number.Data.ToString(CultureInfo.InvariantCulture));
                break;
            case BooleanToken boolean:
                output.Append(boolean.Data ? "true" : "false");
                break;
            case HexToken or StringToken:
                output.Append(Hex(token));
                break;
            case IndirectReferenceToken reference:
                output.Append(CultureInfo.InvariantCulture, $"{reference.Data.ObjectNumber} {reference.Data.Generation} R");
                break;
            case ArrayToken array:
                output.Append('[');
                foreach (var item in array.Data)
                {
                    output.Append(' ');
                    WriteDirect(output, item);
                }
                output.Append(" ]");
                break;
            case DictionaryToken dictionary:
                output.Append("<<");
                foreach (var (key, value) in dictionary.Data)
                {
                    output.Append(' ');
                    WriteDirect(output, NameToken.Create(key));
                    output.Append(' ');
                    WriteDirect(output, value);
                }
                output.Append(" >>");
                break;
            default:
                output.Append("null");
                break;
        }
    }

    // The bytes PdfPig's decryption reads from a string, as a hex string.
    private static string Hex(IToken token) => "<" + Convert.ToHexString(token switch
    {
        HexToken hex => hex.Bytes.ToArray(),
        StringToken text => text.GetBytes(),
        _ => [],
    }) + ">";

}
