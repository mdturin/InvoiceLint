using System.Buffers;
using System.IO.Compression;
using System.Runtime.InteropServices;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace InvoiceLint.Pdf.PdfPig;

/// <summary>
/// PdfPig's filters, limited for untrusted PDFs: FlateDecode output counts against a
/// <see cref="DecodeBudget"/> and is measured before anything is kept, so a flate bomb is
/// stopped after the budget, not after it has filled memory. Every other filter is refused:
/// ZUGFeRD files, object streams and xref streams use FlateDecode, and filters such as LZW or
/// RunLength can expand without a cheap way to bound them.
/// </summary>
/// <remarks>
/// It also resolves an indirect /Filter (<see cref="ILookupFilterProvider"/>), as PdfPig's own
/// lookup provider does; that one is internal, so embedded files are decoded through this.
/// </remarks>
internal sealed class BudgetedFilterProvider(DecodeBudget budget) : BaseFilterProvider(Filters(budget)), ILookupFilterProvider
{
    private static readonly NameToken[] RefusedFilters =
    [
        NameToken.Ascii85Decode, NameToken.Ascii85DecodeAbbreviation,
        NameToken.AsciiHexDecode, NameToken.AsciiHexDecodeAbbreviation,
        NameToken.CcittfaxDecode, NameToken.CcittfaxDecodeAbbreviation,
        NameToken.DctDecode, NameToken.DctDecodeAbbreviation,
        NameToken.Jbig2Decode, NameToken.JpxDecode,
        NameToken.RunLengthDecode, NameToken.RunLengthDecodeAbbreviation,
        NameToken.LzwDecode, NameToken.LzwDecodeAbbreviation,
    ];

    private static Dictionary<string, IFilter> Filters(DecodeBudget budget)
    {
        var flate = new BudgetedFlateFilter(budget);
        var filters = RefusedFilters.ToDictionary(n => n.Data, n => (IFilter)new RefusedFilter(budget, n.Data));
        filters[NameToken.FlateDecode.Data] = flate;
        filters[NameToken.FlateDecodeAbbreviation.Data] = flate;
        return filters;
    }

    public IReadOnlyList<IFilter> GetFilters(DictionaryToken dictionary, IPdfTokenScanner scanner)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        if (!dictionary.TryGet(NameToken.Filter, out var token) && !dictionary.TryGet(NameToken.F, out token))
            return [];
        if (DirectObjectFinder.TryGet(token, scanner, out NameToken? name))
            return GetNamedFilters([name]);
        if (DirectObjectFinder.TryGet(token, scanner, out ArrayToken? names))
            return GetNamedFilters([.. names.Data.Select(n => DirectObjectFinder.TryGet(n, scanner, out NameToken? item) ? item : throw new PdfAttachmentReadException("A stream's /Filter array holds something other than a name."))]);
        throw new PdfAttachmentReadException("A stream's /Filter is neither a name nor an array.");
    }

    private sealed class BudgetedFlateFilter(DecodeBudget budget) : IFilter
    {
        private const int BufferSize = 81920;
        private readonly FlateFilter _inner = new();

        public bool IsSupported => true;

        public Memory<byte> Decode(Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex)
        {
            // A predictor makes PdfPig allocate row buffers and pad the last row to /Columns etc.,
            // whatever the data: bound that before PdfPig sees it.
            var rowLength = PredictorRowLength(DecodeParameterResolver.GetFilterParameters(streamDictionary, filterIndex));
            budget.Charge(rowLength);

            // Inflate once into a small buffer, only counting, and stop at the budget. Only a stream
            // known to fit is then decoded by PdfPig (which also applies PNG/TIFF predictors).
            var inflated = InflatedLength(input, budget.Remaining + 1);
            budget.Charge(inflated);
            var output = _inner.Decode(input, streamDictionary, filterProvider, filterIndex);
            // PdfPig returns corrupt data undecoded, which can be longer than what was charged.
            budget.Charge(Math.Max(0, output.Length - inflated - rowLength));
            return output;
        }

        // The bytes in one predictor row, as PdfPig computes them (Colors capped at 32 like PdfPig);
        // 0 without a predictor. Values PdfPig would overflow on, or the PDF spec does not allow, stop.
        private long PredictorRowLength(DictionaryToken parameters)
        {
            if (Parameter(parameters, NameToken.Predictor, 1) <= 1)
                return 0;
            var colors = Math.Min(Parameter(parameters, NameToken.Colors, 1), 32);
            var bitsPerComponent = Parameter(parameters, NameToken.BitsPerComponent, 8);
            var columns = Parameter(parameters, NameToken.Columns, 1);
            var bits = colors * bitsPerComponent * columns;
            if (colors < 1 || columns < 1 || bitsPerComponent is not (1 or 2 or 4 or 8 or 16) || bits > int.MaxValue - 7)
            {
                budget.Stop($"The PDF has invalid predictor parameters (Colors {colors}, BitsPerComponent {bitsPerComponent}, Columns {columns}).");
            }
            return (bits + 7) / 8;
        }

        // Read exactly as PdfPig reads them (NumericToken.Int, which saturates out-of-range values),
        // so the guard and PdfPig never disagree on whether there is a predictor or how big a row is.
        private static long Parameter(DictionaryToken parameters, NameToken name, long fallback) =>
            parameters.TryGet(name, out var token) && token is NumericToken number ? number.Int : fallback;

        // Same framing as PdfPig's FlateFilter: skip the 2-byte zlib header, raw deflate after it.
        private static long InflatedLength(Memory<byte> input, long stopAfter)
        {
            if (input.Length <= 2)
                return 0;
            var compressed = MemoryMarshal.TryGetArray<byte>(input, out var segment)
                ? new MemoryStream(segment.Array!, segment.Offset + 2, segment.Count - 2, writable: false)
                : new MemoryStream(input[2..].ToArray(), writable: false);
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            long total = 0;
            try
            {
                using var deflate = new DeflateStream(compressed, CompressionMode.Decompress);
                int read;
                while (total < stopAfter && (read = deflate.Read(buffer, 0, BufferSize)) > 0)
                    total += read;
            }
            catch (InvalidDataException)
            {
                // Corrupt data: what inflated before the error still counts, so many corrupt
                // streams can't each inflate up to the budget for free. PdfPig decides the output.
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
            return total;
        }
    }

    private sealed class RefusedFilter(DecodeBudget budget, string name) : IFilter
    {
        public bool IsSupported => true;

        public Memory<byte> Decode(Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex)
        {
            budget.Stop($"The PDF uses the {name} filter; InvoiceLint reads only FlateDecode streams from a PDF.");
            return input; // not reached: Stop throws
        }
    }
}
