using InvoiceLint.Pdf.PdfPig;

namespace InvoiceLint.Pdf.Tests;

public class PdfPigAttachmentReaderTests : PdfAttachmentReaderContract
{
    protected override IPdfAttachmentReader CreateReader() => new PdfPigAttachmentReader();

    [Theory]
    [InlineData("LZWDecode")]
    [InlineData("RunLengthDecode")]
    [InlineData("ASCIIHexDecode")]
    public void Read_FilterOtherThanFlate_ThrowsAndNamesTheFilter(string filter)
    {
        using var attachments = CreateReader().Open(TestPdf.With(new TestPdf.File("factur-x.xml", [0x80], Filter: filter)), 1024);

        var ex = Assert.Throws<PdfAttachmentReadException>(() => attachments.Read(0));

        Assert.Contains(filter, ex.Message);
    }

    [Fact]
    public void Read_IndirectFilter_IsResolved()
    {
        var xml = "<a/>"u8.ToArray();
        using var attachments = CreateReader().Open(TestPdf.With(new TestPdf.File("factur-x.xml", xml, Compress: true, IndirectFilter: true)), 1024);

        Assert.Equal(xml, attachments.Read(0));
    }

    [Fact]
    public void Open_MoreThanMaxFiles_Throws()
    {
        var pdf = TestPdf.With([.. Enumerable.Range(0, PdfPigAttachmentReader.MaxEmbeddedFiles + 1).Select(i => new TestPdf.File($"f{i}.bin", [1]))]);

        var ex = Assert.Throws<PdfAttachmentReadException>(() => CreateReader().Open(pdf, 1024));

        Assert.Contains(PdfPigAttachmentReader.MaxEmbeddedFiles.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message);
    }

    [Fact]
    public void Read_AfterDispose_Throws()
    {
        var attachments = CreateReader().Open(TestPdf.With(new TestPdf.File("factur-x.xml", [1])), 1024);
        attachments.Dispose();

        Assert.Throws<ObjectDisposedException>(() => attachments.Read(0));
    }
}
