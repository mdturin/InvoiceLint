using System.Collections.Concurrent;
using System.Xml;
using System.Xml.Schema;
using InvoiceLint.Rules;

namespace InvoiceLint.Pipeline;

/// <summary>Validates documents against the rule pack's XML Schemas. Compiled schema sets are cached and shared.</summary>
internal sealed class XmlSchemaStep
{
    private readonly RulePack _pack;
    private readonly ConcurrentDictionary<string, Lazy<XmlSchemaSet>> _sets = new();

    public XmlSchemaStep(RulePack pack) => _pack = pack;

    public IReadOnlyList<XmlSyntaxError> Validate(byte[] bytes, IReadOnlyList<RuleResource> schemas)
    {
        var key = string.Join("|", schemas.Select(s => s.Location));
        var set = _sets.GetOrAdd(key, _ => new Lazy<XmlSchemaSet>(() => Compile(schemas))).Value;

        var errors = new List<XmlSyntaxError>();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            ValidationType = ValidationType.Schema,
            Schemas = set,
        };
        settings.ValidationEventHandler += (_, e) => errors.Add(new XmlSyntaxError(
            e.Message,
            e.Severity == XmlSeverityType.Warning ? XmlSeverity.Warning : XmlSeverity.Error,
            e.Exception?.LineNumber > 0 ? e.Exception.LineNumber : -1,
            e.Exception?.LinePosition > 0 ? e.Exception.LinePosition : -1));

        using var reader = XmlReader.Create(new MemoryStream(bytes, writable: false), settings);
        while (reader.Read())
        {
        }
        return errors;
    }

    private XmlSchemaSet Compile(IReadOnlyList<RuleResource> schemas)
    {
        var resolver = new RulePackResolver(_pack.RootDirectory);
        var set = new XmlSchemaSet { XmlResolver = resolver };
        // Rule-pack schemas are trusted files; some (UBL xmldsig) carry a DOCTYPE.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = resolver };
        foreach (var schema in schemas)
        {
            using var reader = XmlReader.Create(Path.Combine(_pack.RootDirectory, schema.Location), settings);
            set.Add(null, reader);
        }
        set.Compile();
        return set;
    }

    /// <summary>Resolves schema imports and includes only to files inside the rule pack.</summary>
    private sealed class RulePackResolver(string root) : XmlUrlResolver
    {
        private readonly string _root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            if (!absoluteUri.IsFile || !Path.GetFullPath(absoluteUri.LocalPath).StartsWith(_root, StringComparison.OrdinalIgnoreCase))
                throw new XmlException($"Refusing to resolve '{absoluteUri}' outside the rule pack.");
            return base.GetEntity(absoluteUri, role, ofObjectToReturn);
        }
    }
}
