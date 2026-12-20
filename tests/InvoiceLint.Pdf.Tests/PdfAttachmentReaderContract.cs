using System.Text;

namespace InvoiceLint.Pdf.Tests;

/// <summary>
/// What every <see cref="IPdfAttachmentReader"/> must do. A reader for another PDF library is
/// ready when a subclass of this passes (see docs/adr/0004-pdf-library.md).
/// </summary>
public abstract class PdfAttachmentReaderContract
{
    private const int Limit = 1024 * 1024;
    private const long BombBytes = 256L * 1024 * 1024;
    private const long AllocationCeiling = 8L * 1024 * 1024;

    private static readonly byte[] Xml = Encoding.UTF8.GetBytes("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"/>");

    protected abstract IPdfAttachmentReader CreateReader();

    private IPdfAttachments Open(byte[] pdf, int limit = Limit) => CreateReader().Open(pdf, limit);

    [Fact]
    public void Open_OneFile_ListsItsNameAndReadsItsBytes()
    {
        using var attachments = Open(TestPdf.With(new TestPdf.File("factur-x.xml", Xml)));

        Assert.Equal(["factur-x.xml"], attachments.FileNames);
        Assert.Equal(Xml, attachments.Read(0));
    }

    [Fact]
    public void Read_CompressedFile_ReturnsDecompressedBytes()
    {
        using var attachments = Open(TestPdf.With(new TestPdf.File("factur-x.xml", Xml, Compress: true)));

        Assert.Equal(Xml, attachments.Read(0));
    }

    [Fact]
    public void Open_SeveralFiles_ListsAll()
    {
        using var attachments = Open(TestPdf.With(new TestPdf.File("logo.png", [1, 2, 3]), new TestPdf.File("factur-x.xml", Xml)));

        Assert.Equal(["factur-x.xml", "logo.png"], attachments.FileNames.Order());
    }

    [Fact]
    public void Open_NoFiles_ListsNone()
    {
        using var attachments = Open(TestPdf.With());

        Assert.Empty(attachments.FileNames);
    }

    [Fact]
    public void Open_ObjectAndXrefStreams_ListsAndReadsTheFile()
    {
        using var attachments = Open(TestPdf.WithObjectStream(0, new TestPdf.File("factur-x.xml", Xml, Compress: true)));

        Assert.Equal(["factur-x.xml"], attachments.FileNames);
        Assert.Equal(Xml, attachments.Read(0));
    }

    public static TheoryData<string, byte[]> Unreadable => new()
    {
        { "truncated", Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /Catalog") },
        { "not a pdf", Encoding.ASCII.GetBytes("hello") },
        { "empty", [] },
    };

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void Open_UnreadablePdf_ThrowsPdfAttachmentReadException(string name, byte[] pdf)
    {
        var ex = Record.Exception(() => Open(pdf));

        Assert.IsType<PdfAttachmentReadException>(ex);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message), name);
    }

    [Fact]
    public void Read_FileOverTheLimit_ReturnsNull()
    {
        using var attachments = Open(TestPdf.With(new TestPdf.File("factur-x.xml", new byte[2048])), limit: 1024);

        Assert.Null(attachments.Read(0));
    }

    // Hostile PDFs (#9): a reader may not decompress more than the limit, whatever the PDF claims.

    [Fact]
    public void Read_FlateBomb_ReturnsNullWithoutInflatingIt()
    {
        var pdf = TestPdf.With(new TestPdf.File("factur-x.xml", TestPdf.DeflatedZeros(BombBytes), Deflated: true));

        var allocated = Allocated(() =>
        {
            using var attachments = Open(pdf);
            Assert.Null(attachments.Read(0));
        });

        Assert.InRange(allocated, 0, AllocationCeiling);
    }

    [Fact]
    public void Open_ManyBombAttachments_ListsThemWithoutInflatingAny()
    {
        var bomb = TestPdf.DeflatedZeros(2 * 1024 * 1024);
        var pdf = TestPdf.With([.. Enumerable.Range(1, 500).Select(i => new TestPdf.File($"part{i}.bin", bomb, Deflated: true))]);

        var allocated = Allocated(() =>
        {
            using var attachments = Open(pdf);
            Assert.Equal(500, attachments.FileNames.Count);
        });

        Assert.InRange(allocated, 0, AllocationCeiling);
    }

    [Fact]
    public void Open_FlateBombInTheObjectStream_ThrowsWithoutInflatingIt()
    {
        var pdf = TestPdf.WithObjectStream(BombBytes, new TestPdf.File("factur-x.xml", Xml));
        Exception? ex = null;

        var allocated = Allocated(() => ex = Record.Exception(() => Open(pdf)));

        Assert.IsType<PdfAttachmentReadException>(ex);
        Assert.InRange(allocated, 0, AllocationCeiling);
    }

    // Hostile /DecodeParms: PdfPig sizes its predictor row buffers from these, whatever the data.
    [Theory]
    [InlineData("/Predictor 12 /Columns 8000000 /Colors 32 /BitsPerComponent 8")] // 256 MB rows
    [InlineData("/Predictor 12 /Columns 60000 /Colors 32 /BitsPerComponent 1000")] // invalid, overflows int
    [InlineData("/Predictor 2 /Columns 2147483647 /Colors 4 /BitsPerComponent 16")] // TIFF, overflows int
    [InlineData("/Predictor 10000000000 /Columns 8000000 /Colors 32 /BitsPerComponent 8")] // predictor beyond int
    public void Read_PredictorParametersBeyondTheLimit_NoDataWithoutAllocatingThem(string decodeParms)
    {
        var pdf = TestPdf.With(new TestPdf.File("factur-x.xml", Xml, Compress: true, DecodeParms: decodeParms));
        byte[]? content = null;
        Exception? ex = null;

        var allocated = Allocated(() =>
        {
            using var attachments = Open(pdf);
            ex = Record.Exception(() => content = attachments.Read(0));
        });

        Assert.True(ex is PdfAttachmentReadException || (ex is null && content is null), $"got {ex?.GetType().Name ?? content?.Length + " bytes"}");
        Assert.InRange(allocated, 0, AllocationCeiling);
    }

    // The first PDF a process reads costs megabytes of JIT and static setup: pay that first, so the
    // ceilings measure only the PDF under test, whatever order the tests run in.
    private long Allocated(Action action)
    {
        using (var warm = Open(TestPdf.With(new TestPdf.File("factur-x.xml", Xml, Compress: true))))
            warm.Read(0);
        using (var warm = Open(TestPdf.WithObjectStream(0, new TestPdf.File("factur-x.xml", Xml, Compress: true))))
            warm.Read(0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
