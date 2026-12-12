using InvoiceLint.Mutator;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: InvoiceLint.Mutator <mutations.json> <kosit-corpus-root> <output-dir>");
    return 2;
}

var errors = CorpusMutator.Run(args[0], args[1], args[2]);
foreach (var error in errors)
    Console.Error.WriteLine(error);
Console.WriteLine($"{CorpusMutator.Load(args[0]).Count - errors.Count} files written to {args[2]}");
return errors.Count == 0 ? 0 : 1;
