using InvoiceLint.Mutator;

namespace InvoiceLint.Tests.Corpus;

public class MutationsTests
{
    private static string MutationsFile => Path.Combine(TestPaths.RepoRoot, "tests", "corpus", "mutations.json");
    private static string KositRoot => Path.Combine(TestPaths.RepoRoot, "tests", "corpus", "kosit");
    private static string GeneratedDir => Path.Combine(TestPaths.RepoRoot, "tests", "corpus", "generated");

    [Fact]
    public void Mutations_AllXPathsMatch()
    {
        var output = Directory.CreateTempSubdirectory("invoicelint-mut-").FullName;

        var errors = CorpusMutator.Run(MutationsFile, KositRoot, output);

        Assert.Empty(errors);
    }

    [Fact]
    public void Mutations_AtLeast40()
    {
        Assert.True(CorpusMutator.Load(MutationsFile).Count >= 40);
    }

    [Fact]
    public void Generated_UpToDate()
    {
        var output = Directory.CreateTempSubdirectory("invoicelint-mut-").FullName;
        CorpusMutator.Run(MutationsFile, KositRoot, output);

        var expected = Directory.GetFiles(output).Select(Path.GetFileName).Order().ToArray();
        var committed = Directory.GetFiles(GeneratedDir, "*.xml").Select(Path.GetFileName).Order().ToArray();

        Assert.Equal(expected, committed);
        Assert.All(expected, name => Assert.True(
            File.ReadAllBytes(Path.Combine(output, name!)).SequenceEqual(File.ReadAllBytes(Path.Combine(GeneratedDir, name!))),
            $"{name} is stale; run tools/InvoiceLint.Mutator"));
    }
}
