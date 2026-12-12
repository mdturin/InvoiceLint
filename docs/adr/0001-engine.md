# ADR 0001: Pure .NET validation engine (SaxonCS-HE + KoSIT XSLT)

- Status: accepted, 12 Dec 2026
- Deciders: Md. Mujahedul Azad (review), Claude (author)

## Context

XRechnung and EN 16931 invoices are checked in two steps: XML Schema, then Schematron
rules. KoSIT publishes the rules as precompiled **XSLT 2.0** stylesheets inside its
validator configuration (Apache-2.0). .NET's built-in `XslCompiledTransform` only runs
XSLT 1.0, which is why the only complete validator so far has been KoSIT's Java tool.

Options considered:

| Option | Summary | Verdict |
|---|---|---|
| A. Pure .NET | Run KoSIT's XSLT with SaxonCS-HE 13 (MPL-2.0) inside .NET; XSD through `System.Xml.Schema` | **Chosen** |
| B. Java sidecar | Put a .NET API in front of the KoSIT Java validator in daemon mode | Fallback; kept as CI parity oracle only |
| C. Hand-port | Rewrite ~200 business rules in C# | Rejected: easy to get compliance wrong |

## Spike (Task 0, 12 Dec 2026)

12 files: KoSIT test invoice `01.01a` in UBL and CII, plus 5 broken copies of each
(missing buyer reference, issue date, seller name, VAT total, payment means).
Compared with KoSIT validator 1.6.3 on Java 21.

| Check | Target | Result |
|---|---|---|
| Rule ids and verdicts identical | 12/12 | 10/10 XSD-valid files identical; the 2 XSD-invalid files see below |
| Compile all XSLT at startup | < 15 s | 2.0 s (4 stylesheets) |
| Warm validation, typical invoice, p95 | < 250 ms | 10.1 ms (p50 7.3 ms) |
| Peak working set | < 500 MB | 179 MB |

Findings that shape the design:

1. **KoSIT skips Schematron when the XSD step fails.** Its report then holds only the
   XSD messages. InvoiceLint does the same; that makes the two XSD-invalid spike files
   agree as well.
2. **XSD message wording differs.** KoSIT (Xerces) reports `cvc-complex-type.2.4.a: ...`;
   .NET reports `The element 'Invoice' ... has invalid child element ...`. Parity for the
   XSD step therefore compares the step's valid/invalid result, not the text (see ADR 0002).
3. **Schematron `fatal` maps to report level `error`, `information` stays `information`**,
   as KoSIT's report XSL does. Running that report XSL ourselves keeps this exact.
4. The XRechnung stylesheets read the document in global parameters, so each
   transformer needs `GlobalContextItem` set to the invoice.
5. The UBL schema set includes `UBL-xmldsig-core-schema-2.1.xsd`, which has a DOCTYPE.
   Rule-pack schemas load with DTD processing enabled and a resolver confined to the
   rule pack; **input invoices never allow DTDs**.

## Decision

Option A. KoSIT's Java validator runs only in CI as the reference oracle.

## Consequences

- One runtime (.NET 10), one process, no Java in production.
- InvoiceLint depends on SaxonCS-HE; its MPL-2.0 licence allows use from Apache-2.0 code.
- Fidelity rests on running KoSIT's own artefacts unchanged, checked by the parity gate.
