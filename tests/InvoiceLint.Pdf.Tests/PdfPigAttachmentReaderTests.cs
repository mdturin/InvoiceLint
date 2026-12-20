using System.Text;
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

    // PdfPig opens a copy of the PDF with an empty catalog appended (#16). These check that the
    // copy still gives what the original holds.

    [Theory]
    [InlineData("encrypted-rc4-128.pdf")]
    [InlineData("encrypted-aes-128.pdf")]
    [InlineData("encrypted-aes-256.pdf")]
    [InlineData("encrypted-direct-dictionary.pdf")]
    public void Open_EncryptedWithAnOwnerPasswordOnly_ReadsTheFile(string fixture)
    {
        var pdf = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));

        using var attachments = CreateReader().Open(pdf, 1024);

        Assert.Equal(["factur-x.xml"], attachments.FileNames);
        Assert.Equal("<invoice/>"u8.ToArray(), attachments.Read(0));
    }

    [Fact]
    public void Open_IncrementalUpdateWithANewCatalog_ReadsTheNewCatalog()
    {
        var original = TestPdf.With(new TestPdf.File("first.xml", "<a/>"u8.ToArray()));
        var pdf = AppendUpdate(original,
            "<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles 8 0 R >> >>",
            "<< /Names [(second.xml) 9 0 R] >>",
            "<< /Type /Filespec /F (second.xml) /EF << /F 6 0 R >> >>");

        using var attachments = CreateReader().Open(pdf, 1024);

        Assert.Equal(["second.xml"], attachments.FileNames);
    }

    [Fact]
    public void Open_BytesBeforeTheHeader_ReadsTheFile()
    {
        var pdf = Encoding.ASCII.GetBytes("junk from a mail gateway\n").Concat(TestPdf.With(new TestPdf.File("factur-x.xml", "<a/>"u8.ToArray()))).ToArray();

        using var attachments = CreateReader().Open(pdf, 1024);

        Assert.Equal("<a/>"u8.ToArray(), attachments.Read(0));
    }

    // Damage PdfPig repairs by searching the whole file; the decoy must not stop that.
    [Theory]
    [InlineData("startxref points nowhere")]
    [InlineData("no startxref")]
    [InlineData("startxref misspelt startref")]
    [InlineData("no number after startxref")]
    [InlineData("junk startxref after the end")]
    [InlineData("xref keyword damaged")]
    [InlineData("xref entries damaged")]
    public void Open_DamagedCrossReferenceData_ReadsTheFile(string damage)
    {
        var text = Encoding.Latin1.GetString(TestPdf.With(new TestPdf.File("factur-x.xml", "<a/>"u8.ToArray())));
        var startxref = text.LastIndexOf("startxref\n", StringComparison.Ordinal);
        var tail = text[startxref..];
        var damaged = damage switch
        {
            "startxref points nowhere" => text[..startxref] + "startxref\n7\n%%EOF\n",
            "no startxref" => text[..startxref],
            "startxref misspelt startref" => text[..startxref] + tail.Replace("startxref", "startref", StringComparison.Ordinal),
            "no number after startxref" => text[..startxref] + "startxref\n%%EOF\n",
            "junk startxref after the end" => text + "\nstartxref\n99999999999999999999\n%%EOF\n",
            "xref keyword damaged" => text.Replace("\nxref\n", "\nxrf\n", StringComparison.Ordinal),
            "xref entries damaged" => text.Replace("00000 n", "0000x n", StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(damage)),
        };

        using var attachments = CreateReader().Open(Encoding.Latin1.GetBytes(damaged), 1024);

        Assert.Equal("<a/>"u8.ToArray(), attachments.Read(0));
    }

    // Appends objects numbered from 7 and a trailer whose catalog is object 7.
    private static byte[] AppendUpdate(byte[] pdf, params string[] objects)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var at = text.LastIndexOf("startxref\n", StringComparison.Ordinal) + "startxref\n".Length;
        var previous = text[at..text.IndexOf('\n', at)];
        var update = new StringBuilder();
        var offsets = new List<int>();
        foreach (var (body, i) in objects.Select((b, i) => (b, i)))
        {
            offsets.Add(pdf.Length + update.Length);
            update.Append($"{7 + i} 0 obj\n{body}\nendobj\n");
        }
        var xref = pdf.Length + update.Length;
        update.Append($"xref\n7 {objects.Length}\n");
        foreach (var offset in offsets)
            update.Append($"{offset:D10} 00000 n \n");
        update.Append($"trailer\n<< /Size {7 + objects.Length} /Root 7 0 R /Prev {previous} >>\nstartxref\n{xref}\n%%EOF\n");
        return [.. pdf, .. Encoding.Latin1.GetBytes(update.ToString())];
    }
}
