# Mauve.Cli features

This guide describes the choices available when building a typed command-line
application with Mauve.Cli. The commands run from the repository root with the
.NET 11 SDK. Each example links to the project and source that demonstrate it.
Mauve.Cli 1.1.0 is available on NuGet.org; see the
[installation instructions](index.md#install).

## Define a command

There are two ways to define an application:

- **Declarative:** Mark C# classes and properties with attributes. The source
  generator validates the declarations during compilation and generates the
  command model and typed handler bindings. The generator is a build-time
  dependency, not a runtime dependency. A partial root class uses
  `[CliCommand(IsRoot = true)]`; child classes must be connected with
  `[CliChild<T>]` or `[CliParent<T>]`. `get; init;` properties marked
  `[CliOption]` or `[CliArgument]` become inputs, and one `[CliHandler]`
  method handles the command. Generated command types are top-level,
  non-generic partial classes. Names can be explicit or inferred: a
  `ListFilesCommand` class becomes `list-files`, and an `OutputFile` option
  property becomes `--output-file`. Required properties and supported
  constant initializers can also supply requiredness and defaults.
- **Manual:** Build a model with `CommandBuilder`, `OptionDefinition`, and
  `PositionalDefinition`, then parse or invoke it directly.

Both use the same runtime parser, validation, converters, and invocation
rules. The Hello example has one of each:

For example, a generated root and its entry point can be:

```csharp
[CliCommand(IsRoot = true)]
partial class HelloCommand
{
    [CliHandler]
    void Run() => Console.WriteLine("Hello!");
}

static int Main(string[] args) => CliInvoker.Run<HelloCommand>(args);
```

The snippets in this guide are independent fragments; add the appropriate
namespace imports and surrounding types where needed.

```sh
dotnet run --project examples/01-Hello/Declarative
dotnet run --project examples/01-Hello/Manual
```

See the [Hello example](examples/01-Hello/README.md).

## Build commands users can navigate

Commands can form a tree. A child can have aliases, and a root and child can
be connected through generated attributes or `CommandBuilder.AddChild`.
Generated command names can be written explicitly or inferred from the class
name; aliases select the same command and handler rather than creating another
command. Names and aliases are matched exactly and are case-sensitive.

While command selection is open, a matching word selects a child. If no
child matches and the current command has children but no positional
definition, the word is an unknown command; otherwise it is treated as
positional input and may still be excess if no positional accepts it. `--`
closes command and option recognition, so following words are positional
values. Hidden commands are omitted from help and completion but can still be
selected by name; hiding is not access control.

```sh
dotnet run --project examples/02-Commands/Declarative -- hi Ada
dotnet run --project examples/02-Commands/Declarative -- --help-tree
```

See the [Commands example](examples/02-Commands/README.md) for aliases and
child commands, and the [Values example](examples/03-Values/README.md) for a
dash-prefixed positional value.

## Choose how options and arguments consume input

By default, long options use `--name` and short options use `-n`. A value can
follow the option or be attached with `=`: `--count 3`, `--count=3`, `-c 3`,
or `-c=3`. Long aliases, multiple short aliases, and short-only options are
supported. A host can change the long and short prefixes with
`CliSyntaxOptions`; option names themselves are declared without prefixes.
Long names and aliases begin with an ASCII letter and use letters, digits,
and hyphens; short names are single ASCII letters. Names and aliases are
case-sensitive and must not collide on the same visible command path.
Recognized options can appear before or after child-command words once their
owning command is selected. Short clusters work for flags and counters, not
for options that consume a value; write `-c 3` or `-c=3`, not `-c3`.

The parser receives the argument tokens prepared by the host; it does not
split shell quoting, expand variables, or split comma-separated command-line
values. A token containing spaces stays one value. A required numeric option
can take a negative number as its next token; use `--count=-2` when the
boundary is ambiguous. Other dash-prefixed literals can be passed after
`--`.

`IsRequired` means that the option must occur. It is separate from arity:
`RequiredScalar` means a present option consumes one value, but does not by
itself require the option to appear.

### Collections: repeated or greedy

Collection options use `IReadOnlyList<T>`. Choose the input style that best
fits how people will type the command:

| Arity | User input | How values are collected |
| --- | --- | --- |
| `RepeatedSingleCollection` | `--tag red --tag blue` or `--tag=red --tag=blue` | Each occurrence consumes exactly one item. |
| `GreedyCollection` | `--tag red blue --format json` | Each occurrence consumes one or more adjacent items, stopping at the next option or `--`. |

Both modes append repeated occurrences in command-line order. With generated
declarations, `IReadOnlyList<T>` infers `GreedyCollection`; set `Arity`
explicitly to select repeated single values. In the explicit model, set the
`OptionDefinition` arity and element type:

```csharp
[CliOption("tag", Arity = OptionArity.RepeatedSingleCollection)]
public required IReadOnlyList<string> Tags { get; init; }
```

```csharp
[CliOption("tag")] // IReadOnlyList<T> infers GreedyCollection
public required IReadOnlyList<string> Tags { get; init; }
```

For the explicit model, choose the same mode on `OptionDefinition` and declare
the list's element type:

```csharp
OptionDefinition tags = new(
    "tag",
    typeof(IReadOnlyList<string>),
    OptionArity.GreedyCollection,
    elementType: typeof(string),
    isRequired: true);
```

The [Value shapes example](examples/04-ValueShapes/README.md) demonstrates
`RepeatedSingleCollection` in both APIs. Its command accepts:

```sh
dotnet run --project examples/04-ValueShapes/Declarative -- inspect --tag alpha --tag beta source.txt
```

The bundled command explicitly selects `RepeatedSingleCollection`; for a
`GreedyCollection` declaration, a command could instead accept
`inspect --tag alpha beta --filter=recent source.txt`. That greedy form is a
syntax illustration, not an invocation supported by the bundled Value shapes
configuration. The `--filter` option ends collection consumption, leaving
`source.txt` for the rest positional.

Greedy values can consume a word that would otherwise be a child command or
positional value; prefer repeated single-value options before a subcommand,
or put a greedy option on a leaf command, when that would be ambiguous. A
value beginning with an option prefix is normally a boundary; negative
numeric values have a specific exception. Command-line values are not
comma-split: `--tag red,blue` is one string item. An occurrence with no value
is an error. With greedy mode, `--tag=red` supplies one item; only
space-separated syntax consumes multiple values after one occurrence.
`--tag=` supplies an empty string item (or fails conversion for a non-string
element type). Repeated scalar options are errors rather than last-one-wins;
collections append, while counting options are the explicit stacking
exception.

### Flags, optional values, counts, and positionals

- A generated `bool` is a `BooleanFlag`: `--verbose` means true, and
  `--verbose=false` means false. A following token is consumed only when it is
  exactly `true` or `false`. An explicit negating alias can be declared, but a
  spelling such as `--no-verbose` has no special meaning unless registered.
  `bool?` is not inferred as a flag.
- `OptionalScalar` takes its value only with `=` (for example
  `--filter=recent`). A bare occurrence needs a declared bare-value policy;
  it does not consume the next word. Generated declarations support the
  nullable bare-null policy; the explicit `OptionDefinition` API also supports
  a bare constant or factory. The [Value shapes example](examples/04-ValueShapes/README.md)
  shows a bare nullable `--filter` producing null, distinct from absence.
- `Counting` is an explicit mode for `int` or `int?`. Each bare occurrence
  increments the count from zero: `-v -v` and `-vv` both produce two.
  Counting is never inferred just because an option has a short name. A short
  cluster can contain zero-value flags, counters, and eligible bare optional
  options; unknown or value-taking cluster members reject the whole cluster.
- Positional values bind in declaration order. A final `IReadOnlyList<T>`
  positional collects the remaining positional values; it can require one or
  more, or allow none. Generated list positionals require at least one by
  default; set `[CliArgument(MinimumValues = 0, MaximumValues = -1)]` to allow
  an empty rest list. It must be the last positional. Use `--` when a
  positional value starts with an option prefix. Generated scalar
  positionals require one value by default; `MinimumValues = 0` makes one
  optional. The C# `required` modifier supports generated binding; the
  `MinimumValues` setting controls how many command-line values are required.
  An optional positional must not come before a required one.

```sh
dotnet run --project examples/14-ShortOptions/Declarative -- -vvaf
dotnet run --project examples/03-Values/Declarative -- show -c 3 --enabled -- -Ada
```

See the [Short options example](examples/14-ShortOptions/README.md) for
counting and clusters, and the [Values example](examples/03-Values/README.md)
for named and positional values.

## Convert values to useful C# types

Built-in converters include strings, characters, booleans, fixed-width
integer types, `Half`, `float`, `double`, `decimal`, enums, nullable values,
`Guid`, `Uri`, `Version`, `IPAddress`, `FileInfo`, `DirectoryInfo`, and
date/time types such as `DateOnly`, `TimeOnly`, `DateTimeOffset`, and
`TimeSpan`. Formats are deliberately strict: enum names are case-sensitive,
dates use documented ISO-like forms, and numeric parsing is invariant by
default. A host can opt into a numeric culture to change the decimal
separator; it does not enable grouping or otherwise relax the accepted
formats. The [Built-in types example](examples/12-BuiltInTypes/README.md)
lists every built-in type and its accepted input format.

Path types represent lexical paths; conversion does not check the filesystem
or create anything. URI conversion checks URI syntax but does not authorize,
connect to, or fetch the address. Types without a built-in converter need an
explicit converter; `DateTime` and `Rune`, for example, are not built in.
A converter can be registered for a type, attached to
one option or argument, or supplied by the host. A definition-specific
converter takes precedence over a type-level registration. Custom C# unions
are supported through explicitly registered, ordered case conversions; the
first successful case wins. The
declarative API can put `[CliConverter<TProvider>]` on a type to register a
provider for that type, or on an option/argument property to override just
that definition. Explicit models can register converters on the root builder
or pass one to an individual definition. Provider methods are statically
referenced; converters do not discover or activate types at runtime.

```sh
dotnet run --project examples/12-BuiltInTypes/Declarative -- time --date 2026-11-22 --time 16:30:45 --timestamp 2026-11-22T16:30:45Z --duration 00:01:00
dotnet run --project examples/13-CustomConverters/Declarative -- --code B-42 --mask 0xFF --count 10 B-9
```

See the [Built-in types example](examples/12-BuiltInTypes/README.md) for
supported formats and nullable, collection, and union values. The [Custom
converters example](examples/13-CustomConverters/README.md) contrasts type
registration with an option-specific override.

## Set defaults, requiredness, and validation

Requiredness, default values, and an option's bare behavior are separate
choices. A default is used when an eligible option is absent; it does not
satisfy a required occurrence. A bare optional option uses its separately
declared bare value or factory. Generated declarations support a nullable
bare value; explicit `OptionDefinition` instances can use a constant or
factory as well. A factory is evaluated at most once per definition per
parse, only when needed; the application controls whether its result is a
fresh mutable object.

Values retain their source and state. `CliValue<T>` and
`ParseResult.GetOptionValue<T>` let handlers distinguish an unavailable value
from an available null or default, check whether it was absent, bare, or
supplied with a value, and inspect its origin (`Absent`, `Default`,
`Environment`, or `Explicit`) and supplying argument-token indices.

Built-in validators cover inclusive numeric and temporal bounds, string
length, collection count, nonempty values, and case-sensitive allowed-value
sets. The explicit API exposes these through `CliValidators` helpers such
as `Minimum`, `Maximum`, `Range`, `Nullable`, `StringLength`,
`CollectionLength`, `NotEmpty`, `NotEmptyCollection`, `AllowedValues`, and
`Each`; generated declarations have validation attributes for the same
common rules. Applications can add typed validators with `Provider` or
`[CliValidator<TProvider>]`, and add cross-value validation through
`CommandBuilder.AddCrossValidator` or `[CliCrossValidator]`. Allowed-value
sets can feed both help and completion. Conversion or validation failure
prevents handler dispatch; a failed value is never replaced by a default.

For example, a generated option can combine a default with a range:

```csharp
[CliOption]
[CliRange(1, 50)]
public int Limit { get; init; } = 10;
```

Collection results are read-only and stored per parse. Typed value access
requires a validated parse; an invalid result exposes diagnostics and
unmatched tokens, not partially converted values.

```sh
dotnet run --project examples/05-Validation/Declarative -- --tag=ok
dotnet run --project examples/05-Validation/Declarative -- --tag=ok --limit=21
```

See the [Validation example](examples/05-Validation/README.md) for scalar,
item, collection, and cross-value validation. The [Option sources
example](examples/15-OptionSources/README.md) shows value provenance.

## Show help and useful errors

Standard help provides `--help`, `-h`, and `--help-tree`. Generated host
entry points install standard help; an explicitly built `CommandModel` can
request it with `includeStandardHelp: true`. Help describes the selected
command, option spellings, positional order, defaults that are safe to show,
and visible child commands. Tree help displays the visible hierarchy or the
selected command's subtree.

Help can be customized through command descriptions, option groups,
visibility settings, XML documentation, and inert command examples. XML
summaries and remarks provide default descriptions; explicit attribute
values override them. Generated help can include shell code examples from
XML documentation; other XML example text remains documentation. The
generator also supports XML line breaks, lists, code blocks and links in
descriptions, and exposes sanitized structured metadata to custom renderers.
An option or positional's `<value>` supplies its description when `<summary>`
is absent, `<inheritdoc>` can reuse compilation-provided documentation, and
`<include>` can reuse enrolled project-local XML files.
The [XML documentation guide](docs/xml-documentation.md) describes
the supported syntax and its limitations. The
explicit `CommandBuilder.AddExample` method adds a single-line help example.
A standalone `$0` in a help example can be replaced with the executable
display name. Examples are display text: they are never parsed or run. Hosts
can replace help and tree renderers and choose output writers.
`IsHidden` controls discoverability in help and completion, not whether an
input is accepted. `IsSensitive` suppresses values, defaults, allowed values,
and completion candidates, but does not hide the option name. Help does not
run handlers, converters, defaults, or validators. A valid help request
bypasses missing values and ordinary value validation, but malformed
structure and unknown options remain errors. A true `--help` and true
`--help-tree` together are a conflict, not a request for both formats.

Parse results expose structured diagnostics and token positions. The default
formatter offers up to five suggestions for a close visible command or option
name. Unexpected positional text can be included in bounded, escaped
diagnostics; hosts can disable it when output may contain secrets or be
logged. `CliLimits` lets a model set bounds for argument count, token and
total input length, command depth, model size, and diagnostic count; exceeding
a limit is an explicit failure, not a partial success.

```sh
dotnet run --project examples/06-HelpAndErrors/Declarative -- --help
dotnet run --project examples/06-HelpAndErrors/Declarative -- --cont=4
dotnet run --project examples/11-XmlDocumentation/Declarative -- item add --help
```

See [Help and errors](examples/06-HelpAndErrors/README.md) for diagnostics and
suggestions, and [XML documentation](examples/11-XmlDocumentation/README.md)
for generated help descriptions and invocation examples.

## Reuse option groups and control their scope

OptionPacks group related options for reuse across commands. A pack can
contain nested packs, typed values, and help-group metadata. Generated packs
are partial classes marked `[CliOptionPack]` with `[CliOption]` properties;
their nested pack dependencies are declared by type. The explicit API uses
`OptionPackBuilder` and inclusion keys. Generated pack summaries and remarks
can supply the help-group title and description. Pack values belong to each
invocation and do not leak across parses. Pack constructors compose declared
packs; they are not general dependency injection.

Including a pack does not make its options global. Options are local to their
declaring command by default. `OptionScope.Inherited` explicitly makes an
option visible on that command and its descendants; a root option with this
scope is the global-option pattern. Once the owner command is selected, the
inherited option can appear before or after child-command words. The child
handler reads the owning option through the invocation context; the value is
not copied onto the child.

For example, inject a reusable pack into a command:

```csharp
[CliOptionPack]
partial class NetworkOptions
{
    [CliOption]
    public required string Endpoint { get; init; }
}

[CliCommand(IsRoot = true)]
partial class AppCommand(NetworkOptions network)
{
    [CliHandler]
    void Run() => Console.WriteLine(network.Endpoint);
}
```

To make a root option visible to descendants, declare its scope explicitly:

```csharp
[CliOption(Scope = OptionScope.Inherited)]
public string? Environment { get; init; }
```

```sh
dotnet run --project examples/08-OptionPacks/Declarative -- fetch --endpoint https://example.test --retries 2
dotnet run --project examples/07-OptionScope/Declarative -- --environment=dev show --brief
```

See [Option packs](examples/08-OptionPacks/README.md) and
[Option scope](examples/07-OptionScope/README.md) for composition and
inherited-option placement.

## Read option values from the environment

Environment binding is disabled unless the host enables it. Once enabled,
each option can inherit the host policy, opt in, or opt out. By default the
variable name combines a prefix (the normalized root command name unless
configured otherwise) with the canonical long option name; hyphens become
underscores and letters are uppercased. An option can instead specify a full
variable name. A short-only option needs an explicit name.

The selected prefix and canonical long option name are normalized by
uppercasing and replacing hyphens with underscores. The precedence is
declared default, environment value, then explicit command
line value. A valid environment value can satisfy requiredness. For
collections, environment values use CSV with a configurable delimiter and
quoted-field escaping, preserving empty fields; this is separate from
command-line collection syntax.
An explicit command-line collection replaces, rather than appends to, the
environment collection. When an option is explicitly supplied on the command
line, its environment variable is not read. If host environment binding is
enabled, help can show eligible variable names but never their values.
Environment binding is part of invocation, not direct `CliParser.Parse`,
help, or completion.

For example, configure the host with
`new CliHostOptionsBuilder().WithEnvironmentVariables(enabled: true, prefix: "MY_APP").Build()`.
Then an ordinary `--log-level` option reads `MY_APP_LOG_LEVEL`; setting
`EnvironmentVariableName = "SERVICE_ENDPOINT"` on an option uses that full
name instead and does not add the prefix.

```csharp
[CliOption(EnvironmentVariableName = "SERVICE_ENDPOINT")]
public CliValue<string?> Endpoint { get; init; }
```

```sh
SOURCE_REGION=west dotnet run --project examples/15-OptionSources/Declarative -- --profile local
```

See the [Option sources example](examples/15-OptionSources/README.md) for
default, environment, and explicit origins. The [File utilities
example](examples/00-FileUtilities/README.md) also uses environment-backed
settings.

## Run directives before a command

Directives are opt-in, root-registered actions using bracket syntax such as
`[notice]` or `[audit:code 0x0F]`. Values are bare and bind in declaration
order; they are not named options. A directive can span multiple argument
tokens. It must appear before the first child command, positional value, or
`--`. Register a directive as a root method or standalone generated directive
class, or use `DirectiveBuilder` in the explicit API. Repeated directives
run in command-line order before the command handler.

All directive input is validated before any directive runs. A valid directive
can continue or stop with an exit code, including zero. For integer-returning
handlers, zero means continue and nonzero means stop; `DirectiveResult`
provides explicit continue/stop results. Valid directives also run before
ordinary help or input-error handling, so use a normal option for values
needed by the command handler. The opt-in `[debug]` directive waits for an
attached debugger but does not launch one.

For example, add a directive method to a generated root command with a
parameterless constructor:

```csharp
[CliDirective("notice")]
int Notice() { Console.WriteLine("Notice"); return 0; }
```

```sh
dotnet run --project examples/10-Directives/Declarative -- '[notice]' run
dotnet run --project examples/13-CustomConverters/Declarative -- '[audit:B-7' '0x0F]' --code B-42 --mask 0xFF --count 10 B-9
```

See [Directives](examples/10-Directives/README.md) and
[Custom converters](examples/13-CustomConverters/README.md) for generated
and explicit directive definitions.

## Offer command and value completion

The shell-independent `CompletionService` accepts logical argument tokens
and a cursor position, then offers visible command, option, positional, and
value candidates with replacement ranges. Applications can register
asynchronous value providers; providers receive bounded, non-sensitive
context and a cancellation token. Providers can be attached to a specific
option or positional definition. Allowed-value validators also supply
candidates. A custom converter runs during completion only if it is marked
completion-safe. Hosts with a raw command-line string can use
`CompletionRequest.ParseCommandLine`; it decodes a bounded quote-and-escape
grammar but does not implement full shell parsing or expansion.

The optional completion directive can print registration scripts for Bash,
Zsh, Fish, and PowerShell, or handle shell completion requests. These
adapters support a bounded quote-and-escape syntax, not full shell grammar:
they do not expand variables, execute input, or support every shell-specific
form or mid-word replacement. Bash, Zsh, and Fish also require `base64`;
Bash requires version 4 or later. A provider or adapter failure is reported,
not silently presented as an empty successful result.

To opt a generated root into shell completion:

```csharp
return CliInvoker.RunAsync<AppCommand>(
    args, [PredefinedDirectives.CreateCompletion("app")]);
```

```sh
dotnet run --project examples/09-Completion/Declarative -- --demo-completion
dotnet run --project examples/09-Completion/Declarative -- '[completion:bash]'
```

See the [Completion example](examples/09-Completion/README.md) for the core
engine and shell registration. The [Validation example](examples/05-Validation/README.md)
shows allowed-value suggestions.

## Run handlers and control errors

Handlers run only after input has parsed and validated. Generated handlers
can return `void`, `int`, `Task`, `Task<int>`, `ValueTask`, or
`ValueTask<int>`; asynchronous handlers are awaited, and `async void` is not
supported. The explicit `CommandBuilder` API has matching synchronous and
task/value-task handler registrations. `CliInvoker.Run` is for synchronous
command trees, and `RunAsync` supports both synchronous and asynchronous
handlers. Both accept caller-supplied argument tokens or default to the
current process arguments. The library passes cancellation to handlers but
does not install Ctrl+C handling or terminate the process.

Host options control help and diagnostic writers, renderers, non-handler exit
codes (2 for invalid input, 1 for no handler, and 130 for cancellation by
default), converters, syntax, numeric culture, and environment binding.
Prefer `CliHostOptionsBuilder` to compose immutable settings snapshots; the
constructors and service factory remain supported for source compatibility.
High-level `Run` and `RunAsync` can map selected exception types to
nonzero exit codes and safe messages; the most-specific matching type wins.
Unmapped exceptions propagate. The default renderer prints only the mapped
safe message. A custom exception renderer receives the original exception
and is responsible for redacting it. Low-level `InvokeAsync` returns an
invocation result and does not apply these exception mappings. Direct
`CliParser.Parse` parses only the supplied argument vector; it does not read
environment variables.

For application dependencies, pass an `IServiceProvider` to `CliHostOptions`
or `CliHostOptionsBuilder.WithServices`. A handler receives the same
per-invocation host configuration through `CommandInvocationContext`, including
`StandardOutput`, `StandardError`, `CancellationToken`, and typed service
lookups. Providers and writers are caller-owned; the library does not dispose
or share them across invocations. This keeps declarative binding, parsing,
help, and dispatch while avoiding static or ambient invocation state.
Generated command constructors and `[CliHandler]` methods can receive typed
services automatically, marked with `[FromService]` or the standard MVC
`[FromServices]` attribute when preferred. Use the standard
`FromKeyedServicesAttribute("stdout")` or `("stderr")` parameter form for the
configured writers, or supply exact custom names for a caller-owned
`IKeyedServiceProvider`, such as the standard Microsoft DI provider.

Common handler and host variants:

- **Synchronous generated handler:** return an exit code, or use `void` for
  success.

  ```csharp
  [CliHandler]
  int Run() => 0;
  ```

- **Asynchronous generated handler:** accept the caller's cancellation token.
  `Task`, `Task<int>`, `ValueTask`, and `ValueTask<int>` are supported.

  ```csharp
  [CliHandler]
  async Task<int> Run(CancellationToken token)
  {
      await Task.Delay(1, token);
      return 0;
  }
  ```

- **Explicit handler:** use the invocation context and cancellation token.

  ```csharp
  CommandBuilder root = new CommandBuilder("app")
      .SetHandler((context, token) => { context.StandardOutput.WriteLine("Ready"); return 0; });
  CommandModel model = CommandModel.Create(root, includeStandardHelp: true);
  ```

- **Run the application:** use `Run` only for an entirely synchronous tree;
  `RunAsync` also handles synchronous trees. Pass the original `args`.

  ```csharp
  int exitCode = CliInvoker.Run<AppCommand>(args);
  int asyncExitCode = await CliInvoker.RunAsync<AppCommand>(args, cancellationToken: token);
  int manualExitCode = await CliInvoker.RunAsync(model, args, cancellationToken: token);
  ```

- **Signal an expected failure:** throw an exit-code exception with a safe
  message from a handler.

  ```csharp
  throw new CliExitCodeException(65, "The operation cannot be completed.");
  ```

- **Configure errors and output:** map exception types centrally and, if
  needed, replace the renderer without exposing the original exception.

  ```csharp
  CliHostOptions options = new CliHostOptionsBuilder()
      .WithStandardError(errorWriter)
      .MapException<IOException>(74, "The file is unavailable.")
      .WithExceptionRenderer(context => "Error: " + context.Result.SafeMessage)
      .Build();
  int exitCode = await CliInvoker.RunAsync<AppCommand>(args, options);
  ```

- **Use invocation-local services:** supply a caller-owned provider and
  request services and the configured writer in a generated handler.

  ```csharp
  CliHostOptions options = new CliHostOptionsBuilder().WithServices(services).Build();
  int exitCode = await CliInvoker.RunAsync<AppCommand>(args, options);
  ```

  ```csharp
  [CliHandler]
  void Run(CommandInvocationContext context, [FromService] GreetingService greeting,
      [FromKeyedServices("stdout")] TextWriter output)
      => output.WriteLine(greeting.Create("Ada"));
  ```

  Explicit handlers can instead use `context.GetRequiredService<GreetingService>()`,
  `context.StandardOutput`, and `context.CancellationToken`.

```sh
dotnet run --project examples/16-ExceptionHandling/Declarative -- --scenario=missing
dotnet run --project examples/18-InvocationHostServices/Declarative -- Ada
```

See the [Exception handling example](examples/16-ExceptionHandling/README.md)
for direct exit errors, central mappings, and a custom renderer. See the
[Invocation host services example](examples/18-InvocationHostServices/README.md)
for invocation-local writers, cancellation and application services.

## Dispatch one executable to multiple commands

Multicall dispatch selects a root by the invoked executable's filename;
root aliases work as executable names too. An explicit route can map another
name, such as a symlink, to a full child-command path without declaring a
second root or changing the argument tokens. Every route is validated before
dispatch, and an unmatched executable name has no fallback route.

`CliInvoker.DispatchMulticallAsync` uses the basename of
`CliHostOptions.ExecutableName` (process argument zero by default). Executable
matching is exact on Unix. On Windows, matching ignores case and a trailing
`.exe`; command path segments remain case-sensitive. The library uses the
invoked symlink name, not the resolved binary path.

For example, expose two generated roots and map a third executable name to
a child command, assuming `AppCommand` defines the `app child` path:

```csharp
return CliInvoker.DispatchMulticallAsync(
    [AppCommand.CreateModel(includeStandardHelp: true), OtherCommand.CreateModel(includeStandardHelp: true)],
    routes: [new CliMulticallRoute("short-name", ["app", "child"])],
    arguments: args);
```

```sh
dotnet publish examples/17-Multicall/Declarative -c Release -r linux-x64 \
  -p:PublishAot=false -p:PublishTrimmed=true -p:SelfContained=true \
  -o artifacts/multicall-declarative
cd artifacts/multicall-declarative
ln -s multicall-declarative smurf
./smurf Ada
```

See the [Multicall example](examples/17-Multicall/README.md) for root
aliases, mapped child paths, and its Manual counterpart.

## Publish trimmed or as NativeAOT

The Roslyn generator runs at build time; a generated application does not
need it at runtime. An application can also use the explicit model without
referencing the generator. Generated and explicit applications have been
published and run with trimming and NativeAOT on Linux x64. Other operating
systems and processor architectures are not yet verified.

```sh
bash scripts/verify-aot.sh
```

See the [Commands example](examples/02-Commands/README.md) and [AOT feature
specification](https://github.com/mauve/Mauve.Cli/blob/1a9bf3e62498513145da5e4f7bb7582dfc25399b/docs/Requirements/FEAT-13-NativeAot-And-Trimming.md) for the
support check.

## Try a complete sample application

The [File utilities example](examples/00-FileUtilities/README.md) combines
commands, aliases, typed values, validation, converters, environment binding,
help, directives, completion, safe errors, and multicall dispatch. Copying
changes files by default; use `--dry-run` to preview:

```sh
dotnet run --project examples/00-FileUtilities/Declarative -- copy ./README.md ./copy.md --dry-run
```
