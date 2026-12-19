using System.Text;
using InvoiceLint.Rules;

namespace InvoiceLint.Tests;

/// <summary>Regression tests for the v0.1 final review findings.</summary>
public class ReviewFindingsTests
{
    private static readonly InvoiceValidator Validator = new();

    // Finding 1: control characters echoed in parser messages must not make Validate throw.
    [Fact]
    public void Validate_ControlCharacter_RejectedWithoutThrowing()
    {
        var result = Validator.Validate(TestInvoices.Utf8("<Invoice>Total\u000c</Invoice>"));

        Assert.False(result.IsAccepted);
        Assert.Contains(result.Findings, f => f.Source == FindingSource.Wellformedness);
    }

    [Fact]
    public void Validate_EbcdicDeclaration_RejectedWithoutThrowing()
    {
        var result = Validator.Validate(Encoding.ASCII.GetBytes("<?xml version=\"1.0\" encoding=\"IBM037\"?><Invoice/>"));

        Assert.False(result.IsAccepted);
    }

    [Fact]
    public void Validate_RandomByteCorruption_NeverThrows()
    {
        var sample = TestInvoices.UblSample();
        var random = new Random(20261212);
        for (var i = 0; i < 300; i++)
        {
            var bytes = (byte[])sample.Clone();
            for (var flips = random.Next(1, 4); flips > 0; flips--)
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);

            var result = Validator.Validate(bytes);

            Assert.NotNull(result);
        }
    }

    // Finding 2: a processing failure must say why the invoice was rejected.
    [Fact]
    public void Validate_MissingSchematronFile_RejectedWithProcessingError()
    {
        var pack = CopyOfDefaultPack(out var root);
        File.Delete(XRechnungUblSchematron(root));
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { RulePack = pack });

        var result = validator.Validate(TestInvoices.UblSample());

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings, f => f.Code == "PROCESSING_ERROR");
        Assert.Equal(FindingSource.Processing, finding.Source);
        Assert.Equal(FindingSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Validate_AfterMissingFileIsRestored_RecoversWithoutRestart()
    {
        var pack = CopyOfDefaultPack(out var root);
        var file = XRechnungUblSchematron(root);
        var saved = File.ReadAllBytes(file);
        File.Delete(file);
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { RulePack = pack });
        validator.Validate(TestInvoices.UblSample());

        File.WriteAllBytes(file, saved);
        var result = validator.Validate(TestInvoices.UblSample());

        Assert.True(result.IsAccepted);
    }

    // #10: a report without rep:assessment must not be a silent reject.
    [Fact]
    public void Validate_ReportWithoutAssessment_RejectedWithProcessingError()
    {
        var pack = CopyOfDefaultPack(out var root);
        var report = Path.Combine(root, "resources", "default-report.xsl");
        var xsl = File.ReadAllText(report);
        var withoutAssessment = System.Text.RegularExpressions.Regex.Replace(
            xsl, @"<xsl:apply-templates select=""\$report-without-assessment"" mode=""assessment""\s*/>", "");
        Assert.NotEqual(xsl, withoutAssessment);
        File.WriteAllText(report, withoutAssessment);
        var validator = new InvoiceValidator(new InvoiceValidatorOptions { RulePack = pack });

        var result = validator.Validate(TestInvoices.UblSample());

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings, f => f.Code == "PROCESSING_ERROR");
        Assert.Equal(FindingSource.Processing, finding.Source);
        Assert.Contains("assessment", finding.Message);
    }

    // #10 review: the constructor's one-time setup runs the no-scenario report; a pack without it
    // must still construct, as before, and report the problem when validating.
    [Fact]
    public void Constructor_PackWithoutDefaultReport_DoesNotThrowAndValidationReportsIt()
    {
        var pack = CopyOfDefaultPack(out var root);
        File.Delete(Path.Combine(root, "resources", "default-report.xsl"));
        InvoiceValidator.ForgetSaxonSetUpForTests(); // so this constructor runs the setup, whatever ran before

        var validator = new InvoiceValidator(new InvoiceValidatorOptions { RulePack = pack });
        var result = validator.Validate(TestInvoices.UblSample());

        Assert.False(result.IsAccepted);
        Assert.Contains(result.Findings, f => f.Code == "PROCESSING_ERROR");
    }

    // Finding 4: deep nesting is rejected early instead of burning CPU.
    [Fact]
    public void Validate_DeeplyNested_RejectedAsTooDeep()
    {
        var xml = new StringBuilder("<Invoice>");
        for (var i = 0; i < 1000; i++)
            xml.Append("<a>");
        for (var i = 0; i < 1000; i++)
            xml.Append("</a>");
        xml.Append("</Invoice>");

        var result = Validator.Validate(TestInvoices.Utf8(xml.ToString()));

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings);
        Assert.Equal("INPUT_TOO_DEEP", finding.Code);
        Assert.Equal(FindingSource.Processing, finding.Source);
    }

    [Fact]
    public void Validate_RealInvoiceDepth_NotTooDeep()
    {
        var result = Validator.Validate(File.ReadAllBytes(TestPaths.Corpus("technical-cases/cius/01.01_comprehensive_test_ubl.xml")));

        Assert.DoesNotContain(result.Findings, f => f.Code == "INPUT_TOO_DEEP");
    }

    private static RulePack CopyOfDefaultPack(out string root)
    {
        root = Directory.CreateTempSubdirectory("invoicelint-pack-").FullName;
        var source = RulePack.LoadDefault().RootDirectory;
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return RulePack.FromDirectory(root);
    }

    private static string XRechnungUblSchematron(string root) =>
        Directory.GetFiles(Path.Combine(root, "resources", "xrechnung"), "XRechnung-UBL-validation.xsl", SearchOption.AllDirectories).Single();
}
