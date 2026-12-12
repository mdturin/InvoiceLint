using System.Text;
using System.Xml;

namespace InvoiceLint.Pipeline;

internal static class XmlText
{
    /// <summary>
    /// Replaces characters XML 1.0 cannot hold (parser messages echo the offending character,
    /// e.g. a form feed) with U+FFFD, so the text can be written into an XML document.
    /// </summary>
    public static string Clean(string text)
    {
        if (text.All(XmlConvert.IsXmlChar))
            return text;
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                clean.Append(c).Append(text[++i]);
            }
            else
            {
                clean.Append(XmlConvert.IsXmlChar(c) ? c : '�');
            }
        }
        return clean.ToString();
    }
}
