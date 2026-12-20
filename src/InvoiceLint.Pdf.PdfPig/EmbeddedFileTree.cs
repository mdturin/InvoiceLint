using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace InvoiceLint.Pdf.PdfPig;

/// <summary>
/// Finds the embedded files in the catalog's EmbeddedFiles name tree without decompressing them.
/// PdfPig's own <c>TryGetEmbeddedFiles</c> decompresses every file at once, which a hostile PDF
/// turns into a memory bomb (#9). The tree is walked with a stack, not recursion, and each node
/// is visited once, so a cyclic tree ends.
/// </summary>
internal static class EmbeddedFileTree
{
    public static List<(string Name, StreamToken Stream)> Find(PdfDocument document)
    {
        var scanner = document.Structure.TokenScanner;
        var files = new List<(string, StreamToken)>();
        if (!document.Structure.Catalog.CatalogDictionary.TryGet(NameToken.Names, scanner, out DictionaryToken? names)
            || !names.TryGet(NameToken.EmbeddedFiles, scanner, out DictionaryToken? root))
        {
            return files;
        }

        var seen = new HashSet<IndirectReference>();
        var pending = new Stack<DictionaryToken>([root]);
        while (pending.TryPop(out var node))
        {
            if (node.TryGet(NameToken.Names, scanner, out ArrayToken? pairs))
            {
                for (var i = 0; i + 1 < pairs.Data.Count; i += 2)
                {
                    if (pairs.Data[i] is not IDataToken<string> key || !TryGetFile(pairs.Data[i + 1], scanner, out var name, out var stream))
                        continue;
                    if (files.Count == PdfPigAttachmentReader.MaxEmbeddedFiles)
                        throw new PdfAttachmentReadException($"The PDF has more than {PdfPigAttachmentReader.MaxEmbeddedFiles} embedded files.");
                    files.Add((string.IsNullOrEmpty(name) ? key.Data : name, stream));
                }
            }

            if (node.TryGet(NameToken.Kids, scanner, out ArrayToken? kids))
            {
                // Pushed in reverse, so the files come out in the tree's order.
                foreach (var kid in kids.Data.Reverse())
                {
                    if (kid is IndirectReferenceToken reference && !seen.Add(reference.Data))
                        continue;
                    if (DirectObjectFinder.TryGet(kid, scanner, out DictionaryToken? child))
                        pending.Push(child);
                }
            }
        }
        return files;
    }

    // A file specification: /F is the file name, /EF /F the embedded file stream.
    private static bool TryGetFile(IToken value, IPdfTokenScanner scanner, out string name, out StreamToken stream)
    {
        name = "";
        stream = null!;
        if (!DirectObjectFinder.TryGet(value, scanner, out DictionaryToken? specification)
            || !specification.TryGet(NameToken.Ef, scanner, out DictionaryToken? embedded)
            || !embedded.TryGet(NameToken.F, scanner, out StreamToken? file))
        {
            return false;
        }

        if (specification.TryGet(NameToken.F, scanner, out IDataToken<string>? fileName))
            name = fileName.Data;
        stream = file;
        return true;
    }
}
