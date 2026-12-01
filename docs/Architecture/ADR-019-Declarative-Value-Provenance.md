# ADR-019: Declarative value provenance

## Status

Accepted for [FEAT-11-009](../Requirements/FEAT-11-Declarative-Api-And-Generation.md).

## Context

Generated properties bind values directly, while their presence, source and
token indices are available only through the invocation's parse result.
Options and positional arguments share the same parsed metadata.

## Decision

Use the shared `CliValue<T>` readonly record struct for opt-in command option,
OptionPack option and positional bindings. Project it from the validated
`ParsedValue`, preserving availability, presence, origin and read-only token
indices. The default struct is absent and unavailable. A constructor taking a
value represents a declared default; supported declarative initializers use
`new(<constant>)`, analyzed at build time without executing the constructor.
There is no implicit conversion between the wrapper and `T`.

The generator infers parser definitions, converters and property validators
from `T`. Cross-validator parameters match the declared property type and
retain the existing skip-on-unavailable rule. The explicit model exposes the
same typed projection without a separate parsing path. Nested or nullable
wrappers and directive-value wrappers are unsupported and diagnosed.

## Consequences

Direct `T` bindings remain unchanged. Available null and type-default values
remain distinguishable from absence. Token indices are shared only through
the existing read-only parse-local snapshot. Generated code uses direct
generic references rather than reflection, preserving trimming and NativeAOT
compatibility. Value contents remain caller-controlled and are not logged.
