# Repository agent instructions

Read [the feature lifecycle](Requirements/README.md), the
[planned backlog](Requirements/Planned/README.md), [ADR-001](Architecture/ADR-001-Project-Boundaries.md)
and [POL-01](Policies/POL-01-Strict-Dotnet-And-Aot.md) before implementation.
This repository contains an implemented parser, invocation API, source
generator and explicit and generated OptionPacks. Check the active feature
documents for supported behavior; shell adapters have explicit grammar and
replacement limitations, and NativeAOT coverage is limited as specified.

Use .NET 11/C# 15, with a source-generation-first declarative API and an
equivalent explicit model. Keep the Roslyn component build-time-only and
the runtime AOT-compatible. OptionPacks are a first-class typed composition
feature, separate from inherited/global option scope. Do not copy maz's
Azure, HTTP, renderer or configuration services into this library.

Resolve marked feature design blockers before implementing their behavior.
Promote only implemented requirements into active ownership, preserving IDs,
with focused behavioral tests, ledger entries, relevant ADRs and checks.
Do not treat planned documents, source traceability or a disposable runner
probe as product MSTest or Governance acceptance evidence. Record what
actually ran and what was blocked in the validation ledger.

Use native method-level MSTest metadata with combined requirement links:
`[TestProperty(Metadata.Requirement, "FEAT-01/FEAT-01-001 Title")]`
(`MGTEST006` and its code fix migrate separate feature/requirement pairs);
use `[TestProperty(Metadata.Feature, "FEAT-01")]` only for feature-only
ownership. Import `Mauve.Governance.Testing.MSTest` and MSTest explicitly. Feature/requirement
IDs must have active owners when tests implement them. Preserve assembly
parallelization and isolate invocation state. Do not add trivial placeholders
merely to replace the honest empty baseline.

Restore the pinned Tool from NuGet.org with `dotnet tool restore`, then run
`bash scripts/verify.sh`.

[llms.txt](../llms.txt) tells consumers' AI agents how the public API is meant
to be used. When a change alters intended usage, entry points or common
pitfalls, update its rules in the same change and run
`bash scripts/verify-docs.sh`. Keep its links on
`https://mauve.github.io/Mauve.Cli/latest/`; builds rewrite them per version.
Use locked restore normally; update central package versions/locks
intentionally. No global tool installation,
blanket analyzer suppressions or managed-file edits.

Paths in `.mauve-governance/manifest.json` belong to Governance. Put local
rules in unmanaged documents and configs, never the managed `.globalconfig`.
Record usage findings in [governance-feedback.md](governance-feedback.md),
including reproductions and verification limits. Do not modify the sibling
Governance checkout as part of parser work.

`scripts/verify-aot.sh` exercises generated and explicit parser APIs under
trimmed and NativeAOT publication. Linux x64 is verified; other RIDs remain
unverified until their native outputs are executed.
Hosted workflows remain opt-in; no protected/hosted run is currently claimed.
