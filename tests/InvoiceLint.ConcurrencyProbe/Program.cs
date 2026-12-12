// Builds many validators at once in a fresh process, then validates a valid invoice with each.
// Exit code: the number of validators that wrongly rejected it.
using InvoiceLint;

var invoice = File.ReadAllBytes(args[0]);
var count = args.Length > 1 ? int.Parse(args[1]) : 16;
var validators = new InvoiceValidator[count];
Parallel.For(0, count, i => validators[i] = new InvoiceValidator());

var rejected = 0;
Parallel.For(0, count, i =>
{
    var result = validators[i].Validate(invoice);
    if (!result.IsAccepted)
    {
        Interlocked.Increment(ref rejected);
        Console.WriteLine($"validator {i}: {string.Join(", ", result.Findings.Select(f => f.Code))}");
    }
});
return rejected;
