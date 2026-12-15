# 02 - Commands

> Source code: [examples/02-Commands](https://github.com/mauve/Mauve.Cli/tree/0b5b812873adedc6787ded1ddff6f0608d307af9/examples/02-Commands)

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
