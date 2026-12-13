# Mauve.Cli

Mauve.Cli is a .NET library for building typed command-line applications.
Describe commands with C# attributes and use the source generator, or build
the command model directly in C#. Both approaches use the same parser and
runtime.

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

- [Features](FEATURES.md) — a user-facing guide to what the library can do,
  with runnable commands and links to the matching examples.
- [Examples](examples/README.md) — all example applications, each with
  Declarative and Manual versions.
- [Contributor guide](https://github.com/mauve/Mauve.Cli/blob/v1.0.0/CONTRIBUTING.md) — repository setup and development
  workflow.

Mauve.Cli is not yet published as a NuGet package. The examples can be run
directly from this repository checkout. Once published, install
`Mauve.Cli` for the explicit API, or `Mauve.Cli.Generators` for the
declarative API; the generator package includes a dependency on the matching
runtime version.
