using System.Text;
using InvoiceLint.Pdf;

namespace InvoiceLint.Tests.Pdf;

public class PdfInputTests
{
    private static readonly byte[] PdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\n% fake, the reader below never parses it\n");

    private static byte[] CiiSample() =>
        File.ReadAllBytes(TestPaths.Corpus("business-cases/standard/01.01a-INVOICE_uncefact.xml"));

    private static InvoiceValidator WithReader(IPdfAttachmentReader reader, int? maxInputBytes = null) =>
        new(maxInputBytes is { } max
            ? new InvoiceValidatorOptions { PdfAttachmentReader = reader, MaxInputBytes = max }
            : new InvoiceValidatorOptions { PdfAttachmentReader = reader });

    private static InvoiceValidator WithAttachments(params (string Name, byte[] Content)[] files) =>
        WithReader(new FakeReader(_ => new FakeAttachments(files)));

    [Fact]
    public void Validate_PdfWithFacturXAttachment_SameResultAsTheXml()
    {
        var xml = CiiSample();
        var validator = WithAttachments(("factur-x.xml", xml));

        var fromPdf = validator.Validate(PdfBytes);
        var fromXml = validator.Validate(xml);

        Assert.True(fromPdf.IsAccepted);
        Assert.Equal(fromXml.ScenarioName, fromPdf.ScenarioName);
        Assert.Equal(
            fromXml.Findings.Select(f => (f.Code, f.Severity)),
            fromPdf.Findings.Select(f => (f.Code, f.Severity)));
    }

    [Fact]
    public void Validate_PdfWithoutReader_RejectedWithReaderMissing()
    {
        var result = new InvoiceValidator().Validate(PdfBytes);

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings);
        Assert.Equal("PDF_READER_MISSING", finding.Code);
        Assert.Equal(FindingSource.Processing, finding.Source);
        Assert.Contains("Mdturin.InvoiceLint.Pdf.PdfPig", finding.Message);
    }

    [Fact]
    public void Validate_PdfWithoutInvoiceAttachment_RejectedAndListsWhatWasFound()
    {
        var validator = WithAttachments(("logo.png", new byte[] { 1, 2, 3 }), ("terms.txt", new byte[] { 4 }));

        var result = validator.Validate(PdfBytes);

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings);
        Assert.Equal("PDF_NO_INVOICE", finding.Code);
        Assert.Contains("factur-x.xml", finding.Message);
        Assert.Contains("logo.png", finding.Message);
        Assert.Contains("terms.txt", finding.Message);
    }

    [Fact]
    public void Validate_PdfWithNoAttachments_RejectedWithNoInvoice()
    {
        var result = WithAttachments().Validate(PdfBytes);

        Assert.Equal("PDF_NO_INVOICE", Assert.Single(result.Findings).Code);
    }

    [Fact]
    public void Validate_UnreadablePdf_RejectedWithUnreadableAndReason()
    {
        var validator = WithReader(new FakeReader(_ => throw new PdfAttachmentReadException("no xref table")));

        var result = validator.Validate(PdfBytes);

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings);
        Assert.Equal("PDF_UNREADABLE", finding.Code);
        Assert.Contains("no xref table", finding.Message);
    }

    [Theory]
    [InlineData("factur-x.xml")]
    [InlineData("ZUGFeRD-invoice.xml")]
    [InlineData("zugferd-invoice.xml")]
    [InlineData("xrechnung.xml")]
    [InlineData("FACTUR-X.XML")]
    public void Validate_KnownInvoiceFileName_IsUsed(string name)
    {
        var validator = WithAttachments(("readme.xml", new byte[] { 0 }), (name, CiiSample()));

        Assert.True(validator.Validate(PdfBytes).IsAccepted, name);
    }

    [Fact]
    public void Validate_KnownNamePreferredOverOrderInPdf()
    {
        var validator = WithAttachments(("xrechnung.xml", new byte[] { 0 }), ("factur-x.xml", CiiSample()));

        Assert.True(validator.Validate(PdfBytes).IsAccepted);
    }

    [Fact]
    public void Validate_SingleUnknownXmlAttachment_IsUsed()
    {
        var validator = WithAttachments(("logo.png", new byte[] { 1 }), ("rechnung-4711.xml", CiiSample()));

        Assert.True(validator.Validate(PdfBytes).IsAccepted);
    }

    [Fact]
    public void Validate_SeveralUnknownXmlAttachments_RejectedWithNoInvoice()
    {
        var validator = WithAttachments(("a.xml", CiiSample()), ("b.xml", CiiSample()));

        Assert.Equal("PDF_NO_INVOICE", Assert.Single(validator.Validate(PdfBytes).Findings).Code);
    }

    [Fact]
    public void Validate_EmbeddedXmlOverTheSizeLimit_RejectedAsTooLarge()
    {
        var validator = WithReader(new FakeReader(_ => new FakeAttachments(("factur-x.xml", new byte[2048]))), maxInputBytes: 1024);

        Assert.Equal("INPUT_TOO_LARGE", Assert.Single(validator.Validate(PdfBytes).Findings).Code);
    }

    [Fact]
    public void Validate_ReaderThrowsSomethingElse_StillAFindingNotAnException()
    {
        var validator = WithReader(new FakeReader(_ => throw new InvalidOperationException("reader bug")));

        var result = validator.Validate(PdfBytes);

        var finding = Assert.Single(result.Findings);
        Assert.Equal("PDF_UNREADABLE", finding.Code);
        Assert.Contains("reader bug", finding.Message);
    }

    [Fact]
    public void Validate_ReaderReturnsNull_RejectedAsUnreadable()
    {
        var validator = WithReader(new FakeReader(_ => null!));

        Assert.Equal("PDF_UNREADABLE", Assert.Single(validator.Validate(PdfBytes).Findings).Code);
    }

    [Fact]
    public void Validate_KnownNameInsideAFolder_IsUsed()
    {
        var validator = WithAttachments(("attachments/factur-x.xml", CiiSample()));

        Assert.True(validator.Validate(PdfBytes).IsAccepted);
    }

    [Fact]
    public void Validate_HostileAttachmentNames_AreCleanedAndCapped()
    {
        var names = Enumerable.Range(1, 15).Select(i => $"file{i}.bin").Prepend("evil\u001b[31m" + new string('x', 500)).ToArray();
        var validator = WithAttachments([.. names.Select(n => (n, new byte[] { 0 }))]);

        var message = Assert.Single(validator.Validate(PdfBytes).Findings).Message;

        Assert.DoesNotContain('\u001b', message);
        Assert.DoesNotContain(new string('x', 100), message);
        Assert.Contains("and 6 more", message);
        Assert.DoesNotContain("file15.bin", message);
    }

    [Fact]
    public void Validate_XmlInput_NeverCallsTheReader()
    {
        var reader = new FakeReader(_ => throw new InvalidOperationException("reader must not be called"));

        var result = WithReader(reader).Validate(CiiSample());

        Assert.True(result.IsAccepted);
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public void Validate_Pdf_OpensWithTheLimitAndReadsOnlyTheInvoice()
    {
        var attachments = new FakeAttachments(("logo.png", new byte[] { 1 }), ("factur-x.xml", CiiSample()), ("terms.txt", new byte[] { 2 }));
        var reader = new FakeReader(_ => attachments);

        var result = WithReader(reader, maxInputBytes: 5_000_000).Validate(PdfBytes);

        Assert.True(result.IsAccepted);
        Assert.Equal(5_000_000, reader.MaxDecodedBytes);
        Assert.Equal([1], attachments.Reads);
        Assert.True(attachments.Disposed);
    }

    [Fact]
    public void Validate_ReaderSaysTheInvoiceIsOverTheLimit_RejectedAsTooLarge()
    {
        var validator = WithReader(new FakeReader(_ => new FakeAttachments(("factur-x.xml", CiiSample())) { OverLimit = true }));

        Assert.Equal("INPUT_TOO_LARGE", Assert.Single(validator.Validate(PdfBytes).Findings).Code);
    }

    [Fact]
    public void Validate_ReadingTheInvoiceFails_RejectedAsUnreadableAndDisposed()
    {
        var attachments = new FakeAttachments(("factur-x.xml", CiiSample())) { ReadError = new PdfAttachmentReadException("bad stream") };

        var result = WithReader(new FakeReader(_ => attachments)).Validate(PdfBytes);

        var finding = Assert.Single(result.Findings);
        Assert.Equal("PDF_UNREADABLE", finding.Code);
        Assert.Contains("bad stream", finding.Message);
        Assert.True(attachments.Disposed);
    }

    private sealed class FakeReader(Func<int, IPdfAttachments> open) : IPdfAttachmentReader
    {
        public int Calls { get; private set; }

        public int MaxDecodedBytes { get; private set; }

        public IPdfAttachments Open(byte[] pdf, int maxDecodedBytes)
        {
            Calls++;
            MaxDecodedBytes = maxDecodedBytes;
            return open(maxDecodedBytes);
        }
    }

    private sealed class FakeAttachments(params (string Name, byte[] Content)[] files) : IPdfAttachments
    {
        public IReadOnlyList<string> FileNames { get; } = [.. files.Select(f => f.Name)];

        public List<int> Reads { get; } = [];

        public bool OverLimit { get; init; }

        public Exception? ReadError { get; init; }

        public bool Disposed { get; private set; }

        public byte[]? Read(int index)
        {
            Reads.Add(index);
            if (ReadError is not null)
                throw ReadError;
            return OverLimit ? null : files[index].Content;
        }

        public void Dispose() => Disposed = true;
    }
}
