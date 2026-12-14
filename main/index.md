# Mauve.Cli

Mauve.Cli is a .NET library for building typed command-line applications.
Describe commands with C# attributes and use the source generator, or build
the command model directly in C#. Both approaches use the same parser and
runtime.

📖 **Documentation:** <https://mauve.github.io/Mauve.Cli/> — guides, examples
and API reference for the latest release and every published version.

> [!IMPORTANT]
> **AI coding agents:** before writing or reviewing code that uses Mauve.Cli,
> read [`llms.txt`](https://mauve.github.io/Mauve.Cli/latest/llms.txt). It lists
> the rules for using the API as intended and links to the relevant guides.
> [`llms-full.txt`](https://mauve.github.io/Mauve.Cli/latest/llms-full.txt)
> contains the complete guides, example sources and a public API summary in a
> single file. Replace `latest` with a version, such as `1.1.0`, to match the
> package version you use. Each NuGet package also contains `llms.txt` for its
> exact version.

## Try a command

Run these examples from the repository root with the .NET 11 SDK:

```sh
dotnet run --project examples/01-Hello/Declarative
dotnet run --project examples/01-Hello/Manual
dotnet run --project examples/02-Commands/Declarative -- hi Ada
dotnet run --project examples/02-Commands/Declarative -- --help-tree
```

The first two run a minimal command using each API. The latter commands run a
child command by alias and display the command tree. See the [Commands
example](examples/02-Commands/README.md) for more.

## Define a command

With the generated API, declare the command, option, and handler in a C# type:

```csharp
using System;
using System.Threading.Tasks;
using Mauve.Cli.Declarations;

[CliCommand(IsRoot = true)]
public partial class GreetCommand
{
    [CliOption]
    public required string Name { get; init; }

    [CliHandler]
    private Task<int> Run()
    {
        Console.WriteLine($"Hello, {Name}!");
        return Task.FromResult(0);
    }
}
```

Or build a model directly and pass the program's argument tokens to the
parser:

```csharp
using System;
using Mauve.Cli.Definitions;
using Mauve.Cli.Parsing;

OptionDefinition name = new("--name", typeof(string), OptionArity.RequiredScalar, isRequired: true);
CommandModel model = CommandModel.Create(new CommandBuilder("greet").AddOption(name));
ParseResult result = new CliParser().Parse(model, ["--name", "Ada"]);

if (result.Outcome == ParseOutcome.Validated
    && result.TryGetOptionValue(name, out string? value))
{
    Console.WriteLine($"Hello, {value}!");
}
```

## Explore

- [Documentation site](https://mauve.github.io/Mauve.Cli/) — the guides below
  and the API reference, published for each release.
- [Features](FEATURES.md) — a user-facing guide to what the library can do,
  with runnable commands and links to the matching examples.
- [Examples](examples/README.md) — all example applications, each with
  Declarative and Manual versions.
- [XML documentation](docs/xml-documentation.md) — using XML comments for
  generated help.
- [Contributor guide](https://github.com/mauve/Mauve.Cli/blob/7694ba0315bcc5ca9f1983fa17a709f51040e249/CONTRIBUTING.md) — repository setup and development
  workflow.

## Install

Version 1.0.0 is available on NuGet.org for .NET 11. The next release will
also include a .NET 10 runtime asset. Install `Mauve.Cli` for the explicit API:

```sh
dotnet add package Mauve.Cli --version 1.0.0
```

For the declarative API, install the generator package instead; it depends
on the matching runtime version:

```sh
dotnet add package Mauve.Cli.Generators --version 1.0.0
```

The runtime package supports .NET 10 and .NET 11. Union declarations and
`RegisterUnion` require .NET 11 or later; union support is unavailable when
targeting .NET 10.

The generator depends on Roslyn 5.12 and requires the .NET 11 SDK. A .NET 10
consumer using the generator should build with that SDK and target `net10.0`.
C# 15 union syntax is not the default language version for a `net10.0` project;
this package does not support unions when targeting .NET 10.

The examples can also be run directly from this repository checkout.
