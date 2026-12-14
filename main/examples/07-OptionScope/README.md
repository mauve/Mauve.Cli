# 07 - Option Scope

> Source code: [examples/07-OptionScope](https://github.com/mauve/Mauve.Cli/tree/0f9824e02c8b5cdfe36ef2b72360d5bfff4fd063/examples/07-OptionScope)

Both command trees expose `--environment` only because it is explicitly
inherited from the root. The root-local `--root-only` option is not visible
after selecting `show`; `--brief` belongs only to that child:

```sh
dotnet run --project examples/07-OptionScope/Declarative -- --environment=dev show --brief
dotnet run --project examples/07-OptionScope/Manual -- show --environment=dev
dotnet run --project examples/07-OptionScope/Declarative -- --environment=dev --root-only show
dotnet run --project examples/07-OptionScope/Manual -- --root-only show --environment=dev
```

The inherited value is accepted before or after the child command and bound
once in the selected command. A root-local option supplied before descent is
reported as out of scope instead of being rebound on the child.

In the declarative tree, `GlobalOptions` is a constructor dependency of the
root, which owns its inherited option. The child reads a `CliValue<string>`
for the inherited definition through its invocation context's
`GetOptionValue<string>`; adding the pack to the child constructor would
instead declare a separate child-owned inclusion.
