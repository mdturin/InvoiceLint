// Races validators in a fresh process; SaxonCS's one-time static setup can only be raced cold.
// Exit code: the number of validations that wrongly rejected the (valid) invoice.
//
//   <invoice> [count]                  build `count` validators at once, validate with each in parallel
//   --staggered <invoice> <delayMs>    two validators: the second starts `delayMs` after the first,
//                                      while the first is still compiling its rules (#10)
using InvoiceLint;

if (args[0] == "--staggered")
{
    var invoice = File.ReadAllBytes(args[1]);
    var delay = int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
    var first = new InvoiceValidator();
    var second = new InvoiceValidator();
    var results = new ValidationResult[2];
    Parallel.Invoke(
        () => results[0] = first.Validate(invoice),
        () =>
        {
            Thread.Sleep(delay);
            results[1] = second.Validate(invoice);
        });
    return Report(results);
}

var file = File.ReadAllBytes(args[0]);
var count = args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 16;
var validators = new InvoiceValidator[count];
Parallel.For(0, count, i => validators[i] = new InvoiceValidator());
var all = new ValidationResult[count];
Parallel.For(0, count, i => all[i] = validators[i].Validate(file));
return Report(all);

static int Report(ValidationResult[] results)
{
    var rejected = 0;
    for (var i = 0; i < results.Length; i++)
    {
        if (results[i].IsAccepted)
            continue;
        rejected++;
        var hasAssessment = results[i].ReportXml.Contains("assessment>", StringComparison.Ordinal);
        Console.WriteLine($"validator {i}: [{string.Join(", ", results[i].Findings.Select(f => f.Code))}], report has assessment: {hasAssessment}");
    }
    return rejected;
}
