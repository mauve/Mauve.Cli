# ADR-008: Invocation lifecycle and host ownership

## Status

Accepted for the parser implementation.

## Context

The parser returns validated values but must not execute a handler for
invalid or help input. Hosts need a reusable invocation path without
transferring process, exception-presentation, or caller-service ownership to
the library.

## Decision

- Add `CliInvoker.InvokeAsync` as the high-level parse-and-dispatch operation.
  Each call parses independently and dispatches at most the selected
  command's handler after validation.
- Expose explicit `Completed`, `InvalidInput`, `HelpRequested`, `NoHandler`
  and `Cancelled` outcomes. Preserve the exact completed handler exit code.
- Give explicit handlers a `CommandInvocationContext` with the selected
  command, validated `ParseResult`, and typed accessors.
- Normalize synchronous void/integer and `Task`/`Task<int>`/
  `ValueTask`/`ValueTask<int>` handlers to an awaited integer result.
  Reject duplicate handler registration and null task results explicitly.
- Check cancellation before parsing, between synchronous parser callbacks
  and stages, and before dispatch. A cooperative handler cancellation maps
  to `Cancelled`; unrelated cancellation exceptions propagate. A normally
  completed handler keeps its result if cancellation arrives after entry.
- Propagate unexpected callback and handler faults without formatting them.
  The library does not install process signal handlers, dispose caller-owned
  services, or terminate the process.
- Provide `CliInvoker.Run<TCommand>` and `RunAsync<TCommand>` as static host
  conveniences over the same validated invocation path. Omitted argument
  tokens come from the current process arguments, excluding the executable.
- Configure help/diagnostic sinks, help rendering and non-handler exit codes
  through `CliHostOptions`; keep standard console output and conventional
  exit-code behavior as defaults. Preserve completed handler codes and
  propagate unexpected faults unless explicitly mapped by high-level host
  exception policy.
- Extend only `Run`/`RunAsync` with typed immutable exception mappings and a
  self-describing `CliExitCodeException`. Resolve the most-specific assignable
  class independently of registration order; explicit mappings override the
  self-describing fallback. Preserve `InvokeAsync` exception identity and
  cancellation semantics even when options include mappings.
- Default exception rendering to the explicitly safe mapped message. A
  replacement renderer receives the original exception, safe result and
  executable display name, but owns redaction. Mapping, renderer and writer
  faults propagate without recursive remapping. Do not catch setup faults or
  convert handled exceptions into successful public invocation outcomes.
- Prefer the reusable `CliHostOptionsBuilder` for new host configuration,
  producing immutable snapshots with validated defaults. Retain the existing
  constructors and service factory for source compatibility; preserve caller
  ownership of readers, writers and callbacks.
- Permit opt-in environment option binding through `CliHostOptions` and the
  shared parser pipeline under
  [ADR-016](ADR-016-Environment-Option-Binding.md); do not introduce
  process-wide configuration state.
- Attach `CliHostOptions` and the caller cancellation token to each
  `CommandInvocationContext`. `CliHostOptions` may carry an optional
  caller-owned `IServiceProvider`; context service lookup supports required
  lookup and standard `IKeyedServiceProvider` for named services. The reserved
  names `stdin`, `stdout` and `stderr` use the matching configured text reader
  or writer when its runtime type matches the requested service type; otherwise
  named lookup continues to the caller's keyed provider. A keyed service found
  after a type mismatch is an independent caller registration, not a stream
  inferred from the configured text channel. Unkeyed lookup is unchanged.
  Standard input defaults to `Console.In`; output and error default
  to `Console.Out` and `Console.Error`. No library-owned provider or ambient
  state is created, and configured readers, writers and providers remain
  caller-owned and are not disposed. The runtime depends on the Microsoft DI
  abstractions package, not the DI container.
- Keep invocation I/O text-only. Do not expose binary streams or native
  handles, infer them from arbitrary `TextReader`/`TextWriter` instances, or
  substitute `Console.OpenStandard*` for configured channels. A text-only
  reader or writer therefore has no stream or handle access through this API.
  The library does not wrap, dispose, flush, rewind or change the encoding or
  buffering of caller-provided objects; those objects retain their own
  behavior. Synchronous reads are not interrupted by the invocation
  cancellation token. An asynchronous handler may pass that token to the
  reader's cancellation-aware asynchronous read when supported. Callers must
  coordinate concurrent use of a shared reader or writer.
- Require the synchronous generated-root capability for `Run<TCommand>` and
  the general generated-root capability for `RunAsync<TCommand>`. FEAT-11
  owns deterministic whole-tree capability generation.

## Consequences

Multicall executable-name selection reuses this lifecycle under
[ADR-018](ADR-018-Multicall-Dispatch.md); its behavior is owned by FEAT-17.

Hosts own exception redaction, cancellation-source lifetime and process
exit mapping; the high-level convenience options provide configurable output
and default mappings without taking process ownership. Parsing remains
separately usable without invocation. Generated method binding and
compile-time synchronous-root classification remain owned by
[FEAT-11](../Requirements/FEAT-11-Declarative-Api-And-Generation.md).

Affected requirements:
[FEAT-09](../Requirements/FEAT-09-Invocation-Lifecycle.md),
including FEAT-09-005, and
[FEAT-09-006, FEAT-09-007 and FEAT-09-008](../Requirements/FEAT-09-Invocation-Lifecycle.md), and
[FEAT-16](../Requirements/FEAT-16-Environment-Option-Binding.md).
