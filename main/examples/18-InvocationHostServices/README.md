# 18 - Invocation host services

> Source code: [examples/18-InvocationHostServices](https://github.com/mauve/Mauve.Cli/tree/8a40b1ff779d71efe91af6a9f03d61e6ad0a6744/examples/18-InvocationHostServices)

Two applications show how a handler receives writer and application-service
dependencies for one invocation. `Declarative` uses generated handler binding;
`Manual` builds the same command model explicitly. The provider belongs to
the host options and is not stored in static or ambient state.

```sh
dotnet run --project examples/18-InvocationHostServices/Declarative -- Ada
dotnet run --project examples/18-InvocationHostServices/Manual -- Ada
```

Both print `Hello, Ada.` to the configured standard output and do not write
to standard error. The manual example resolves its host service through
`CommandInvocationContext.GetRequiredService<T>`. The context also exposes
`StandardOutput`, `StandardError`, and `CancellationToken`.

The declarative application additionally shows standard keyed DI injection:
the command constructor receives a `GreetingService` registered under
`"formal"` in Microsoft DI, and a `[CliHandler]` parameter uses
`[FromKeyedServices("stdout")] TextWriter` to receive the configured
invocation writer. `[FromService]` receives the unkeyed registration.

The examples use caller-owned `StringWriter` instances and service providers.
The library does not create, own, or dispose them, and concurrent invocations
can receive different instances.
