using System.Text;
using System.Text.Json;
using System.Xml;

namespace InvoiceLint.Mutator;

/// <summary>One edit to a KoSIT sample that should break one rule (or make no scenario match).</summary>
/// <param name="Id">Output file name without extension.</param>
/// <param name="Source">Sample path relative to the vendored test suite root.</param>
/// <param name="XPath">XPath 1.0 with the prefixes ubl, cbc, cac, rsm, ram, udt; it must match at least one node (the first is edited).</param>
/// <param name="Action"><c>remove</c>, <c>set</c> (text or attribute value) or <c>rename</c> (element local name).</param>
/// <param name="Value">New value for <c>set</c> and <c>rename</c>.</param>
/// <param name="Intent">What the edit is meant to break; for humans only, the parity oracle decides the expected rules.</param>
public sealed record Mutation(string Id, string Source, string XPath, string Action, string? Value, string Intent);

public static class CorpusMutator
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static readonly Dictionary<string, string> Namespaces = new()
    {
        ["ubl"] = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2",
        ["cbc"] = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2",
        ["cac"] = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2",
        ["rsm"] = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100",
        ["ram"] = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100",
        ["udt"] = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100",
    };

    public static IReadOnlyList<Mutation> Load(string mutationsFile) =>
        JsonSerializer.Deserialize<List<Mutation>>(File.ReadAllText(mutationsFile), Json)
            ?? throw new InvalidOperationException($"{mutationsFile} is empty.");

    /// <summary>Writes <c>&lt;id&gt;.xml</c> for every mutation into <paramref name="outputDir"/>; returns the problems found.</summary>
    public static IReadOnlyList<string> Run(string mutationsFile, string corpusRoot, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var errors = new List<string>();
        foreach (var mutation in Load(mutationsFile))
        {
            try
            {
                var doc = LoadDocument(Path.Combine(corpusRoot, mutation.Source));
                Apply(doc, mutation);
                Save(doc, Path.Combine(outputDir, mutation.Id + ".xml"));
            }
            catch (Exception ex) when (ex is InvalidOperationException or XmlException or IOException or System.Xml.XPath.XPathException)
            {
                errors.Add($"{mutation.Id}: {ex.Message}");
            }
        }
        return errors;
    }

    private static XmlDocument LoadDocument(string path)
    {
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        doc.Load(reader);
        return doc;
    }

    private static void Apply(XmlDocument doc, Mutation mutation)
    {
        var ns = new XmlNamespaceManager(doc.NameTable);
        foreach (var (prefix, uri) in Namespaces)
            ns.AddNamespace(prefix, uri);
        var node = doc.SelectSingleNode(mutation.XPath, ns)
            ?? throw new InvalidOperationException($"XPath matched nothing: {mutation.XPath}");

        switch (mutation.Action)
        {
            case "remove" when node is XmlAttribute attribute:
                attribute.OwnerElement!.Attributes.Remove(attribute);
                break;
            case "remove":
                node.ParentNode!.RemoveChild(node);
                break;
            case "set" when node is XmlAttribute attribute:
                attribute.Value = Required(mutation);
                break;
            case "set":
                node.InnerText = Required(mutation);
                break;
            case "rename" when node is XmlElement element:
                Rename(element, Required(mutation));
                break;
            default:
                throw new InvalidOperationException($"Unknown action '{mutation.Action}' for {node.NodeType}.");
        }
    }

    private static void Rename(XmlElement element, string localName)
    {
        var renamed = element.OwnerDocument.CreateElement(element.Prefix, localName, element.NamespaceURI);
        while (element.Attributes.Count > 0)
            renamed.Attributes.Append(element.Attributes[0]);
        while (element.HasChildNodes)
            renamed.AppendChild(element.FirstChild!);
        element.ParentNode!.ReplaceChild(renamed, element);
    }

    private static string Required(Mutation m) =>
        m.Value ?? throw new InvalidOperationException($"Action '{m.Action}' needs a value.");

    // Deterministic bytes on every OS: UTF-8 without BOM, LF line endings.
    private static void Save(XmlDocument doc, string path)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
        };
        using var writer = XmlWriter.Create(path, settings);
        doc.Save(writer);
    }
}
