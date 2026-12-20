namespace InvoiceLint.Mcp.Tests;

internal static class Corpus
{
    private static readonly string Root = Path.Combine(RepoRoot(), "tests", "corpus");

    /// <summary>A valid KoSIT UBL invoice.</summary>
    public static string ValidUbl => File.ReadAllText(Path.Combine(Root, "kosit", "business-cases", "standard", "01.01a-INVOICE_ubl.xml"));

    /// <summary>The same invoice without a buyer reference, so BR-DE-15 fires.</summary>
    public static string NoBuyerReference => File.ReadAllText(Path.Combine(Root, "generated", "ubl-no-buyer-reference.xml"));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (InvoiceLint.slnx) not found.");
    }
}
