using System.Collections.Concurrent;
using InvoiceLint.Rules;
using Saxon.Api;

namespace InvoiceLint.Pipeline;

/// <summary>
/// Compiles each rule-pack stylesheet once. A compiled <see cref="XsltExecutable"/> is
/// thread-safe; transformers loaded from it are not, so callers load one per run.
/// </summary>
internal sealed class CompiledRuleCache
{
    private readonly Processor _processor;
    private readonly RulePack _pack;
    private readonly ConcurrentDictionary<string, Lazy<XsltExecutable>> _executables = new();

    public CompiledRuleCache(Processor processor, RulePack pack)
    {
        _processor = processor;
        _pack = pack;
    }

    public XsltExecutable Get(string location) =>
        _executables.GetOrAdd(location, loc => new Lazy<XsltExecutable>(() => Compile(loc))).Value;

    public void WarmUp(IEnumerable<string> locations)
    {
        foreach (var location in locations.Distinct())
            Get(location);
    }

    private XsltExecutable Compile(string location) =>
        // XsltCompiler is not thread-safe, so each compilation gets its own.
        _processor.NewXsltCompiler().Compile(new Uri(Path.Combine(_pack.RootDirectory, location)));
}
