# Examples

> Source code: [examples](https://github.com/mauve/Mauve.Cli/tree/8a40b1ff779d71efe91af6a9f03d61e6ad0a6744/examples)

Each example contains two small applications: `Declarative` uses generated
command declarations; `Manual` builds the model directly. Each folder has
commands to run both versions.

| Example | What it shows |
| --- | --- |
| [File utilities](00-FileUtilities/README.md) | A comprehensive file-tool application combining commands, typed options, validation, converters, environment binding, help, directives, completion, safe errors and multicall |
| [Hello](01-Hello/README.md) | A minimal command and handler |
| [Commands](02-Commands/README.md) | Child commands and aliases |
| [Values](03-Values/README.md) | Options and positional arguments |
| [Value shapes](04-ValueShapes/README.md) | Flags, optional values and collections |
| [Validation](05-Validation/README.md) | Conversion, defaults and validation |
| [Help and errors](06-HelpAndErrors/README.md) | Help, diagnostics and suggestions |
| [Option scope](07-OptionScope/README.md) | Inherited and local options |
| [Option packs](08-OptionPacks/README.md) | Reusable groups of options |
| [Completion](09-Completion/README.md) | Suggestions and shell registration |
| [Directives](10-Directives/README.md) | Custom and predefined directives |
| [XML documentation](11-XmlDocumentation/README.md) | XML-derived help metadata, attribute overrides and invocation examples |
| [Built-in types](12-BuiltInTypes/README.md) | Every built-in scalar, exact enum names, nullable values, collections and C# 15 unions |
| [Custom converters](13-CustomConverters/README.md) | Type-level providers, definition-local overrides, custom positionals and directive values |
| [Short options](14-ShortOptions/README.md) | Combined short options and explicitly counting options |
| [Option sources](15-OptionSources/README.md) | Inspect whether each option came from a default, environment variable or argv |
| [Exception handling](16-ExceptionHandling/README.md) | Direct exceptions, central mappings and a custom renderer with fluent host options |
| [Multicall binary](17-Multicall/README.md) | Symlink-name dispatch to separate roots or an explicitly mapped child command |
| [Invocation host services](18-InvocationHostServices/README.md) | Invocation-local writers, cancellation and application services |

The focused examples print results without changing files or contacting
services. **File utilities is the exception:** `copy` writes to the requested
destination by default; pass `--dry-run` to preview without writing. Its
README documents safe usage and test fixtures. The Commands pair also serves
as a representative trimmed and NativeAOT consumer; broader compatibility scenarios live in
`tests/Mauve.Cli.Aot.Tests`.
