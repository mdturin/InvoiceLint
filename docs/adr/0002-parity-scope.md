# ADR 0002: What the parity gate compares

- Status: accepted, 12 Dec 2026

## Context

InvoiceLint claims to give the same answers as the KoSIT validator, the reference
implementation for XRechnung. CI checks that claim on every push by running KoSIT
validator 1.6.3 (Java) and InvoiceLint over the same corpus and comparing the reports.

The two engines cannot be identical everywhere:

- **XML Schema messages.** KoSIT uses Xerces (`cvc-complex-type.2.4.a: Invalid content ...`).
  InvoiceLint uses `System.Xml.Schema` (`The element 'Invoice' ... has invalid child element ...`).
  Same error, different words and codes.
- **Report metadata** such as engine name, timestamp and message ids is expected to differ.

## Decision

For every corpus file, these must be equal:

1. **Verdict:** `rep:assessment/rep:accept` present or not.
2. **Scenario:** the matched scenario name, or no scenario.
3. **XSD step result:** the `valid` attribute of the `val-xsd` step (not its messages).
4. **Schematron messages:** the *set* of `(code, level)` pairs across all `val-sch.*` steps.
   Levels are compared as written in the report, before custom levels, as KoSIT writes them.

Any difference fails CI. A known, accepted difference can only be listed in
`tests/parity-allowlist.json` with a file, a reason and an issue link. The list starts empty.

## Corpus

- The KoSIT XRechnung test suite (86 invoices, vendored at a pinned commit): valid
  invoices in all scenarios, UBL and CII.
- A generated negative corpus (`tests/corpus/generated`, 49 files from
  `tests/corpus/mutations.json`): one edit to a valid invoice per file (an edit often breaks several rules), plus 3 files that
  match no scenario.
  CI also checks that the KoSIT reports for it contain at least 30 distinct error codes.

## Consequences

- "100% parity" in the README means: same verdict, scenario, schema validity and rule
  findings as KoSIT on every corpus file.
- XSD messages are worded by .NET. They are shown as code `XSD`, with line and column.
