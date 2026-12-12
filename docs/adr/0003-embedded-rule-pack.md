# ADR 0003: Ship the KoSIT rule pack inside the assembly

- Status: accepted, 12 Dec 2026

## Context

InvoiceLint runs KoSIT's XRechnung validator configuration: `scenarios.xml`, the UBL and
CII XML Schemas, the Schematron rules compiled to XSLT, and the report stylesheets. Users
need the exact same rules everywhere, including on servers with no internet access, and a
result must always say which rules produced it.

## Decision

- The release zip (`rules/xrechnung-3.0.2-validator-configuration-2026-08-31.zip`, Apache-2.0)
  is an embedded resource in `InvoiceLint.Core.dll`.
- On first use, `RulePack.LoadDefault()` checks the zip's SHA-256 against a pinned value and
  extracts it to a per-user folder: `%LOCALAPPDATA%\InvoiceLint\rules\<sha256>` on Windows,
  `~/.local/share/InvoiceLint/rules/<sha256>` on Linux. Never a folder shared between users,
  so nobody else can plant changed rules. It extracts to a staging folder and renames it, so
  parallel processes never see a half-written pack.
- Every process start checks that each file of the zip exists there with the right size and
  re-extracts otherwise, because temp and storage cleaners delete rarely-read files.
- Every `ValidationResult` carries `RulePackVersion` (`xrechnung-3.0.2-2026-08-31`).
- `RulePack.FromDirectory(path)` lets advanced users run another KoSIT configuration.
- `scripts/update-rules.sh <tag>` moves to a new KoSIT release. A new rule pack means a new
  package version, after the parity suite passes against the new KoSIT reports.

## Alternatives considered

- **Download the rules at runtime.** Rejected: breaks offline use, adds a network failure
  mode, and two machines could validate with different rules.
- **Ship the extracted files as package content.** Rejected: hundreds of files in every
  consuming project's output, and paths differ between `dotnet run`, publish and tests.
- **Ask users to point at their own copy.** Kept as the `FromDirectory` option, not the default.

## Consequences

- The zip adds about 0.5 MB to the assembly. That is acceptable.
- Rules change only with a package update, which makes results reproducible and auditable.
- The cache folder is shared by every process of the same user and rule version.
