using System.Text;
using System.Xml.Linq;

namespace InvoiceLint.Tests;

/// <summary>Builds test invoices by removing one element from a KoSIT sample.</summary>
internal static class TestInvoices
{
    public static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static byte[] UblSample() => File.ReadAllBytes(TestPaths.Corpus("business-cases/standard/01.01a-INVOICE_ubl.xml"));

    public static byte[] UblWithout(XName topLevelElement)
    {
        var doc = XDocument.Load(new MemoryStream(UblSample()), LoadOptions.PreserveWhitespace);
        doc.Root!.Element(topLevelElement)!.Remove();
        var buffer = new MemoryStream();
        doc.Save(buffer);
        return buffer.ToArray();
    }

    public static byte[] Utf8(string xml) => Encoding.UTF8.GetBytes(xml);
}
