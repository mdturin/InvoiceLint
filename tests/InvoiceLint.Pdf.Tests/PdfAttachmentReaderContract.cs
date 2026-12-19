using System.Text;

namespace InvoiceLint.Pdf.Tests;

/// <summary>
/// What every <see cref="IPdfAttachmentReader"/> must do. A reader for another PDF library is
/// ready when a subclass of this passes (see docs/adr/0004-pdf-library.md).
/// </summary>
public abstract class PdfAttachmentReaderContract
{
    private static readonly byte[] Xml = Encoding.UTF8.GetBytes("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"/>");

    protected abstract IPdfAttachmentReader CreateReader();

    [Fact]
    public void ReadAttachments_OneFile_ReturnsItsNameAndBytes()
    {
        var attachments = CreateReader().ReadAttachments(TestPdf.With(new TestPdf.File("factur-x.xml", Xml)));

        var attachment = Assert.Single(attachments);
        Assert.Equal("factur-x.xml", attachment.FileName);
        Assert.Equal(Xml, attachment.Content);
    }

    [Fact]
    public void ReadAttachments_CompressedFile_ReturnsDecompressedBytes()
    {
        var attachments = CreateReader().ReadAttachments(TestPdf.With(new TestPdf.File("factur-x.xml", Xml, Compress: true)));

        Assert.Equal(Xml, Assert.Single(attachments).Content);
    }

    [Fact]
    public void ReadAttachments_SeveralFiles_ReturnsAll()
    {
        var pdf = TestPdf.With(new TestPdf.File("logo.png", [1, 2, 3]), new TestPdf.File("factur-x.xml", Xml));

        var attachments = CreateReader().ReadAttachments(pdf);

        Assert.Equal(["factur-x.xml", "logo.png"], attachments.Select(a => a.FileName).Order());
    }

    [Fact]
    public void ReadAttachments_NoFiles_ReturnsEmpty()
    {
        Assert.Empty(CreateReader().ReadAttachments(TestPdf.With()));
    }

    public static TheoryData<string, byte[]> Unreadable => new()
    {
        { "truncated", Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /Catalog") },
        { "not a pdf", Encoding.ASCII.GetBytes("hello") },
        { "empty", [] },
    };

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void ReadAttachments_UnreadablePdf_ThrowsPdfAttachmentReadException(string name, byte[] pdf)
    {
        var ex = Record.Exception(() => CreateReader().ReadAttachments(pdf));

        Assert.IsType<PdfAttachmentReadException>(ex);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message), name);
    }
}
