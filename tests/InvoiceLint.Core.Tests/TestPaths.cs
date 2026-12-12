namespace InvoiceLint.Tests;

internal static class TestPaths
{
    public static string RepoRoot { get; } = FindRepoRoot();

    public static string Corpus(string relative) =>
        Path.Combine(RepoRoot, "tests", "corpus", "kosit", relative.Replace('/', Path.DirectorySeparatorChar));

    public static string Fixture(string relative) =>
        Path.Combine(RepoRoot, "tests", "InvoiceLint.Core.Tests", "fixtures", relative);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "InvoiceLint.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (InvoiceLint.slnx) not found.");
    }
}
