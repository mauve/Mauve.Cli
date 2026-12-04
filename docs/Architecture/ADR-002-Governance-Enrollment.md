# ADR-002: Governance enrollment

## Status

Accepted. Published packages are available; hosted consumer execution remains
unverified.

## Context

The original 0.14.0 enrollment depended on locally built packages whose
bytes could not be reproduced reliably from clean checkouts. Governance 0.15.0
is published on NuGet.org and supports .NET 10 and 11 Tool installations.

## Decision

Use the supported `core-requirements` profile and pin the managed Tool and
Governance dependencies to 0.15.0 from NuGet.org. Update managed files through
the Governance Tool and review the resulting diff. Custom instructions,
strict configuration, ADRs, feature documents and feedback remain
consumer-owned. Commit reviewed package locks and fail on hash mismatches;
do not replace published packages with local builds under the same version.

Separately test the net11 MSTest adapter, analyzer and standard MTP TRX output
with an isolated runner probe. Import that TRX through the Governance tool and
do not mix synthetic probe metadata with
[planned parser requirements](../Requirements/Planned/README.md), source
traceability or coverage.

## Consequences

NuGet.org availability is a restore prerequisite. Managed hosted workflows
stay disabled until their configuration is reviewed; their existence is not
CI evidence. A hosted workflow must install the pinned product SDK and use
the reviewed package source.

The recorded local .NET 11 compatibility observations belong in
[governance-feedback.md](../governance-feedback.md). This decision does not
promise every SDK, runner platform or future Governance version works.
