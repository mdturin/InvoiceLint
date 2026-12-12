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

    public XsltExecutable Get(string location)
    {
        var compiled = _executables.GetOrAdd(location, loc => new Lazy<XsltExecutable>(() => Compile(loc)));
        try
        {
            return compiled.Value;
        }
        catch
        {
            // Do not cache a failure: a file restored later (or a transient I/O error) should work.
            _executables.TryRemove(new KeyValuePair<string, Lazy<XsltExecutable>>(location, compiled));
            throw;
        }
    }

    public void WarmUp(IEnumerable<string> locations)
    {
        foreach (var location in locations.Distinct())
            Get(location);
    }

    private XsltExecutable Compile(string location)
    {
        // XsltCompiler is not thread-safe, so each compilation gets its own. Errors are collected
        // instead of going to Saxon's default reporter, which writes to the console.
        var errors = new List<string>();
        var compiler = _processor.NewXsltCompiler();
        compiler.ErrorReporter = error =>
        {
            if (!error.IsWarning)
                errors.Add(error.Message);
        };
        try
        {
            return compiler.Compile(new Uri(Path.Combine(_pack.RootDirectory, location)));
        }
        catch (Exception ex) when (ex is SaxonApiException or IOException)
        {
            var detail = errors.Count > 0 ? string.Join("; ", errors) : ex.Message;
            throw new RuleProcessingException($"Cannot compile rule stylesheet {location}: {detail}", ex);
        }
    }
}
