using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.Tokens;

namespace InvoiceLint.Pdf.PdfPig;

/// <summary>
/// Reads a PDF's embedded files with PdfPig. Plug it in with
/// <c>new InvoiceValidatorOptions { PdfAttachmentReader = new PdfPigAttachmentReader() }</c>.
/// </summary>
/// <remarks>
/// Hostile PDFs are bounded: everything PdfPig decompresses for the PDF's structure counts against
/// <c>maxDecodedBytes</c>, each file read gets the same budget again, and only FlateDecode streams
/// are read. PdfPig never sees the PDF's page tree or other catalog entries, which can nest deeply
/// enough to overflow the stack (<see cref="CatalogDecoy"/>). See <c>docs/adr/0004-pdf-library.md</c>.
/// </remarks>
public sealed class PdfPigAttachmentReader : IPdfAttachmentReader
{
    /// <summary>A PDF with more embedded files than this is unreadable: no invoice needs them, and each costs memory.</summary>
    public const int MaxEmbeddedFiles = 1000;

    // How deeply arrays, dictionaries and references may nest. PdfPig's default, set here so a
    // change of that default cannot loosen it.
    internal const int MaxNestingDepth = 256;

    public IPdfAttachments Open(byte[] pdf, int maxDecodedBytes)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDecodedBytes);

        return OpenBehindDecoy(pdf, encrypted: null, maxDecodedBytes, out var trailer)
            // Encrypted: the decoy's trailer has to carry the encryption, so open it once more.
            ?? OpenBehindDecoy(pdf, trailer, maxDecodedBytes, out _)
            ?? throw new PdfAttachmentReadException("The PDF's encryption could not be read.");
    }

    // Null when the original trailer has /Encrypt and `encrypted` (that trailer) was not given.
    private static PdfPigAttachments? OpenBehindDecoy(byte[] pdf, DictionaryToken? encrypted, int maxDecodedBytes, out DictionaryToken trailer)
    {
        var structure = new DecodeBudget(maxDecodedBytes);
        PdfDocument? document = null;
        trailer = null!;
        try
        {
            var (copy, decoyXrefOffset) = CatalogDecoy.Append(pdf, encrypted);
            document = PdfDocument.Open(copy, new ParsingOptions
            {
                FilterProvider = new BudgetedFilterProvider(structure),
                MaxStackDepth = MaxNestingDepth,
            });
            trailer = CatalogDecoy.OriginalTrailer(document, decoyXrefOffset, pdf);
            if (encrypted is null && trailer.ContainsKey(NameToken.Encrypt) && structure.Problem is null)
            {
                document.Dispose();
                return null;
            }

            var scanner = document.Structure.TokenScanner;
            var catalog = DirectObjectFinder.Get<DictionaryToken>(trailer.Data[NameToken.Root], scanner)
                ?? throw new PdfAttachmentReadException("The PDF's catalog is missing.");
            var files = EmbeddedFileTree.Find(catalog, scanner);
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
            throw new PdfAttachmentReadException(structure.Problem ?? Describe(ex), ex);
        }
    }

    // PdfPig's own message, except for encryption, where the reader is told what can be read (#17).
    internal static string Describe(Exception ex) => ex is PdfDocumentEncryptedException
        ? "The PDF is encrypted and could not be decrypted without a password. InvoiceLint reads an encrypted PDF only "
            + $"if it can open without a password, as with an owner password alone. Detail: {ex.Message}"
        : ex.Message;
}
