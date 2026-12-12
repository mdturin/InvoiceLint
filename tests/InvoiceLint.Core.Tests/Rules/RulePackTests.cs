using InvoiceLint.Rules;

namespace InvoiceLint.Tests.Rules;

public class RulePackTests
{
    [Fact]
    public void LoadDefault_ExtractsScenariosFile()
    {
        var pack = RulePack.LoadDefault();

        Assert.True(File.Exists(Path.Combine(pack.RootDirectory, "scenarios.xml")));
    }

    [Fact]
    public void LoadDefault_ReportsVersion()
    {
        Assert.Equal("xrechnung-3.0.2-2026-08-31", RulePack.LoadDefault().Version);
    }

    [Fact]
    public void LoadDefault_TwiceInParallel_ReturnsSameDirectory()
    {
        var dirs = new string[8];

        Parallel.For(0, dirs.Length, i => dirs[i] = RulePack.LoadDefault().RootDirectory);

        Assert.Single(dirs.Distinct());
    }

    [Fact]
    public void FromDirectory_MissingScenarios_Throws()
    {
        var empty = Directory.CreateTempSubdirectory("invoicelint-empty-").FullName;

        Assert.Throws<InvalidOperationException>(() => RulePack.FromDirectory(empty));
    }
}

public class RulePackCacheTests
{
    // Finding 3: the cache must be per user and must repair itself.
    [Fact]
    public void DefaultCacheRoot_IsUnderTheUsersLocalApplicationData()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.StartsWith(local, RulePack.DefaultCacheRoot);
    }

    [Fact]
    public void ExtractTo_FileDeletedFromCache_IsRestored()
    {
        var root = Directory.CreateTempSubdirectory("invoicelint-cache-").FullName;
        var pack = RulePack.ExtractTo(RulePack.EmbeddedZip(), root);
        var file = Path.Combine(pack.RootDirectory, "resources", "default-report.xsl");
        File.Delete(file);

        RulePack.ExtractTo(RulePack.EmbeddedZip(), root);

        Assert.True(File.Exists(file));
    }

    [Fact]
    public void ExtractTo_FileTruncatedInCache_IsRestored()
    {
        var root = Directory.CreateTempSubdirectory("invoicelint-cache-").FullName;
        var pack = RulePack.ExtractTo(RulePack.EmbeddedZip(), root);
        var file = Path.Combine(pack.RootDirectory, "scenarios.xml");
        var length = new FileInfo(file).Length;
        File.WriteAllText(file, "<x/>");

        RulePack.ExtractTo(RulePack.EmbeddedZip(), root);

        Assert.Equal(length, new FileInfo(file).Length);
    }
}
