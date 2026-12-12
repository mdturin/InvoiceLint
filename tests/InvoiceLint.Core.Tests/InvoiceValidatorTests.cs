using System.Text;

namespace InvoiceLint.Tests;

public class InvoiceValidatorTests
{
    private static readonly InvoiceValidator Validator = new();

    private static byte[] MissingBuyerReference() => TestInvoices.UblWithout(TestInvoices.Cbc + "BuyerReference");

    [Fact]
    public void Validate_KositSample_Accepted()
    {
        var result = Validator.Validate(TestInvoices.UblSample());

        Assert.True(result.IsAccepted);
        Assert.Equal("EN16931 XRechnung (UBL Invoice)", result.ScenarioName);
        Assert.DoesNotContain(result.Findings, f => f.Severity == FindingSeverity.Error);
    }

    [Fact]
    public void Validate_MissingBuyerReference_Rejected()
    {
        var result = Validator.Validate(MissingBuyerReference());

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings, f => f.Code == "BR-DE-15");
        Assert.Equal(FindingSeverity.Error, finding.Severity);
        Assert.Equal(FindingSource.Schematron, finding.Source);
        Assert.True(finding.Line > 0, $"line was {finding.Line}");
    }

    public static TheoryData<string, byte[]> NotInvoices => new()
    {
        { "empty", [] },
        { "pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n%âãÏÓ\n1 0 obj") },
        { "html", Encoding.UTF8.GetBytes("<html/>") },
        { "text", Encoding.UTF8.GetBytes("hello") },
    };

    [Theory]
    [MemberData(nameof(NotInvoices))]
    public void Validate_NotAnInvoice_RejectedWithoutThrowing(string name, byte[] input)
    {
        var result = Validator.Validate(input);

        Assert.False(result.IsAccepted, name);
        Assert.NotEmpty(result.Findings);
    }

    [Fact]
    public void Validate_NoScenario_ExplainsSupportedScenarios()
    {
        var result = Validator.Validate(File.ReadAllBytes(TestPaths.Fixture("peppol-bis-ubl.xml")));

        var finding = Assert.Single(result.Findings, f => f.Code == "NO_SCENARIO");
        Assert.Equal(FindingSeverity.Error, finding.Severity);
        Assert.Contains("EN16931 XRechnung (UBL Invoice)", finding.Message);
    }

    [Fact]
    public async Task ValidateAsync_TooLarge_RejectedWithInputTooLarge()
    {
        var limit = new InvoiceValidatorOptions().MaxInputBytes;
        using var stream = new GuardedStream(totalBytes: limit + 1L, maxReadable: limit + 1L);

        var result = await Validator.ValidateAsync(stream, TestContext.Current.CancellationToken);

        Assert.False(result.IsAccepted);
        var finding = Assert.Single(result.Findings);
        Assert.Equal("INPUT_TOO_LARGE", finding.Code);
        Assert.Equal(FindingSource.Processing, finding.Source);
    }

    public static TheoryData<string> Encodings => new() { "utf8-bom", "utf16", "crlf" };

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Validate_Encodings_SameVerdictAndLines(string variant)
    {
        var lf = Encoding.UTF8.GetString(MissingBuyerReference()).TrimStart('\uFEFF').Replace("\r\n", "\n");
        var baseline = Validator.Validate(Encoding.UTF8.GetBytes(lf));
        var bytes = variant switch
        {
            "utf8-bom" => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(lf)],
            "utf16" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(lf.Replace("encoding=\"utf-8\"", "encoding=\"utf-16\"", StringComparison.OrdinalIgnoreCase))],
            _ => Encoding.UTF8.GetBytes(lf.Replace("\n", "\r\n")),
        };

        var result = Validator.Validate(bytes);

        Assert.Equal(baseline.IsAccepted, result.IsAccepted);
        Assert.Equal(
            baseline.Findings.Single(f => f.Code == "BR-DE-15").Line,
            result.Findings.Single(f => f.Code == "BR-DE-15").Line);
    }

    [Fact]
    public void Validate_Parallel_SameResults()
    {
        byte[][] inputs =
        [
            TestInvoices.UblSample(),
            MissingBuyerReference(),
            File.ReadAllBytes(TestPaths.Corpus("business-cases/standard/01.01a-INVOICE_uncefact.xml")),
            File.ReadAllBytes(TestPaths.Fixture("peppol-bis-ubl.xml")),
        ];
        static string Signature(ValidationResult r) => $"{r.IsAccepted}|{string.Join(",", r.Findings.Select(f => f.Code))}";
        var expected = inputs.Select(i => Signature(Validator.Validate(i))).ToArray();
        var actual = new string[64];

        Parallel.For(0, actual.Length, i => actual[i] = Signature(Validator.Validate(inputs[i % inputs.Length])));

        for (var i = 0; i < actual.Length; i++)
            Assert.Equal(expected[i % inputs.Length], actual[i]);
    }

    /// <summary>A stream of <c>totalBytes</c> spaces that fails if more than <c>maxReadable</c> bytes are read.</summary>
    private sealed class GuardedStream(long totalBytes, long maxReadable) : Stream
    {
        private long _position;

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, totalBytes - _position);
            if (_position + n > maxReadable)
                throw new InvalidOperationException("Read past the allowed limit.");
            Array.Fill(buffer, (byte)' ', offset, n);
            _position += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
