using InvoiceLint.Pipeline;
using Saxon.Api;

namespace InvoiceLint.Tests.Pipeline;

public class SvrlLocationTests
{
    private const string Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private const string Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly Processor Processor = new(false);
    private static readonly byte[] Sample = TestInvoices.UblSample();
    private static readonly XdmNode Document = XmlInput.Load(Sample, Processor).Node!;

    private static int LineOf(string marker, int occurrence)
    {
        var lines = File.ReadAllLines(TestPaths.Corpus("business-cases/standard/01.01a-INVOICE_ubl.xml"));
        return lines.Select((text, i) => (text, line: i + 1)).Where(x => x.text.Contains(marker)).ElementAt(occurrence - 1).line;
    }

    [Fact]
    public void Resolve_SecondInvoiceLine_ReturnsItsElement()
    {
        var node = SvrlLocation.Resolve(Document, $"/Q{{{Inv}}}Invoice[1]/Q{{{Cac}}}InvoiceLine[2]");

        Assert.NotNull(node);
        Assert.Equal(LineOf("<cac:InvoiceLine>", 2), node.LineNumber);
    }

    [Fact]
    public void Resolve_AttributeStep_ReturnsOwnerElement()
    {
        var node = SvrlLocation.Resolve(Document, $"/Q{{{Inv}}}Invoice[1]/Q{{{Cac}}}InvoiceLine[1]/@unitCode");

        Assert.Equal(LineOf("<cac:InvoiceLine>", 1), node?.LineNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a path")]
    [InlineData("/Q{urn:x}Missing[1]")]
    public void Resolve_Unresolvable_ReturnsNull(string location)
    {
        Assert.Null(SvrlLocation.Resolve(Document, location));
    }
}
