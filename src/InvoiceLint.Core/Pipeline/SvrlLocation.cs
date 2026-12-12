using System.Text.RegularExpressions;
using Saxon.Api;

namespace InvoiceLint.Pipeline;

/// <summary>
/// Resolves the SVRL <c>location</c> paths KoSIT's stylesheets write, such as
/// <c>/Q{urn:...Invoice-2}Invoice[1]/Q{urn:...}InvoiceLine[2]</c>, by walking the tree.
/// No XPath is compiled per finding.
/// </summary>
internal static partial class SvrlLocation
{
    /// <returns>The deepest element the path reaches (an attribute step resolves to its owner), or null.</returns>
    public static XdmNode? Resolve(XdmNode document, string location)
    {
        if (!location.StartsWith('/'))
            return null;

        XdmNode current = document;
        foreach (var step in Steps(location))
        {
            if (step.StartsWith('@'))
                break;
            var match = ElementStep().Match(step);
            if (!match.Success)
                break;
            var next = NthChild(current, match.Groups[1].Value, match.Groups[2].Value, int.Parse(match.Groups[3].Value));
            if (next is null)
                return null;
            current = next;
        }
        return ReferenceEquals(current, document) ? null : current;
    }

    private static XdmNode? NthChild(XdmNode parent, string ns, string localName, int position)
    {
        var seen = 0;
        using var children = parent.EnumerateAxis(XdmAxis.Child);
        while (children.MoveNext())
        {
            var child = children.Current;
            if (child.NodeKind == XdmNodeKind.Element && child.NodeName.LocalName == localName && child.NodeName.Uri == ns && ++seen == position)
                return child;
        }
        return null;
    }

    // Split on '/' outside Q{...} braces (namespace URIs contain '/').
    private static IEnumerable<string> Steps(string location)
    {
        var depth = 0;
        var start = 1;
        for (var i = 1; i <= location.Length; i++)
        {
            if (i == location.Length || (location[i] == '/' && depth == 0))
            {
                if (i > start)
                    yield return location[start..i];
                start = i + 1;
            }
            else if (location[i] == '{')
                depth++;
            else if (location[i] == '}')
                depth--;
        }
    }

    [GeneratedRegex(@"^Q\{([^}]*)\}([^\[\]{}]+)\[(\d+)\]$")]
    private static partial Regex ElementStep();
}
