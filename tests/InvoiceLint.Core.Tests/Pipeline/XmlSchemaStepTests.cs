using InvoiceLint.Pipeline;
using InvoiceLint.Rules;

namespace InvoiceLint.Tests.Pipeline;

public class XmlSchemaStepTests
{
    private static readonly RuleResource UblInvoiceXsd = new("XML Schema for UBL 2.1 Invoice", "resources/ubl/2.1/xsd/maindoc/UBL-Invoice-2.1.xsd");
    private static readonly XmlSchemaStep Step = new(RulePack.LoadDefault());

    [Fact]
    public void Validate_KositSample_NoErrors()
    {
        Assert.Empty(Step.Validate(TestInvoices.UblSample(), [UblInvoiceXsd]));
    }

    [Fact]
    public void Validate_MissingIssueDate_ReportsErrorWithRow()
    {
        var errors = Step.Validate(TestInvoices.UblWithout(TestInvoices.Cbc + "IssueDate"), [UblInvoiceXsd]);

        Assert.Contains(errors, e => e.Severity == XmlSeverity.Error && e.Row > 0);
    }
}
