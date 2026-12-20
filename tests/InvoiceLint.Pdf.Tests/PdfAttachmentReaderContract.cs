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
    private static readonly TestPdf.File Invoice = new("factur-x.xml", Xml);

    // Deeper than any thread's stack if a reader recurses once per level (#16).
    private const int FarTooDeep = 100_000;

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
        { "arrays nested far beyond any limit", TestPdf.WithStructure(new(Catalog: "/Deep " + new string('[', FarTooDeep) + new string(']', FarTooDeep)), Invoice) },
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

    // Encrypted PDFs (#17). The fixtures come from Fixtures/make_encrypted.py (pypdf).

    [Theory]
    [InlineData("encrypted-rc4-128.pdf")]
    [InlineData("encrypted-aes-128.pdf")]
    [InlineData("encrypted-aes-256.pdf")]
    [InlineData("encrypted-direct-dictionary.pdf")]
    public void Open_EncryptedWithAnOwnerPasswordOnly_ReadsTheFile(string fixture)
    {
        using var attachments = Open(TestPdf.Fixture(fixture));

        Assert.Equal(["factur-x.xml"], attachments.FileNames);
        Assert.Equal("<invoice/>"u8.ToArray(), attachments.Read(0));
    }

    [Fact]
    public void Open_NeedsAUserPassword_ThrowsSayingItIsEncrypted()
    {
        var ex = Assert.Throws<PdfAttachmentReadException>(() => Open(TestPdf.Fixture("encrypted-user-password.pdf")));

        Assert.Contains("encrypted", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("password", ex.Message, StringComparison.OrdinalIgnoreCase);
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

    // Deep nesting (#16): .NET cannot catch a stack overflow, it ends the process. None of these trees
    // leads to the embedded files except the last, so a reader has no reason to fail on them.

    [Fact]
    public void Open_PageTreeFarDeeperThanAnyStack_ReadsTheFile()
    {
        var first = TestPdf.FirstFreeObject(Invoice);

        AssertReadsTheInvoice(new(PageKids: $"{first} 0 R", Objects: n => TestPdf.Chain(n, FarTooDeep, "3 0 R", "/Type /Pages /Count 1")));
    }

    [Fact]
    public void Open_PageTreeFarDeeperThanAnyStackInAnObjectStream_ReadsTheFile()
    {
        var invoice = Invoice with { Compress = true };
        var first = TestPdf.FirstFreeObject(invoice);
        var pdf = TestPdf.WithObjectStream(0, new TestPdf.Structure(PageKids: $"{first} 0 R", Objects: n => TestPdf.Chain(n, FarTooDeep, "3 0 R", "/Type /Pages /Count 1")), invoice);

        // The object stream holds about 6 MB of page tree nodes, which counts against the limit.
        using var attachments = Open(pdf, limit: 16 * 1024 * 1024);

        Assert.Equal(["factur-x.xml"], attachments.FileNames);
        Assert.Equal(Xml, attachments.Read(0));
    }

    [Fact]
    public void Open_DestinationNameTreeFarDeeperThanAnyStack_ReadsTheFile()
    {
        var first = TestPdf.FirstFreeObject(Invoice);

        AssertReadsTheInvoice(new(Names: $"/Dests {first} 0 R", Objects: n => TestPdf.Chain(n, FarTooDeep, "")));
    }

    [Fact]
    public void Open_DestinationNameTreeThatIsItsOwnKid_ReadsTheFile()
    {
        var first = TestPdf.FirstFreeObject(Invoice);

        AssertReadsTheInvoice(new(Names: $"/Dests {first} 0 R", Objects: n => [$"<< /Kids [{n} 0 R] >>"]));
    }

    [Fact]
    public void Open_EmbeddedFilesNameTreeFarDeeperThanAnyStack_ReadsTheFile()
    {
        var first = TestPdf.FirstFreeObject(Invoice);

        AssertReadsTheInvoice(new(EmbeddedFiles: $"{first} 0 R", Objects: n => TestPdf.Chain(n, FarTooDeep, "4 0 R")));
    }

    private void AssertReadsTheInvoice(TestPdf.Structure structure)
    {
        using var attachments = Open(TestPdf.WithStructure(structure, Invoice));

        Assert.Equal(["factur-x.xml"], attachments.FileNames);
        Assert.Equal(Xml, attachments.Read(0));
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
