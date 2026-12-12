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
