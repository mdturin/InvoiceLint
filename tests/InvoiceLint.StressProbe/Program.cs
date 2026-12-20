// Stress runs for the rare AccessViolationException inside SaxonCS (#8). An access violation ends
// the process, so a driver runs workers as child processes and counts how they exit.
//
//   run <processes> <minutes> <threads> <mode> <corpusDir> <outDir>
//       starts the workers, waits, prints one line per worker and a summary; exit code = crashed workers.
//       Set DOTNET_* variables (GC, JIT) on the driver; the workers inherit them. Crash dumps go to outDir.
//   worker <minutes> <threads> <mode> <corpusDir>
//       one process: `threads` threads until the time is up. Exit code 0, or 3 if a result changed.
//
// Modes:
//   validate  one shared InvoiceValidator validates the corpus files in turn
//   xpath     compiles and evaluates an XPath per element of each file, as findings once did
//             (the path of the 12 Dec 2026 crash: XPathCompiler.EvaluateSingle). Each thread has its
//             own Processor, replaced every ProcessorLifetime files: SaxonCS-HE 13.1.0 keeps about 1 KB
//             per XPath compilation for the Processor's lifetime (see docs/known-issues.md).
//   both      half the threads each
using System.Diagnostics;
using System.Globalization;
using InvoiceLint;
using Saxon.Api;

return args[0] switch
{
    "run" => Run(int.Parse(args[1], CultureInfo.InvariantCulture), int.Parse(args[2], CultureInfo.InvariantCulture),
        int.Parse(args[3], CultureInfo.InvariantCulture), args[4], args[5], args[6]),
    "worker" => Worker(int.Parse(args[1], CultureInfo.InvariantCulture), int.Parse(args[2], CultureInfo.InvariantCulture), args[3], args[4]),
    _ => throw new ArgumentException($"unknown command {args[0]}"),
};

static int Run(int processes, int minutes, int threads, string mode, string corpus, string outDir)
{
    Directory.CreateDirectory(outDir);
    var self = Environment.ProcessPath!;
    var workers = Enumerable.Range(0, processes).Select(i =>
    {
        var info = new ProcessStartInfo(self, ["worker", minutes.ToString(CultureInfo.InvariantCulture), threads.ToString(CultureInfo.InvariantCulture), mode, corpus])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment["DOTNET_DbgEnableMiniDump"] = "1";
        info.Environment["DOTNET_DbgMiniDumpType"] = "2"; // with heap
        info.Environment["DOTNET_DbgMiniDumpName"] = Path.Combine(outDir, "crash-%p.dmp");
        var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        return (Index: i, Process: process, Stdout: stdout, Stderr: stderr);
    }).ToList();

    var crashed = 0;
    long operations = 0;
    foreach (var (index, process, stdout, stderr) in workers)
    {
        process.WaitForExit();
        var output = stdout.Result.Trim();
        var error = stderr.Result;
        if (process.ExitCode != 0)
            crashed++;
        if (long.TryParse(output.Split(' ').LastOrDefault(), CultureInfo.InvariantCulture, out var count))
            operations += count;
        File.WriteAllText(Path.Combine(outDir, $"worker-{index}-{process.Id}.log"), $"exit {process.ExitCode}\n{output}\n{error}");
        var firstError = error.Split('\n').FirstOrDefault(l => l.Length > 0) ?? "";
        Console.WriteLine($"worker {index} pid {process.Id}: exit {process.ExitCode} {output} {firstError}".TrimEnd());
    }
    Console.WriteLine($"summary: mode {mode}, {processes} x {threads} threads, {minutes} min, {operations} operations, {crashed} crashed");
    return crashed;
}

static int Worker(int minutes, int threads, string mode, string corpus)
{
    // About 85,000 XPath compilations, so about 85 MB kept by one Processor's type cache.
    const int ProcessorLifetime = 500;
    var files = Directory.GetFiles(corpus, "*.xml").Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToArray();
    var validator = new InvoiceValidator();
    var expected = new (bool, int)?[files.Length];
    var deadline = DateTime.UtcNow.AddMinutes(minutes);
    long operations = 0;
    var changed = 0;

    var workers = Enumerable.Range(0, threads).Select(t => new Thread(() =>
    {
        var useXPath = mode == "xpath" || (mode == "both" && t % 2 == 1);
        Processor processor = null!;
        (XdmNode Document, List<string> Paths)[] documents = [];
        for (var i = t; DateTime.UtcNow < deadline; i++)
        {
            var n = i % files.Length;
            if (useXPath)
            {
                if ((i - t) % ProcessorLifetime == 0)
                {
                    processor = new Processor(false);
                    var builder = processor.NewDocumentBuilder();
                    documents = files.Select(bytes => Paths(builder.Build(new MemoryStream(bytes)))).ToArray();
                }
                var (document, paths) = documents[n];
                foreach (var path in paths)
                    processor.NewXPathCompiler().EvaluateSingle(path, document);
            }
            else
            {
                var result = validator.Validate(files[n]);
                var outcome = (result.IsAccepted, result.Findings.Count);
                lock (expected)
                {
                    expected[n] ??= outcome;
                    if (expected[n] != outcome)
                        changed++;
                }
            }
            Interlocked.Increment(ref operations);
        }
    }, 16 * 1024 * 1024)).ToList();
    workers.ForEach(w => w.Start());
    workers.ForEach(w => w.Join());

    Console.WriteLine($"{changed} changed results, operations {operations}");
    return changed == 0 ? 0 : 3;
}

// One /Q{ns}name[n] path per element, as KoSIT's SVRL locations are written.
static (XdmNode Document, List<string> Paths) Paths(XdmNode document)
{
    var paths = new List<string>();
    void Walk(XdmNode node, string prefix)
    {
        var positions = new Dictionary<QName, int>();
        using var children = node.EnumerateAxis(XdmAxis.Child);
        while (children.MoveNext())
        {
            if (children.Current is not XdmNode child || child.NodeKind != XdmNodeKind.Element)
                continue;
            var position = positions[child.NodeName] = positions.GetValueOrDefault(child.NodeName) + 1;
            var path = $"{prefix}/Q{{{child.NodeName.Uri}}}{child.NodeName.LocalName}[{position}]";
            paths.Add(path);
            Walk(child, path);
        }
    }
    Walk(document, "");
    return (document, paths);
}
