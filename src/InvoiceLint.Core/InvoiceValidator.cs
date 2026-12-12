using InvoiceLint.Pipeline;
using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint;

/// <summary>
/// Validates XRechnung / EN 16931 invoices with the KoSIT rules, the way the KoSIT validator does.
/// One instance is thread-safe and meant to be shared.
/// </summary>
public sealed class InvoiceValidator
{
    private readonly InvoiceValidatorOptions _options;
    private readonly RulePack _pack;
    private readonly Processor _processor = new(false);
    private readonly ScenarioCatalog _catalog;
    private readonly CompiledRuleCache _cache;
    private readonly XmlSchemaStep _xsd;
    private readonly SchematronStep _schematron;
    private readonly ReportStep _report;
    private readonly FindingReader _findings;

    // SaxonCS's one-time static setup is not thread-safe: processors that compile XPath at the
    // same moment in a cold process can compile an expression wrongly, for good (a valid invoice
    // then matches no scenario). So validators are built one at a time, and the first one in the
    // process evaluates every scenario match once, which completes that setup.
    private static readonly Lock ConstructionLock = new();
    private static bool _saxonSetUp;

    public InvoiceValidator(InvoiceValidatorOptions? options = null)
    {
        _options = options ?? new InvoiceValidatorOptions();
        _pack = _options.RulePack ?? RulePack.LoadDefault();
        lock (ConstructionLock)
        {
            _catalog = ScenarioCatalog.Load(_pack, _processor);
            _cache = new CompiledRuleCache(_processor, _pack);
            _xsd = new XmlSchemaStep(_pack);
            _schematron = new SchematronStep(_cache);
            _report = new ReportStep(_processor, _cache);
            _findings = new FindingReader(_processor);
            if (!_saxonSetUp)
            {
                _catalog.Match(_processor.NewDocumentBuilder().Build(new StringReader("<setup/>")));
                _saxonSetUp = true;
            }
        }
    }

    /// <summary>Compiles every stylesheet up front, so the first validation is not slow.</summary>
    public void WarmUp() =>
        _cache.WarmUp(_catalog.Scenarios
            .SelectMany(s => s.Schematrons.Append(s.Report))
            .Append(_catalog.NoScenarioReport)
            .Select(r => r.Location));

    public async Task<ValidationResult> ValidateAsync(Stream input, CancellationToken cancellationToken = default)
    {
        var limit = _options.MaxInputBytes;
        var buffer = new byte[Math.Min(limit + 1, 81920)];
        using var collected = new MemoryStream();
        int read;
        while (collected.Length <= limit
               && (read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, limit + 1 - collected.Length)), cancellationToken)) > 0)
        {
            collected.Write(buffer, 0, read);
        }
        return collected.Length > limit ? TooLarge() : Validate(collected.ToArray());
    }

    public ValidationResult Validate(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > _options.MaxInputBytes)
            return TooLarge();

        try
        {
            return Run(xml);
        }
        catch (Exception ex) when (ex is SaxonApiException or RuleProcessingException)
        {
            // The rules themselves could not run (for example a rule-pack file is missing), so
            // there is no KoSIT report. Say why instead of rejecting silently.
            return Rejected("PROCESSING_ERROR", ex.Message);
        }
    }

    private ValidationResult Run(byte[] xml)
    {
        var doc = XmlInput.Load(xml, _processor);
        if (doc.TooDeep)
            return Rejected("INPUT_TOO_DEEP", $"Elements are nested more than {XmlInput.MaxDepth} levels deep.");
        var scenario = doc.Node is null ? null : _catalog.Match(doc.Node);
        if (scenario is null)
            return Finish(doc, null, CreateReportInputBuilder.Build(_processor, doc, null, null, [], [], null, DateTimeOffset.UtcNow), _catalog.NoScenarioReport, null);

        var xsdErrors = _xsd.Validate(xml, scenario.Schemas);
        var schematron = new List<(RuleResource, XdmNode)>();
        string? processingError = null;
        // Like KoSIT: Schematron only runs on schema-valid documents.
        if (xsdErrors.Count == 0)
        {
            try
            {
                foreach (var xsl in scenario.Schematrons)
                    schematron.Add((xsl, _schematron.Run(doc.Node!, xsl)));
            }
            catch (Exception ex) when (ex is SaxonApiException or RuleProcessingException)
            {
                processingError = $"Schematron processing failed: {ex.Message}";
            }
        }

        var input = CreateReportInputBuilder.Build(_processor, doc, scenario, xsdErrors, scenario.Schemas, schematron, processingError, DateTimeOffset.UtcNow);
        return Finish(doc, scenario, input, scenario.Report, processingError);
    }

    private ValidationResult Finish(LoadedDocument doc, Scenario? scenario, XdmNode input, RuleResource reportXsl, string? processingError)
    {
        var report = _report.CreateReport(input, doc.Node, reportXsl);
        var findings = _findings.Read(report, scenario, doc.Node);
        // KoSIT's no-scenario report carries no message for a well-formed document; say why it was rejected.
        if (scenario is null && doc.Node is not null)
            findings = [.. findings, NoScenarioFinding()];
        // KoSIT puts a processing error only into the report's HTML explanation, never into a message.
        if (processingError is not null)
            findings = [.. findings, ProcessingFinding("PROCESSING_ERROR", processingError)];
        return new ValidationResult(
            _report.IsAccepted(report, scenario),
            scenario?.Name,
            findings,
            report.ToString(),
            _pack.Version);
    }

    private Finding NoScenarioFinding() => new(
        "NO_SCENARIO",
        FindingSeverity.Error,
        "No rule set applies to this document. Check the root element and its CustomizationID "
            + "(UBL) or GuidelineSpecifiedDocumentContextParameter/ID (CII). Supported: "
            + string.Join("; ", _catalog.Scenarios.Select(s => s.Name)) + ".",
        null,
        null,
        null,
        FindingSource.Processing,
        null);

    private ValidationResult TooLarge() =>
        Rejected("INPUT_TOO_LARGE", $"Input is larger than the {_options.MaxInputBytes} byte limit.");

    private ValidationResult Rejected(string code, string message) =>
        new(false, null, [ProcessingFinding(code, message)], "", _pack.Version);

    private static Finding ProcessingFinding(string code, string message) =>
        new(code, FindingSeverity.Error, message, null, null, null, FindingSource.Processing, null);
}
