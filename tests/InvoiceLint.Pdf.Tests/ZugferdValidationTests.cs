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

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (InvoiceLint.slnx) not found.");
    }
}
