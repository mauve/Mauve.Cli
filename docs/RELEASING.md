# Releasing Mauve.Cli

Version `1.0.0` was staged through Trusted Publishing and promoted on
2026-12-04. Both public packages restored into an isolated cache, their
NuGet repository signatures verified, and runtime-only and generated
consumers built and ran successfully. Their uncompressed payloads match
the hosted bundle except for NuGet's added repository signatures.

The [release run](https://github.com/mauve/Mauve.Cli/actions/runs/47331076820)
retains the checksummed, attested bundle. It contains five TRX reports and
observations for 85 ledger requirements, with no failed or mixed requirement
outcomes; `FEAT-13-004` remains `NotObserved`. Other platforms are not
validated by the Linux x64 runs. The first two staging attempts were
rejected with HTTP 403; correcting the NuGet policy allowed the third
attempt to stage the original bundle without rebuilding or moving the tag.

## Prerequisites

- Both packages use the MIT license expression and include `LICENSE`.
- Release checks use the pinned Governance 0.21.0 Tool from NuGet.org.
  MTP and NativeAOT TRX reports still use the separately pinned 0.15.0
  importer: the 0.21.0 importer requires VSTest Governance-logger identity,
  which those runners do not emit. These are legacy reports, not schema-3
  target-scoped evidence. The runner needs .NET 10, .NET 11 and a native
  toolchain.
- Product and release workflows are opt-in via repository variables
  `PRODUCT_HOSTED_ENABLED` and `RELEASE_HOSTED_ENABLED` respectively. Enable
  them only after the hosted controls below are configured and verified.
- On nuget.org, confirm that `mauvezero` can create or owns both `Mauve.Cli`
  and `Mauve.Cli.Generators`, and that the promoting maintainer has 2FA
  enabled.
- Configure a NuGet Trusted Publishing policy owned by `mauvezero`, scoped to
  this repository, workflow filename `release.yml`, environment
  `nuget-staging`, and both package IDs. Limit it to staging only, including
  permission to stage new package IDs if needed. No long-lived NuGet API key
  is needed. Verify the policy cannot publish directly.
- Verify that the GitHub Actions environment `nuget-staging` requires
  maintainer review, restricts deployment to release tags, and that tag
  creation is protected.
  Ensure Actions can create artifact attestations and draft releases.
  Environment setup, approval and NuGet permissions are external controls;
  the workflow does not provision them.

The repository currently has a `nuget-staging` environment with `mauve` as
the required reviewer and a `v*` tag deployment policy. Self-review is
allowed because there is one configured reviewer; this is not an independent
second-person approval. An active ruleset restricts creation, updates and
deletion of `v*` tags, with repository administrators able to bypass it.
Recheck these settings before release.

## Prepare

1. Review the release, dependencies, compatibility and the supported-platform
   limits. Run `bash scripts/verify.sh` on the intended commit. A static
   Governance index is not evidence that tests ran.
2. Move the relevant entries from `Unreleased` in `CHANGELOG.md` to a heading
   `## [1.0.0] - YYYY-MM-DD`, using the actual release date. Keep a new
   `Unreleased` section and update comparison links. Merge the reviewed
   release preparation into `main`.
3. Check that the release version is unused on nuget.org and that the correct
   commit is on `main`. Create and push an annotated tag:

   ```sh
   git tag -a v1.0.0 -m "Release v1.0.0"
   git push origin v1.0.0
   ```

The workflow accepts SemVer tags with an optional prerelease suffix but no
build metadata, requires a matching nonempty dated changelog section, verifies
the tag is annotated and points to a commit on `main`, and derives both
package versions from the tag. Both NuGet packages derive their release notes
from the matching changelog section and, by default, earlier versions in the
same minor series. Packing fails if the matching section is missing or empty.
Local package verification defaults to the existing `1.1.0` section; pass
another version only after adding its dated changelog section.
Use an expendable prerelease, not `1.0.0`,
for an end-to-end rehearsal; publish it only if intended to be public.

## Review and stage

The workflow builds and runs the repository gate, packs each project once,
tests the resulting packages through an isolated local feed, and uploads a
bundle with dependency inventory, vulnerability findings, license metadata,
SPDX SBOM, product TRX reports, merged test evidence, a per-ledger-requirement
observation report, checksums and build-provenance attestations. Requirements
without observed results are `NotObserved`; the ledger can also contain
fixture entries and is not itself test-run evidence. The report merges the
solution and managed/NativeAOT TRX runs; the separate AOT archive retains
environment and process-check logs. No package is staged
if the build or evidence generation fails. A missing license in dependency
metadata is not proof of an acceptable license.

Before approving the protected GitHub environment, download the run's
`release-bundle`. Review its package IDs, exact versions, dependency and
license inventory, vulnerability report, SBOM, checksums and attestations.
Resolve all findings. Record the reviewer, date, decisions and bundle hashes
in a review document, and attach it to the draft release before publication.
The inventory is data for human review, not an automatic license approval.
SBOM dependency links cover release-package dependencies whose declared
versions exactly match an inventoried package, not the entire dependency graph.
An empty vulnerability report is not a license approval; review all
dependencies and advisories separately.

The approved job requests a short-lived, staging-only NuGet credential and
stages both packages and their symbols into `mauve-cli-VERSION`. Staging is
private but **not** a restore feed. Use the already-tested local artifacts for
pre-publication testing. Check NuGet.org for both IDs, versions, symbols and
successful validation; an accepted upload does not mean validation succeeded.
Staged packages expire.

If staging is partial or fails, stop and inspect the staging group and
workflow logs. Do not retry blindly or switch to direct publishing. Resolve
or remove the affected staged content according to NuGet.org's current
controls, and use a new version if the original version is no longer
available. A failed stage or an incomplete release is not a successful release.

## Promote and announce

An authorized maintainer promotes the validated group on the NuGet.org
website. Group promotion is **not atomic**: wait for both versions to become
public and restorable before announcing. In a clean project, verify:

```sh
dotnet add package Mauve.Cli --version 1.0.0
dotnet add package Mauve.Cli.Generators --version 1.0.0
```

Verify a runtime-only consumer and a generated consumer, then attach the
signed-off review record to the draft GitHub Release and publish that draft.
Update user-facing text that still says packages are unpublished when the
first release is actually available. If public publication is incorrect,
unlist the affected version and publish a corrected version; do not assume
unlisting prevents exact-version restore or permits reusing a version.

References: [NuGet staged publishing](https://devblogs.microsoft.com/dotnet/nuget-staged-publishing/)
and [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing).

## Publish documentation

`.github/workflows/docs.yml` publishes the versioned site at
<https://mauve.github.io/Mauve.Cli/> from the `gh-pages` branch:

- publishing a GitHub Release publishes `/<version>/`, for example `/1.2.0/`;
- a push to `main` publishes the `/main/` preview;
- a manual run with a release tag, for example `v1.1.0`, publishes that tag.

The site root and `/latest/` are static copies of the newest stable published
version (the newest prerelease if no stable version exists), so unversioned
URLs such as `/llms.txt` or `/api/...` serve the latest release without
redirects. Their pages declare the exact-version page as canonical.
Prereleases get their own folder but never become `latest`. Publishing an
older patch does not change `latest`.

One-time setup:

1. Set the repository variable `DOCS_HOSTED_ENABLED` to `true`.
2. Run the workflow manually for `v1.0.0` and then `v1.1.0` to create the
   `gh-pages` branch and backfill existing releases. Tags without their own
   `llms.txt` use the current one from the workflow's branch.
3. In **Settings → Pages**, deploy from the `gh-pages` branch root.

A newer `main` preview run supersedes an older one. Release and tag publishes
each run independently; if two runs push at the same time, the rejected run
rebuilds the tree on top of the other run's result and retries. After
publishing a release, confirm that
`https://mauve.github.io/Mauve.Cli/<version>/llms.txt` exists.
