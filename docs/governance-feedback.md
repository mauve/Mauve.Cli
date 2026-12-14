# Mauve.Governance consumer feedback

## GF-009: 0.22.0 upgrade and MGTEST006 code-fix output

**State:** observed locally with Governance 0.22.0. Owner/proposal:
Governance test-metadata analyzer.

The 0.22.0 Tool imported this repository's MTP `--report-trx` output and the
published NativeAOT test executable's TRX for the `portable` target, so the
pinned 0.15.0 importer from GF-007 was removed. The Generators custom nuspec
now uses the supported `MauveGovernanceNuspecReleaseNotes` CDATA property
instead of local double escaping. No `buildMultiTargeting` asset ships, so
the explicit outer-build import in `Mauve.Cli.csproj` remains.

`MGTEST006` reported 557 separate feature/requirement pairs as build errors
under `TreatWarningsAsErrors`. Applying its fix with
`dotnet format analyzers --diagnostics MGTEST006` left a whitespace-only line
where each removed `Feature` attribute had been, and did not fix three tests
adjacent to `#if` regions (five diagnostics across target frameworks); these
were corrected by hand. `MGTEST007` and the importer now resolve IDs against
the enclosing enrolled repository, so the synthetic runner probe uses its own
enrolled fixture inventory via `MauveGovernanceRepositoryRoot` and `--root`.

## GF-007: 0.21.0 release notes and MTP evidence integration

**State:** MTP/NativeAOT import and custom-nuspec release notes resolved by
published Governance 0.22.0 (see GF-009); the multi-targeted outer-build
import remains consumer wiring. Owner/proposal: Governance build and
evidence integration.

The Build package supplies `build/` assets, but a multi-targeted project's
outer pack build does not import them. Mauve.Cli explicitly imports those
assets for the outer build and checks that they exist. A custom nuspec also
needs XML-escaped, MSBuild-escaped release notes passed through its own
substitution property. A `buildCrossTargeting` asset and custom-nuspec
guidance would avoid consumer-specific wiring.

The 0.21.0 evidence importer rejected this repository's MTP `--report-trx`
output with `Identified evidence requires a governance-logger TRX`. Its VSTest
logger is not a NativeAOT MTP logger. The repository retains the pinned 0.15.0
importer for these reports; it does not claim schema-3 identity or
target-scoped evidence for them. An identity-bearing MTP logger would allow
that compatibility dependency to be retired.

## Context and evidence boundaries

Consumer: Mauve.Cli bootstrap, Linux ARM64, SDK 11.0.100/C# 15, with SDK
10.0.404 and the .NET 10 runtime installed alongside it. Governance packages
and bundle: **0.14.0**, built from the sibling checkout at commit
`20587c77c110d0e954d01f74d3eff19dfe9bd4cc` **with pre-existing local changes**.
That commit is not the complete source snapshot identity.

The original bootstrap recorded exact local source status in
`artifacts/governance-source.txt` and package hashes in
`artifacts/governance-packages.sha256`. Generated run evidence is ignored,
not shipped as parser acceptance coverage. No sibling authored changes were
required. The current consumer uses published 0.15.0 packages from NuGet.org.
Findings below distinguish historical observations from current evidence.

## GF-008: Clean checkouts do not reproduce the locked packages

**State:** mitigated for this consumer by published Governance 0.15.0 packages;
hosted consumer verification remains pending.

Two clean checkouts of commit `91b0e473bfd80324c39e66dd4c9dc801a22a8425`
were built with SDK 10.0.404, `CI=true`, locked restore and
`-p:DeterministicTimestamp=2000-01-01T00:00:00Z`. Their
`Mauve.Governance.Testing.0.14.0.nupkg` SHA-256 values were respectively
`82282d3c11d71e361f1cf3a36bd4677573c3887d82296a5e9c304b81e6fb6431` and
`4b9c00f3fb664f3abaece4230351cdd18c7c1ca69369979f41bf0d08002f79e2`;
the DLL contents differed despite fixed ZIP timestamps. Rebuilding with
checkout paths mapped to the same value still produced different packages.
Both differed from the package used by the committed locks.

In a separate fresh Mauve.Cli checkout, bootstrapping from that Governance
commit and running `dotnet restore Mauve.Cli.slnx --locked-mode` failed with
`NU1403` for `Mauve.Governance.Logging.Analyzers.0.14.0`. A bootstrap against
the existing local cache also correctly rejected the different bytes.
The locally retained feed matches all 52 Governance lock entries checked.
The former source bootstrap checked locally established SHA-256 values.

For 0.15.0, all 12 published NuGet package payloads matched the hosted release
bundle and their NuGet repository signatures verified. Two independent
checkout paths with separate caches produced matching package and symbol
hashes on one machine; the hosted workflow does not yet test independent
checkouts. This is not a passing Mauve.Cli hosted run.

## GF-007: Source traceability parser predates C# 15 union declarations

**State:** fixed in published Governance 0.15.0; local consumer validation
passes without the former compatibility guards.

**Remediation (Governance 0.15.0):** the Tool now
reads statically resolvable project language versions, target frameworks and
preprocessor constants, and accepts explicit parser overrides. The focused
traceability suite passes, including C# 15 union syntax and framework/project
symbols.

**Observed:** `governance validate --root . --strict-planned` reports
`TRACE001: C# source syntax error: Identifier expected` on a C# 15 `union`
declaration, while the pinned .NET 11 compiler compiles it and the behavioral
tests execute it. The Tool's `generate`/`validate` commands expose no parser
version or preprocessor-symbol configuration.

**Former consumer compatibility:** guard only the non-test nominal union declarations
with the SDK's `NET11_0_OR_GREATER` symbol. All product/test/example projects
target `net11.0`, so their compiler always includes the real unions. Test
methods, feature/requirement attributes, handlers and assertions are never
guarded or hidden from the source index. The older syntax scanner can then
index every behavioral method without attempting unsupported declaration
syntax. Those guards have been removed.

**Evidence boundary:** source parsing remains declaration indexing, not
compiler validation or test-run evidence. No hosted consumer validation has
been run against the updated Tool.

## GF-001: Repacking changes package hashes without changing contents

**State:** original local 0.14.0 packaging issue; published 0.15.0 packages
and reviewed locks replace the consumer workaround.

**Expected:** rebuilding an unchanged pinned package should not invalidate
the consumer's package-content locks merely because the build ran later.

**Observed:** repeating the documented `dotnet pack` sequence rebuilt the Tool
archive with different bytes. Comparing every ZIP entry with the cached
package showed identical entry contents, but newer ZIP timestamps for the
nuspec, relationship/content metadata, `.deps.json` and `.runtimeconfig.json`.
Consumer checksum verification correctly refused to silently substitute it.
The source already sets `Deterministic=true`; that did not fix ZIP timestamps.

**Reproduction:** pack `src/Mauve.Governance.Tool` twice under SDK 10.0.404
with the documented Release/local-feed command, forcing package regeneration
between runs. Compare archive hashes and each entry's content hash/timestamp.
The tool's publish step can regenerate packaging inputs on a repeated run.

**Impact:** locally built packages have unstable content hashes under a fixed
version. Cached restores can hide that a regenerated feed differs; a clean
consumer can then fail its checked-in NuGet locks.

**Workaround/proposal:** pack with an explicit, fixed SDK-supported timestamp
(`-p:DeterministicTimestamp=2000-01-01T00:00:00Z`), in addition to deterministic
compilation. `DeterministicTimestamp=true` was also tried: it assigns the
current time to all entries, so it still changes bytes between packs.
The former consumer script applied this to all nine Governance packages and compared
new bytes to the private cache before allowing use. Existing initial
timestamp-bearing bootstrap artifacts/locks were regenerated deliberately.
Add this flag and a repeated-pack/fresh-cache hash check to Governance's
local-first recipe. This does not claim independent clean-host/path
reproducibility, which has not been tested.

**Verification:** repeated packing with the fixed timestamp produced
byte-identical packages against all nine cached Governance packages.
The subsequent locked solution restore and complete `scripts/verify.sh`
gate passed. Logs are retained locally as `artifacts/bootstrap-repeat.log`
and `artifacts/verification.log`.

## GF-002: .NET 11 works for the exercised MSTest/MTP integration

**State:** executed compatibility observation, not an upstream support promise.
Owner/proposal: Governance consumer compatibility matrix.

**Expected:** the bootstrap guide explicitly describes .NET 11 consumers as
unverified; first use should establish rather than assume compatibility.

**Observed:** local tool-manifest restore and strict validation work under the
consumer SDK 11.0.100 while the .NET 10 tool runtime remains installed. A real
`net11.0` MSTest 4.5.1/MTP probe was discovered and passed. Standard MTP TRX
preserved native Feature/Requirement traits, and `governance test-results`
imported one passing infrastructure requirement without the VSTest-only
Governance logger.
The packaged analyzer rejected a separate test missing Feature metadata with
MGTEST001. No Governance source modification or framework downgrade was needed.

**Reproduction:** after restoring the pinned Tool, run
`bash scripts/verify-tooling.sh`; inspect its fresh TRX, imported JSON and
`metadata-negative.log` under `artifacts/obj/governance-probe/`.

**Impact/proposal:** document this precise tested SDK/runner combination or add
a net11 fixture to the compatibility suite. This does not verify a .NET
11-only machine, other frameworks/architectures, protected
runner provenance, or every Governance package.

## GF-003: Managed EditorConfig needs a strict-consumer composition recipe

**State:** executed configuration/enforcement friction; not a managed-integrity
bug. Owner/proposal: Governance strict .NET consumer guidance.

**Expected:** a consumer can enforce strict C# style without editing bundle-owned
files or interpreting configured analyzer IDs as installed analyzers.

**Observed:** the root managed config provides newline/encoding and Governance
diagnostic severities, not a strict C# ruleset. We installed the analyzer
packages and added consumer-owned nested configs for source/tests/examples.
A real compiler probe rejects a block namespace with IDE0161; a separate
probe verifies MGTEST001. The managed file and update ownership remain intact.
`GenerateDocumentationFile=true` is needed for build-time IDE0005 enforcement.

**Reproduction:** inspect the nested configs and run
`bash scripts/verify-tooling.sh`; build with
`dotnet build Mauve.Cli.slnx -c Release --no-restore`.

**Impact/proposal:** provide a worked strict-consumer example covering analyzer
references, XML-documentation/build properties, nested config precedence and
format verification. A `.globalconfig` is lower precedence than `.editorconfig`
for conflicting analyzer options, so it is not an interchangeable way to
override every managed setting. Do not prescribe editing the managed root.

## GF-004: Hosted workflow SDK selection is not consumer-SDK-neutral

**State:** the SDK selection fix is published in 0.15.0 and installed here;
an enabled Mauve.Cli hosted run remains unverified.

**Expected:** an enabled consumer workflow can provision the consumer's pinned
SDK as well as the Governance runtime.

**Observed:** the installed `governance-policy.yml` sets up SDK 10.0.404,
while this consumer's `global.json` disables roll-forward from SDK 11.0.100.
Local success with both SDKs installed does not establish that the managed
workflow provisions the consumer SDK. The local-only package feed is another
explicit hosted prerequisite.

**Reproduction:** compare `.github/workflows/governance-policy.yml` with
`global.json` and `NuGet.Config`; this is inspection, not an observed hosted
failure.

**Remediation:** the authored and installed `governance-policy.yml` now
installs the .NET 10 baseline and then the consumer SDK pinned by `global.json`.
Governance self-validation and local consumer checks pass against the updated
source. Keep hosted/update opt-ins disabled until an actual hosted run confirms
the setup and the required package feeds are available; local checks are not
hosted evidence.

## GF-005: Synthetic tooling sources need deliberate traceability isolation

**State:** source inspection with successful isolation verified locally.
Owner/proposal: Governance source-traversal documentation.

**Expected:** infrastructure probes should not appear as product requirement
declarations or supply apparent coverage for planned behavior.

**Observed:** the traceability walker excludes directories named `bin`/`obj`
but does not generally exclude `artifacts` or consult the consumer's
`.gitignore`. We therefore create the probe under `artifacts/obj/` and keep
checked-in inputs as `.in` files. Strict product validation reports zero
declared tests while the independent runner report records one infrastructure
observation.

**Reproduction:** run both `bash scripts/verify-tooling.sh` and
`dotnet tool run governance -- generate --root . --output artifacts/traceability.json`.
The product index must remain empty of synthetic probe tests.

**Impact/proposal:** document traversal boundaries and an endorsed probe
location, or provide explicit validated exclusion configuration in a future
release. Do not silently skip real product sources by adding arbitrary
exclusions.

## GF-006: `doctor` can stop before reporting adoption capabilities

**State:** observed in Governance 0.14.0 and fixed in published 0.15.0.
Owner/proposal: Governance doctor command.

**Expected:** a diagnostic command should explain installed capabilities even
when the freshly generated consumer is not yet compliant.

**Observed:** between `dotnet new mstest --no-restore` and removing its template
tests, `doctor` failed with MG-GOV-0002/TRACE002 missing method-level Feature
metadata, before printing the capability summary. This correctly rejected
invalid declarations but hid the adoption overview until cleanup.

**Reproduction:** in a disposable enrolled directory, generate an unannotated
MSTest template and run `governance doctor --root <directory>`.

**Remediation:** `doctor` now prints its capabilities before running
repository validation and still returns the validation failure. The CLI
process suite passes, including the invalid-repository case; metadata
enforcement remains unchanged.
