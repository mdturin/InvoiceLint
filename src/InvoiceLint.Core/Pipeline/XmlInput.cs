using System.Xml;
using Saxon.Api;

namespace InvoiceLint.Pipeline;

internal sealed class LoadedDocument
{
    public required byte[] Bytes { get; init; }

    /// <summary>The parsed document with line numbers; null when the input is not well-formed.</summary>
    public XdmNode? Node { get; init; }

    public required IReadOnlyList<XmlSyntaxError> WellformednessErrors { get; init; }

    /// <summary>True when elements nest deeper than <see cref="XmlInput.MaxDepth"/>; nothing else was checked.</summary>
    public bool TooDeep { get; init; }
}

internal static class XmlInput
{
    /// <summary>Real invoices nest fewer than 20 levels; far deeper input is only a CPU cost.</summary>
    public const int MaxDepth = 256;

    private static readonly Uri InputUri = new("urn:invoicelint:input");

    // Input invoices never get a DTD: that rules out XXE and entity-expansion attacks.
    private static readonly XmlReaderSettings SafeSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        CloseInput = true,
    };

    public static LoadedDocument Load(byte[] bytes, Processor processor)
    {
        var (error, tooDeep) = CheckWellFormed(bytes);
        if (tooDeep)
            return new LoadedDocument { Bytes = bytes, WellformednessErrors = [], TooDeep = true };
        if (error is not null)
            return new LoadedDocument { Bytes = bytes, WellformednessErrors = [error] };

        // Safe to hand to Saxon now: the bytes are well-formed and contain no DOCTYPE.
        var builder = processor.NewDocumentBuilder();
        builder.LineNumbering = true;
        builder.BaseUri = InputUri;
        var node = builder.Build(new MemoryStream(bytes, writable: false));
        return new LoadedDocument { Bytes = bytes, Node = node, WellformednessErrors = [] };
    }

    private static (XmlSyntaxError? Error, bool TooDeep) CheckWellFormed(byte[] bytes)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes, writable: false), SafeSettings);
            while (reader.Read())
            {
                if (reader.Depth > MaxDepth)
                    return (null, true);
            }
            return (null, false);
        }
        catch (XmlException ex)
        {
            return (new XmlSyntaxError(ex.Message, XmlSeverity.FatalError, Position(ex.LineNumber), Position(ex.LinePosition)), false);
        }
    }

    private static int Position(int value) => value > 0 ? value : -1;
}
