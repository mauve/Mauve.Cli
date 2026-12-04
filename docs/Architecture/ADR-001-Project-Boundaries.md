# ADR-001: Source-generation-first CLI parser boundaries

## Status

Accepted project boundary for the implemented parser and source generator.

## Context

Maz demonstrates typed generated command declarations, explicit runtime
definitions, command hierarchies, completion and reusable OptionPacks.
Its Azure requests, application configuration and rendering are not generic
CLI responsibilities. Runtime discovery/reflection would complicate trimming,
NativeAOT and deterministic validation.

## Decision

- `Mauve.Cli` targets .NET 10 and .NET 11 and owns the explicit command model, parsing,
  diagnostics, invocation and shell-independent completion contracts.
- Union declarations and `RegisterUnion` are supported on .NET 11 and later;
  they are excluded from the .NET 10 runtime asset.
- `Mauve.Cli.Generators` is a Roslyn incremental generator targeting
  `netstandard2.0` for compiler-host compatibility. It is an analyzer
  project reference, never a runtime application dependency.
- The primary user experience is declarative, generated registration and
  binding. The explicit model remains supported with equivalent semantics;
  neither path may discover application assemblies by runtime scanning.
- MSTest tests target .NET 10 and .NET 11; union-specific tests run on .NET 11.
  NativeAOT acceptance executes on .NET 11 through Microsoft Testing Platform
  (MTP). Generator tests may use Roslyn compilations; the .NET 11 SDK remains
  the development and analyzer-host baseline.
- OptionPacks own reusable typed composition. Inherited/global visibility
  is separate. Pack values must be isolated between parses/invocations.
- A focused test executable owns comprehensive managed and NativeAOT parser
  acceptance. The examples independently exercise their normal generated and
  explicit models after trimmed and native publication. Verified support is
  limited to Linux x64; see [ADR-013](ADR-013-NativeAot-Support-Matrix.md).
- `Mauve.Cli` is the runtime package. `Mauve.Cli.Generators` ships its
  generator as a compiler analyzer and depends on the matching runtime
  package version. The generator is never a runtime assembly dependency.

## Consequences

The implemented API is governed by its active feature specifications and
architecture decisions. Avoid speculative interfaces and failing/skipped
placeholder tests. Future AOT checks must retain and exercise actual
generated and explicit-model code; an empty runtime reference can be trimmed
away.

Affected requirements include
[FEAT-01](../Requirements/FEAT-01-Command-Model.md),
[FEAT-07](../Requirements/FEAT-07-Parse-Results-And-Diagnostics.md),
[FEAT-10](../Requirements/FEAT-10-Completion.md),
[FEAT-11](../Requirements/FEAT-11-Declarative-Api-And-Generation.md),
[FEAT-12](../Requirements/FEAT-12-Inherited-And-Global-Options.md),
[FEAT-13](../Requirements/FEAT-13-NativeAot-And-Trimming.md) and
[FEAT-14](../Requirements/FEAT-14-OptionPacks.md).
