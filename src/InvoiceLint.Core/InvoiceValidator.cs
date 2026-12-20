using InvoiceLint.Pdf;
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

    // SaxonCS's one-time static setup is not thread-safe. In a cold process, processors that
    // compile XPath at the same moment can compile an expression wrongly, for good (a valid invoice
    // then matches no scenario), and a report stylesheet run for the first time while another
    // validator compiles can lose its rep:assessment, and Schematron run for the first time by
    // many validators at once can give wrong results (#10). So validators are built one at a time,
    // and the first one in the process validates a non-invoice and a sample UBL and CII invoice,
    // which runs every pipeline step once and completes the setup (docs/known-issues.md).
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
                _saxonSetUp = SetUpSaxon();
        }
    }

    /// <summary>Runs once per process, under <see cref="ConstructionLock"/>. False when the rule pack could not be run.</summary>
    private bool SetUpSaxon()
    {
        try
        {
            // A non-invoice runs the scenario matches and the no-scenario report; a sample UBL and CII
            // invoice run the schema, Schematron and report steps of both syntaxes, so Saxon's
            // one-time setup is done before validators run in parallel.
            Run("<setup/>"u8.ToArray());
            foreach (var sample in SetupSamples)
                Run(sample);
            return true;
        }
        catch (Exception ex) when (ex is SaxonApiException or RuleProcessingException)
        {
            // A broken rule pack (for example no default-report.xsl) must not break construction;
            // Validate reports it as PROCESSING_ERROR. Do the scenario-match part of the setup and
            // let the next validator try the rest.
            _catalog.Match(_processor.NewDocumentBuilder().Build(new StringReader("<setup/>")));
            return false;
        }
    }

    private static IEnumerable<byte[]> SetupSamples =>
        new[] { "InvoiceLint.Setup.ubl.xml", "InvoiceLint.Setup.cii.xml" }.Select(name =>
        {
            using var stream = typeof(InvoiceValidator).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Embedded resource {name} is missing.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        });

    /// <summary>Tests only: makes the next constructor run the one-time setup again (harmless in a warm process).</summary>
    internal static void ForgetSaxonSetUpForTests()
    {
        lock (ConstructionLock)
            _saxonSetUp = false;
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

    /// <summary>
    /// Validates an invoice: UBL or CII XML, or a ZUGFeRD / Factur-X PDF when
    /// <see cref="InvoiceValidatorOptions.PdfAttachmentReader"/> is set. A PDF gives the same result
    /// as its embedded XML would.
    /// </summary>
    public ValidationResult Validate(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > _options.MaxInputBytes)
            return TooLarge();
        return PdfInput.IsPdf(xml) ? ValidatePdf(xml) : ValidateXml(xml);
    }

    private ValidationResult ValidatePdf(byte[] pdf)
    {
        if (_options.PdfAttachmentReader is not { } reader)
        {
            return Rejected("PDF_READER_MISSING",
                "This is a PDF. To validate the invoice XML embedded in a ZUGFeRD / Factur-X PDF, add the "
                + "Mdturin.InvoiceLint.Pdf.PdfPig package and set InvoiceValidatorOptions.PdfAttachmentReader.");
        }

        var (xml, rejected) = ReadEmbeddedInvoice(reader, pdf);
        return rejected ?? ValidateXml(xml!);
    }

    // Opens the PDF, picks the invoice by file name and decompresses only that file. The PDF is
    // closed again before the XML is validated.
    private (byte[]? Xml, ValidationResult? Rejected) ReadEmbeddedInvoice(IPdfAttachmentReader reader, byte[] pdf)
    {
        // A PDF is untrusted input and readers can be third-party code: whatever goes wrong in one
        // must become a finding, not an exception.
        try
        {
            using var attachments = reader.Open(pdf, _options.MaxInputBytes)
                ?? throw new PdfAttachmentReadException($"{reader.GetType().Name} returned no attachments.");
            var names = attachments.FileNames
                ?? throw new PdfAttachmentReadException($"{reader.GetType().Name} returned no file names.");
            if (PdfInput.SelectInvoice(names) is not { } index)
                return (null, Rejected("PDF_NO_INVOICE", PdfInput.NoInvoiceMessage(names)));
            var xml = attachments.Read(index);
            return xml is null || xml.Length > _options.MaxInputBytes ? (null, TooLarge()) : (xml, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (null, Rejected("PDF_UNREADABLE", $"The PDF cannot be read: {ex.Message}"));
        }
    }

    private ValidationResult ValidateXml(byte[] xml)
    {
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
        // Without an assessment there is no verdict, so the result is a reject; never let that be silent (#10).
        if (!ReportStep.HasAssessment(report))
        {
            findings = [.. findings, ProcessingFinding("PROCESSING_ERROR",
                "The validation report has no assessment (rep:assessment), so no verdict could be made. "
                + "Please report this at https://github.com/mdturin/InvoiceLint/issues.")];
        }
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
