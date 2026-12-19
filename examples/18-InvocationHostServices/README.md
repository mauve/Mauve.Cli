# 18 - Invocation host services

Two applications show how a handler receives writer and application-service
dependencies for one invocation. `Declarative` uses generated handler binding;
`Manual` builds the same command model explicitly. The provider belongs to
the host options and is not stored in static or ambient state.

```sh
dotnet run --project examples/18-InvocationHostServices/Declarative -- Ada
dotnet run --project examples/18-InvocationHostServices/Manual -- Ada
printf 'Ada\n' | dotnet run --project examples/18-InvocationHostServices/Declarative --
printf 'Ada\n' | dotnet run --project examples/18-InvocationHostServices/Manual --
```

Both print `Hello, Ada.` to the configured standard output and do not write
to standard error. With no positional name, they read one line from the
invocation's configured standard input. Empty input returns exit code 64 and
prints a safe missing-name message to standard error. The manual example
resolves its host service through
`CommandInvocationContext.GetRequiredService<T>`. The context also exposes
`StandardInput`, `StandardOutput`, `StandardError`, and `CancellationToken`.

The declarative application additionally shows standard keyed DI injection:
the command constructor receives a `GreetingService` registered under
`"formal"` in Microsoft DI, and a `[CliHandler]` parameter uses
`[FromKeyedServices("stdout")] TextWriter` to receive the configured
invocation writer. Its `[FromKeyedServices("stdin")] TextReader` parameter
receives the configured reader. `[FromService]` receives the unkeyed
registration.

The examples use caller-owned `StringWriter` instances and service providers.
The host explicitly supplies `Console.In` as this example's input reader and
relays captured text output through process `Console.Out` and `Console.Error`.
For an embedded host, use
`new CliHostOptions(output, error).WithStandardInput(input)` or
`CliHostOptions.CreateWithServices(services, standardOutput: output, standardError: error).WithStandardInput(input)`;
the method returns a new settings snapshot and preserves the other configured
policies.
The library does not confuse those process streams with injected invocation
channels, create or dispose caller-owned objects, or synchronize them across
concurrent invocations.

Invocation I/O is text-only. `TextReader` and `TextWriter` values do not imply
an underlying `Stream` or native handle; no binary or handle access is
provided, and the library never substitutes `Console.OpenStandard*` for an
injected channel. A keyed service used after a type mismatch is a separate
caller registration, not a stream inferred from the configured text object.
Readers and writers keep their own encoding, buffering and flush behavior.
Synchronous reads do not observe the invocation cancellation token;
asynchronous handlers can pass it to a cancellation-aware reader method. The
host must coordinate a reader or writer shared by concurrent calls.
