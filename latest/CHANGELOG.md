# Changelog

All notable changes to this project will be documented here. The format is
based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and
versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.2.0] - 2026-12-15

### Added

- Invocation-local host services in declarative and explicit handlers:
  `CliHostOptions` and `CliHostOptionsBuilder` can supply a caller-owned
  `IServiceProvider`, while `CommandInvocationContext` exposes the configured
  output/error writers, cancellation token, and typed service lookups without
  static or ambient state. Generated constructors and `[CliHandler]` methods
  also accept typed services and standard keyed
  `FromKeyedServicesAttribute` parameters plus Mauve `FromServiceAttribute`
  and MVC `FromServicesAttribute`; `"stdout"` and `"stderr"` resolve the
  configured invocation writers, and custom keys use the standard
  `IKeyedServiceProvider`. The invocation host-services example
  covers both generated and manual command models.
- Exact canonical or alias lookup for effective inherited options through
  `CommandInvocationContext`, with existing owner/definition lookup and
  provenance preserved.
- Structured XML documentation metadata for generated and explicit command
  models and sanitized custom help renderers, including lists, code, links,
  member sections, and separate handler documentation.
- Bounded `<inheritdoc>` and enrolled project-local `<include>` expansion for
  generated documentation, with `MCLI002` diagnostics for invalid reuse.
  Include handling has been verified on Linux; Windows and macOS remain
  unverified.
- An [XML documentation guide](docs/xml-documentation.md) and expanded
  declarative and manual examples.
- A versioned documentation site at <https://mauve.github.io/Mauve.Cli/> with
  guides, examples and API reference for each release, `latest` and a `main`
  preview.
- `llms.txt` and `llms-full.txt` for AI coding agents, published with the site
  and linked from the README. Both packages contain `llms.txt` with links for
  their exact version.

### Changed

- Upgrade Mauve.Governance and derive NuGet package release notes from the
  versioned changelog.
- Upgrade Mauve.Governance to 0.22.0: import MTP and NativeAOT test reports
  with the pinned Tool as target-scoped evidence and use combined requirement
  metadata in tests.
- Render structured summaries and remarks with nested list and code layout;
  preserve existing description APIs and explicit metadata overrides.
- The package project URL now points to the documentation site.

## [1.1.0] - 2026-12-05

### Added

- Add a .NET 10 runtime asset while retaining .NET 11 support. The generator
  remains a build-time-only `netstandard2.0` analyzer. Union conversion remains
  supported only on .NET 11 and later.

## [1.0.0] - 2026-12-04

Initial release of Mauve.Cli for .NET 11 and C# 15.

### Added

- Equivalent declarative and explicit command models, with nested commands,
  aliases, visibility settings, and deterministic command-path selection.
- A build-time incremental source generator for typed command declarations,
  handler binding, inferred names, requiredness, defaults, and compile-time
  declaration diagnostics; no runtime assembly scanning.
- Long and short options, aliases, configurable option prefixes, attached
  values, negative numeric values, and the `--` end-of-options marker.
- Scalar and optional values, boolean flags, counting options, short clusters,
  repeated and greedy collections, and ordered scalar and rest positionals.
- Strict typed conversion for numeric, enum, nullable, date/time, identifier,
  network, and path values, with configurable numeric culture, custom
  converters, per-definition overrides, and explicitly registered union
  conversions.
- Declared defaults and factories, required-value checks, scalar and collection
  constraints, custom typed validators, and cross-value validation.
- Structured parse results and diagnostics, value state and provenance,
  supplying token indices, unmatched-input reporting, bounded spelling
  suggestions, sensitive-value handling, and configurable input/model limits.
- Standard and command-tree help, customizable renderers and writers, option
  groups, XML-derived descriptions, and inert invocation examples.
- Validated synchronous and asynchronous handler dispatch, cancellation,
  configurable host settings and exit codes, safe exception mappings, and
  replaceable exception rendering.
- Contextual command, option, positional, and value completion, asynchronous
  providers, allowed-value suggestions, and bounded raw-input decoding.
- Opt-in completion registration and request adapters for Bash, Zsh, Fish,
  and PowerShell, with documented shell grammar and replacement limitations.
- Explicit inherited/global option scope, with consistent descendant visibility
  and access to the owning command's values.
- Reusable typed OptionPacks, nested composition, help-group metadata, and
  per-invocation value isolation in both APIs.
- Opt-in bracket directives, typed input validation, ordered execution,
  continue/stop results, generated and explicit bindings, and debugger wait.
- Opt-in environment option binding, configurable variable names and CSV
  collection parsing, default/environment/command-line precedence, and value
  provenance without exposing environment values in help.
- Multicall dispatch by executable or symlink name, root aliases, and explicit
  child-command routes.
- Trimming and NativeAOT publication and execution verified for generated and
  explicit applications on Linux x64; other platforms remain unverified.
- Paired declarative and manual examples, including a complete file-utilities
  application, plus a feature guide and contributor documentation.
- MIT-licensed runtime and generator package definitions, and a release process
  using NuGet staging and Trusted Publishing with dependency and license
  inventories, SPDX SBOMs, checksums, attestations, and observed
  per-requirement test evidence. Missing observations remain `NotObserved`;
  package publication is a separate release step.

[Unreleased]: https://github.com/mauve/Mauve.Cli/compare/v1.2.0...HEAD
[1.2.0]: https://github.com/mauve/Mauve.Cli/releases/tag/v1.2.0
[1.1.0]: https://github.com/mauve/Mauve.Cli/releases/tag/v1.1.0
[1.0.0]: https://github.com/mauve/Mauve.Cli/releases/tag/v1.0.0
