# 02 - Commands

> Source code: [examples/02-Commands](https://github.com/mauve/Mauve.Cli/tree/0f9824e02c8b5cdfe36ef2b72360d5bfff4fd063/examples/02-Commands)

Both projects define `greet` (also `hi`) and `goodbye` subcommands with one
required name argument. They print the selected message and do not change
state, and register the built-in debug and completion directives.
The declarative version combines `[CliChild<GreetCommand>]` on the root
with `[CliParent<CommandsCommand>]` on the goodbye command.

```sh
dotnet run --project examples/02-Commands/Declarative -- hi Ada
dotnet run --project examples/02-Commands/Declarative -- --help-tree
dotnet run --project examples/02-Commands/Declarative -- goodbye --help-tree
dotnet run --project examples/02-Commands/Manual -- hi Ada
dotnet run --project examples/02-Commands/Declarative -- '[completion:bash]'
dotnet run --project examples/02-Commands/Manual -- '[completion:bash]'
```
