using InvoiceLint.Pdf.PdfPig;

namespace InvoiceLint.Pdf.Tests;

/// <summary>End to end: a real KoSIT CII invoice inside a PDF, read with PdfPig, through the full validator.</summary>
public class ZugferdValidationTests
{
    private static readonly InvoiceValidator Validator = new(new InvoiceValidatorOptions { PdfAttachmentReader = new PdfPigAttachmentReader() });

    private static byte[] Cii(string file) => System.IO.File.ReadAllBytes(Path.Combine(
        RepoRoot(), "tests", "corpus", "kosit", "business-cases", "standard", file));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_ZugferdPdf_SameVerdictScenarioAndFindingsAsTheXml(bool compress)
    {
        var xml = Cii("01.01a-INVOICE_uncefact.xml");
        var pdf = TestPdf.With(new TestPdf.File("logo.png", [1, 2, 3]), new TestPdf.File("factur-x.xml", xml, compress));

        var fromPdf = Validator.Validate(pdf);
        var fromXml = Validator.Validate(xml);

        Assert.True(fromPdf.IsAccepted);
        Assert.Equal(fromXml.ScenarioName, fromPdf.ScenarioName);
        Assert.Equal(
            fromXml.Findings.Select(f => (f.Code, f.Severity, f.Line)),
            fromPdf.Findings.Select(f => (f.Code, f.Severity, f.Line)));
    }

    [Fact]
    public void Validate_BrokenPdf_RejectedAsUnreadable()
    {
        var result = Validator.Validate("%PDF-1.7\ngarbage"u8.ToArray());

        Assert.False(result.IsAccepted);
        Assert.Equal("PDF_UNREADABLE", Assert.Single(result.Findings).Code);
    }

    // Encrypted PDFs (#17).

    [Fact]
    public void Validate_EncryptedWithAnOwnerPasswordOnly_SameVerdictAndFindingsAsTheXml()
    {
        var xml = Cii("01.01a-INVOICE_uncefact.xml");

        var fromPdf = Validator.Validate(TestPdf.Fixture("encrypted-kosit-invoice.pdf"));
        var fromXml = Validator.Validate(xml);

        Assert.True(fromPdf.IsAccepted);
        Assert.Equal(fromXml.ScenarioName, fromPdf.ScenarioName);
        Assert.Equal(
            fromXml.Findings.Select(f => (f.Code, f.Severity, f.Line)),
            fromPdf.Findings.Select(f => (f.Code, f.Severity, f.Line)));
    }

    [Fact]
    public void Validate_NeedsAUserPassword_UnreadableSayingItIsEncrypted()
    {
        var result = Validator.Validate(TestPdf.Fixture("encrypted-user-password.pdf"));

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings);
        Assert.Equal("PDF_UNREADABLE", finding.Code);
        Assert.Contains("encrypted", finding.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("password", finding.Message, StringComparison.OrdinalIgnoreCase);
    }

    // Deeply nested PDFs (#16): the process must survive, and only what leads to the invoice counts.

    [Fact]
    public void Validate_ArraysNestedFarBeyondAnyLimit_RejectedAsUnreadable()
    {
        var pdf = TestPdf.WithStructure(
            new(Catalog: "/Deep " + new string('[', 100_000) + new string(']', 100_000)),
            new TestPdf.File("factur-x.xml", Cii("01.01a-INVOICE_uncefact.xml")));

        var result = Validator.Validate(pdf);

        Assert.False(result.IsAccepted);
        Assert.Equal("PDF_UNREADABLE", Assert.Single(result.Findings).Code);
    }

    [Fact]
    public void Validate_PageTreeFarDeeperThanAnyStack_InvoiceStillValidated()
    {
        var invoice = new TestPdf.File("factur-x.xml", Cii("01.01a-INVOICE_uncefact.xml"), Compress: true);
        var first = TestPdf.FirstFreeObject(invoice);
        var pdf = TestPdf.WithStructure(
            new(PageKids: $"{first} 0 R", Objects: n => TestPdf.Chain(n, 100_000, "3 0 R", "/Type /Pages /Count 1")),
            invoice);

        var result = Validator.Validate(pdf);

        Assert.True(result.IsAccepted);
    }

    // Hostile PDFs (#9): bombs that inflate to 256 MiB, a 1 MiB limit, and a ceiling on what
    // validating them may allocate. Before #9 each of these allocated more than the bomb's size.
    private const long BombBytes = 256L * 1024 * 1024;
    private const long AllocationCeiling = 8L * 1024 * 1024;
    private static readonly InvoiceValidator Limited = new(new InvoiceValidatorOptions
    {
        PdfAttachmentReader = new PdfPigAttachmentReader(),
        MaxInputBytes = 1024 * 1024,
    });

    [Fact]
    public void Validate_PdfWithObjectAndXrefStreams_SameVerdictAsTheXml()
    {
        var xml = Cii("01.01a-INVOICE_uncefact.xml");
        var pdf = TestPdf.WithObjectStream(0, new TestPdf.File("factur-x.xml", xml, Compress: true));

        var result = Validator.Validate(pdf);

        Assert.True(result.IsAccepted, string.Join("; ", result.Findings.Select(f => f.Code + " " + f.Message)));
        Assert.Equal(Validator.Validate(xml).ScenarioName, result.ScenarioName);
    }

    [Fact]
    public void Validate_FlateBombAsTheInvoice_TooLargeWithoutInflatingIt()
    {
        var pdf = TestPdf.With(new TestPdf.File("factur-x.xml", TestPdf.DeflatedZeros(BombBytes), Deflated: true));

        var (result, allocated) = Measure(() => Limited.Validate(pdf));

        Assert.Equal("INPUT_TOO_LARGE", Assert.Single(result.Findings).Code);
        Assert.InRange(allocated, 0, AllocationCeiling);
    }

    [Fact]
    public void Validate_FlateBombInTheObjectStream_UnreadableWithoutInflatingIt()
    {
        var pdf = TestPdf.WithObjectStream(BombBytes, new TestPdf.File("factur-x.xml", Cii("01.01a-INVOICE_uncefact.xml")));

        var (result, allocated) = Measure(() => Limited.Validate(pdf));

        var finding = Assert.Single(result.Findings);
        Assert.Equal("PDF_UNREADABLE", finding.Code);
        Assert.Contains("1048576", finding.Message);
        Assert.InRange(allocated, 0, AllocationCeiling);
    }

    [Fact]
    public void Validate_HugeOtherAttachment_InvoiceStillValidatedAndBombNeverInflated()
    {
        var xml = Cii("01.01a-INVOICE_uncefact.xml");
        var pdf = TestPdf.With(
            new TestPdf.File("scan.bin", TestPdf.DeflatedZeros(BombBytes), Deflated: true),
            new TestPdf.File("factur-x.xml", xml));
        Limited.Validate(xml); // compiles the CII rules, so only the PDF's own cost is compared below

        var (_, fromXml) = Measure(() => Limited.Validate(xml));
        var (result, fromPdf) = Measure(() => Limited.Validate(pdf));

        Assert.True(result.IsAccepted, string.Join("; ", result.Findings.Select(f => f.Code + " " + f.Message)));
        Assert.InRange(fromPdf - fromXml, 0, AllocationCeiling);
    }

    // Validates a classic and an object-stream PDF first, so JIT and first-use setup are not counted.
    private static (ValidationResult Result, long Allocated) Measure(Func<ValidationResult> validate)
    {
        var xml = Cii("01.01a-INVOICE_uncefact.xml");
        Limited.Validate(TestPdf.With(new TestPdf.File("factur-x.xml", xml, Compress: true)));
        Limited.Validate(TestPdf.WithObjectStream(0, new TestPdf.File("factur-x.xml", xml, Compress: true)));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = validate();
        return (result, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (InvoiceLint.slnx) not found.");
    }
}
