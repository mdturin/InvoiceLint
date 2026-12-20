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

**Stress runs (20 Dec 2026, #8).** `tests/InvoiceLint.StressProbe` runs worker processes for a
set time and counts how they exit; an access violation ends a worker, and the runtime writes a
crash dump next to the log. Two one-hour runs on Windows 11, x64, 20 logical CPUs, runtime
10.0.12, each with 4 processes of 2 threads, at the same time:

| Run | What it does | Work done | Crashes | Changed results |
|---|---|---|---|---|
| `xpath` | The 12 Dec crash path: a new `XPathCompiler` and `EvaluateSingle` for each element of each KoSIT invoice (171 elements on average) | 277,972 invoices, about 48 million XPath compilations | 0 | n/a |
| `validate`, `DOTNET_GCgen0size=0x100000` | One shared validator per process; a 1 MB gen0 forces a GC every few validations | 1,393,114 validations | 0 | 0 |

"Changed results" counts a validation whose verdict or number of findings differs from the
first validation of the same file in that process.

The same probe then ran for one hour on GitHub's Linux runner (Ubuntu 26.04, x64, 4 CPUs,
runtime 10.0.16) in `both` mode: 4 processes, each with one validating thread and one `xpath`
thread. 557,832 operations, 0 crashes, 0 changed results. A first Linux run on the same day was
killed after 33 minutes, out of memory: the `xpath` mode then kept one Saxon `Processor` per
process, and Saxon keeps about 1 KB for every XPath it compiles (see the next section). The probe
now gives each thread its own `Processor` and replaces it every 500 invoices.

**The unverifiable dependencies.** Their IL calls `Unsafe` in four places, and none of them can
read outside an object on this runtime:

- `Singulink.Enums`: `Unsafe.BitCast`, which throws if the two sizes differ, and
  `Unsafe.As` from `ImmutableArray<TEnum>` to `ImmutableArray<TUnderlying>`, which the runtime
  allows for enums.
- `Singulink.Numerics.BigDecimal`: `Unsafe.As<decimal, DecimalData>`. Both are
  `int, uint, ulong` in .NET 10.
- `Singulink.Numerics.BigIntegerExtensions`: `Unsafe.As<uint[]>` on the value of
  `BigInteger._bits`, read through reflection. In runtime 10.0.12 that field is still a
  `uint[]`, and the code runs only for numbers larger than `UInt128`.

A runtime that changes `BigInteger`'s private fields would break the last one, so it is worth
checking again after a major .NET update.

**Still open.** The crash did not come back, and the dependencies show no likely cause, so the
best guess is a runtime (JIT or GC) issue in 10.0.12 on that machine. That cannot be reported
upstream without a reproduction. The manual workflow `.github/workflows/stress.yml` runs the
probe on GitHub's Linux runner again whenever needed. If you see an
`AccessViolationException`, please open an issue with the stack trace, OS and `dotnet --info`,
and the crash dump if you have one (`DOTNET_DbgEnableMiniDump=1`).

## SaxonCS keeps memory for every absolute XPath it compiles (found 20 Dec 2026, #8)

**What happened.** The first Linux stress run (above) was killed after 33 minutes. Its `xpath`
workers grew by about 2.5 GB a minute; on Windows one grew from 1.5 to 9.3 GB in 3.5 minutes.

**What we know.** In SaxonCS-HE 13.1.0 (the latest on NuGet), each compilation of an XPath that
starts with `/` adds 4 entries to the `Processor`'s type cache (`Configuration.typeHierarchy`).
Their keys pair `node()` with a new `(jnode(...)|document-node())` choice type each time, and
that type does not compare equal to the one from the previous compilation, so the cache never
finds an old entry. About 1 KB stays for every compilation for as long as the `Processor` lives:
100,000 compilations keep about 97 MB. A new `XPathCompiler` per expression, one shared
compiler, and `Compile` plus `Load` all grow the same way. Relative paths (`a/b`) and
expressions such as `1 + 1` do not grow, and nor does compiling once and evaluating many times.

**InvoiceLint is not affected.** Each `InvoiceValidator` has its own `Processor`, so the cache
goes away with the validator, and it compiles its few XPaths once, when it is built. Validation
itself compiles none (see `SvrlLocation` above). A validating worker stayed between 200 and
330 MB over 49,225 validations.

**If you use SaxonCS yourself:** compile an XPath once and reuse the `XPathExecutable`, or
replace the `Processor` from time to time if you must compile many different absolute paths.

**Upstream.** Reported to Saxonica on 21 Dec 2026 with a minimal reproduction:
[Saxon bug #7375](https://saxonica.plan.io/issues/7375).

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

## Report without a verdict when validators start in a race (found and fixed 19 Dec 2026, #10)

**What happened.** A CLI test for a ZUGFeRD PDF sometimes failed: a valid CII invoice was
rejected with only an information finding. The KoSIT report had every validation step, all
valid, but no `rep:assessment` and no HTML part. The `acceptMatch` found nothing, so the invoice
was rejected silently. The same happens with plain XML and with UBL: it has nothing to do with PDF
or CII.

**What we know.** It needs a cold process and two validators. If the second one starts its first
validation 100 to 400 ms after the first one, while the first is still compiling its rules,
about 30 to 70 % of cold processes fail (24 of 60 in the probe). If the first validation is
already done, or the two start together, it did not happen. Measured: UBL then UBL at 200 ms,
7 of 10 processes; UBL then CII at 100 or 200 ms, 10 of 40; over all mixes, 24 of 60. The missing part comes from one
`xsl:apply-templates ... mode="assessment"` on a document node in `default-report.xsl`, which
relies on Saxon's built-in template rules. It is the same family as the scenario-match race
above: SaxonCS's one-time static setup is not thread-safe.

**A second form, found on Linux CI the same day.** When 16 or 32 validators run their first
validation at the same moment in a cold process, a Schematron stylesheet can compile or run
wrongly: valid invoices got BR-06 / BR-08 errors, or `PROCESSING_ERROR` with "required item type
… element(Q{…}report), but the supplied expression … delivers items of type element(Q{…}report)"
(the same type on both sides). Measured in a Linux container with 4 CPUs: 3 of 40 cold processes
on the old code (16 validators), 1 of 30 with only the report warmed up (32 validators).

**What we changed.**

- The first validator in a process now validates, under the construction lock, a tiny
  non-invoice (`<setup/>`) and a sample UBL and CII invoice (the KoSIT 01.01a cases, embedded in
  the assembly). That runs the scenario matches, schema, Schematron and report steps of both
  syntaxes once before anything runs in parallel. Results: the staggered probe 0 of 30 on
  Windows (UBL and CII, 100–300 ms); 32 parallel validators 0 of 90 on Linux and 0 of 10 on
  Windows. (Warming only the report, a first attempt, already gave 0 of 60 on the staggered
  probe but still 1 of 30 with 32 parallel validators.)
- Cost, measured on one Windows machine: the first validator takes about 2.5 s to build instead
  of 0.2 s, and its first UBL or CII validation then takes about 20 ms instead of 1.4 s. An app
  that validates only one syntax pays about 1 s more at startup; later validators are unaffected.
- If that setup cannot run (a custom rule pack without `default-report.xsl`, say), the
  constructor still succeeds, as before, and does only the scenario-match part; the next validator
  tries again, and validating reports the broken pack as `PROCESSING_ERROR`.
- A report without `rep:assessment` now gives a `PROCESSING_ERROR` finding, so this kind of
  failure can never again be a silent reject.
- Tests: `SecondValidatorStartingWhileTheFirstCompiles_AcceptsAValidInvoice` runs
  `InvoiceLint.ConcurrencyProbe --staggered` in six cold processes (it failed before the fix),
  and `Validate_ReportWithoutAssessment_RejectedWithProcessingError` covers the new finding.

