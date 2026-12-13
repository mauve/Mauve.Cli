# Contributing

Read [the repository instructions](docs/AGENT_INSTRUCTIONS.md), the
[feature lifecycle](docs/Requirements/README.md), and the applicable feature
and architecture documents before changing product behavior.

## Feature changes

Keep proposals in `docs/Requirements/Planned/`. Promote a requirement only
with its implementation, focused tests, an active feature owner, and an entry
in `docs/validation-gaps.md`. Keep each requirement ID in one feature
document.

Tests use MSTest and method-level Governance metadata:

```csharp
[TestMethod]
[TestProperty(Metadata.Feature, "FEAT-01")]
[TestProperty(Metadata.Requirement, "FEAT-01-001")]
public void CreatePreservesCommandOrder()
{
    // Assert observable behavior.
}
```

A declared test, a source index, or a skipped run is not passing evidence.
Record actual test results and environment-gated checks separately. Keep
callbacks, parse values, and invocation state isolated.

Do not edit files listed in `.mauve-governance/manifest.json`. Do not add
blanket analyzer suppressions, install global tools, or modify the sibling
Mauve.Governance checkout.

## Build and test

Use .NET SDK 11.0.100 and restore the pinned Governance Tool from NuGet.org,
then run the repository gate:

```sh
dotnet tool restore --configfile NuGet.Config
bash scripts/verify.sh
```

For focused work, build and test with:

```sh
dotnet build src/Mauve.Cli/Mauve.Cli.csproj --configuration Release
dotnet test tests/Mauve.Cli.Tests/Mauve.Cli.Tests.csproj --configuration Release
dotnet test tests/Mauve.Cli.Generators.Tests/Mauve.Cli.Generators.Tests.csproj --configuration Release
dotnet test tests/Mauve.Cli.Aot.Tests/Mauve.Cli.Aot.Tests.csproj --configuration Release
```

All test projects use Microsoft Testing Platform. Use MTP options such as
`--report-trx` directly with `dotnet test`; do not use VSTest `--logger`
syntax.

NativeAOT verification requires a native C/C++ toolchain and platform
development libraries. The current verified target is Linux x64 with Clang:

```sh
bash scripts/verify-aot.sh
```

ARM64 and other RIDs are unverified. A cross-publish without executing the
target binary is not a passing result. Keep package lock changes intentional,
run locked restore after dependency changes, and use one commit per feature
or logical unit.

Record user-visible changes under `Unreleased` in [CHANGELOG.md](CHANGELOG.md).
The [release runbook](docs/RELEASING.md) describes packaging and publication.

## Documentation site and llms.txt

The documentation site is built with DocFX, pinned in
`eng/docs/.config/dotnet-tools.json`, and the `eng/docs/DocsTool` project.
Build it locally and check versioned publishing with:

```sh
bash scripts/verify-docs.sh
```

The site is written to `artifacts/docs/site`. `scripts/build-docs.sh` builds
one version; see its header for options. Keep [llms.txt](llms.txt) in sync
with intended API usage: it states the rules agents must follow and links to
`https://mauve.github.io/Mauve.Cli/latest/`, which the build rewrites to the
documented version. `llms-full.txt` is generated from the guides, example
READMEs and sources, and the public API.
