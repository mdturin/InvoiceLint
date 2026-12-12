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
- SaxonCS-HE 13.1.0 is fully verifiable managed code (no `unsafe`, no P/Invoke), so an
  access violation points at the runtime (.NET 10.0.12 JIT or GC) rather than at InvoiceLint.
- Environment: Windows 11 (container), .NET SDK 10.0.401, runtime 10.0.12, x64.

**What we changed.** Findings no longer compile an XPath per message. `SvrlLocation`
walks the tree along KoSIT's `/Q{ns}name[n]` location paths instead. That takes the
crash site off the hot path, and it is faster.

**Still open.** The root cause is unknown. If you see an `AccessViolationException`,
please open an issue with the stack trace, OS and `dotnet --info`.
