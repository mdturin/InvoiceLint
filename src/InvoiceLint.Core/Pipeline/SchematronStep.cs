using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Pipeline;

/// <summary>Runs one compiled Schematron stylesheet and returns its SVRL output document.</summary>
internal sealed class SchematronStep
{
    private readonly CompiledRuleCache _cache;

    public SchematronStep(CompiledRuleCache cache) => _cache = cache;

    public XdmNode Run(XdmNode document, RuleResource xsl)
    {
        var transformer = _cache.Get(xsl.Location).Load30();
        // KoSIT's XRechnung stylesheets read the invoice in global parameters.
        transformer.GlobalContextItem = document;
        var destination = new XdmDestination();
        transformer.ApplyTemplates(document, destination);
        return destination.XdmNode;
    }
}
