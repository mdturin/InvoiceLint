using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Pipeline;

/// <summary>
/// Builds KoSIT's <c>createReportInput</c> document (createReportInput.xsd 1.0.2), the input of
/// a scenario's report stylesheet. Element order follows the schema.
/// </summary>
internal static class CreateReportInputBuilder
{
    internal const string InNs = "http://www.xoev.de/de/validator/framework/1/createreportinput";
    private static readonly Uri InputUri = new("urn:invoicelint:create-report-input");

    public static XdmNode Build(
        Processor processor,
        LoadedDocument doc,
        Scenario? scenario,
        IReadOnlyList<XmlSyntaxError>? xsdErrors,
        IReadOnlyList<RuleResource> xsdResources,
        IReadOnlyList<(RuleResource Resource, XdmNode Svrl)> schematron,
        string? processingError,
        DateTimeOffset timestamp)
    {
        var xml = new StringBuilder();
        using (var w = XmlWriter.Create(xml, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            w.WriteStartElement("in", "createReportInput", InNs);
            w.WriteAttributeString("xmlns", "s", null, ScenarioCatalog.ScenariosNamespace);
            w.WriteAttributeString("frameworkVersion", "1.0.0");

            w.WriteStartElement("engine", InNs);
            w.WriteElementString("name", InNs, "InvoiceLint");
            w.WriteEndElement();
            w.WriteElementString("timestamp", InNs, timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));

            w.WriteStartElement("documentIdentification", InNs);
            w.WriteStartElement("documentHash", InNs);
            w.WriteElementString("hashAlgorithm", InNs, "SHA-256");
            w.WriteElementString("hashValue", InNs, Convert.ToBase64String(SHA256.HashData(doc.Bytes)));
            w.WriteEndElement();
            w.WriteElementString("documentReference", InNs, "input");
            w.WriteEndElement();

            if (scenario is not null)
                w.WriteRaw(Serialize(processor, scenario.Element));

            w.WriteStartElement("validationResultsWellformedness", InNs);
            WriteErrors(w, doc.WellformednessErrors);
            w.WriteEndElement();

            if (xsdErrors is not null)
            {
                w.WriteStartElement("validationResultsXmlSchema", InNs);
                foreach (var resource in xsdResources)
                    WriteResource(w, resource);
                WriteErrors(w, xsdErrors);
                w.WriteEndElement();
            }

            foreach (var (resource, svrl) in schematron)
            {
                w.WriteStartElement("validationResultsSchematron", InNs);
                WriteResource(w, resource);
                w.WriteStartElement("results", InNs);
                w.WriteRaw(Serialize(processor, svrl));
                w.WriteEndElement();
                w.WriteEndElement();
            }

            if (processingError is not null)
            {
                w.WriteStartElement("processingError", InNs);
                w.WriteElementString("error", InNs, XmlText.Clean(processingError));
                w.WriteEndElement();
            }

            w.WriteEndElement();
        }

        var builder = processor.NewDocumentBuilder();
        builder.BaseUri = InputUri;
        return builder.Build(new StringReader(xml.ToString()));
    }

    private static void WriteResource(XmlWriter w, RuleResource resource)
    {
        w.WriteStartElement("s", "resource", ScenarioCatalog.ScenariosNamespace);
        w.WriteElementString("name", ScenarioCatalog.ScenariosNamespace, resource.Name);
        w.WriteElementString("location", ScenarioCatalog.ScenariosNamespace, resource.Location);
        w.WriteEndElement();
    }

    private static void WriteErrors(XmlWriter w, IEnumerable<XmlSyntaxError> errors)
    {
        foreach (var error in errors)
        {
            w.WriteStartElement("xmlSyntaxError", InNs);
            w.WriteElementString("message", InNs, XmlText.Clean(error.Message));
            w.WriteElementString("severityCode", InNs, error.Severity switch
            {
                XmlSeverity.Warning => "SEVERITY_WARNING",
                XmlSeverity.Error => "SEVERITY_ERROR",
                _ => "SEVERITY_FATAL_ERROR",
            });
            w.WriteElementString("rowNumber", InNs, error.Row.ToString(CultureInfo.InvariantCulture));
            w.WriteElementString("columnNumber", InNs, error.Column.ToString(CultureInfo.InvariantCulture));
            w.WriteEndElement();
        }
    }

    private static string Serialize(Processor processor, XdmNode node)
    {
        var text = new StringWriter();
        var serializer = processor.NewSerializer(text);
        serializer.SetOutputProperty(Serializer.OMIT_XML_DECLARATION, "yes");
        processor.WriteXdmValue(node, serializer);
        return text.ToString();
    }
}
