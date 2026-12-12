# Known issues

## Rare AccessViolationException inside SaxonCS-HE (seen once, 12 Dec 2026)

**What happened.** During the first full BenchmarkDotNet run, the `Validate_Typical`
benchmark process crashed with `System.AccessViolationException` after about 800
validations. The stack ended in Saxon's XPath compiler
(`Saxon.Hej.sxpath.XPathEvaluator.createExpression` ← `XPathCompiler.EvaluateSingle`),
which InvoiceLint then called once per finding to find its line number.

**What we know.**

- It did not happen again in 4 more full benchmark runs, or in about 100,000 extra
  validations: 6 parallel processes, with and without forced GCs between runs.
- `SaxonCS-HE.dll` itself has no `unsafe` code and no P/Invoke. Two of its dependencies that load
  during validation (`Singulink.Numerics.BigDecimal`, `Singulink.Enums`) are marked unverifiable,
  so the cause could be in those libraries or in the runtime (.NET 10.0.12 JIT or GC). InvoiceLint
  itself has no unsafe code.
- Environment: Windows 11 (container), .NET SDK 10.0.401, runtime 10.0.12, x64.

**What we changed.** Findings no longer compile an XPath per message. `SvrlLocation`
walks the tree along KoSIT's `/Q{ns}name[n]` location paths instead. That takes the
crash site off the hot path, and it is faster.

**Still open.** The root cause is unknown. If you see an `AccessViolationException`,
please open an issue with the stack trace, OS and `dotnet --info`.

## SaxonCS one-time setup is not thread-safe (found and worked around 12 Dec 2026)

**What happened.** CLI tests running in parallel sometimes rejected a valid invoice with
`NO_SCENARIO`. When several `InvoiceValidator`s are built at the same moment in a fresh process,
SaxonCS-HE 13.1.0 can compile a scenario's XPath `match` expression wrongly. That validator then
rejects every invoice of that scenario for as long as it lives.

**What we know.** It is reproducible with SaxonCS alone: 16 new `Processor`s compiling and
evaluating the same XPath in parallel return a wrong result in about half of all cold processes,
and only in the first round. After one complete compile and evaluate in the process, 1,920
further parallel checks were all correct.

**What we changed.** `InvoiceValidator` construction is serialized with a process-wide lock,
and the first validator in a process evaluates every scenario match once, which completes
Saxon's setup before any parallel use. The cold-process test
`ValidatorsBuiltInParallelInAColdProcess_AllAcceptAValidInvoice` failed before the fix and
passes after it. Validating in parallel, with one shared validator or with many, was never
affected.

Whether this is related to the access violation above is unknown.
