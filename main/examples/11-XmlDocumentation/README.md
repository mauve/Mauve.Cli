# 11 - XML documentation and help examples

> Source code: [examples/11-XmlDocumentation](https://github.com/mauve/Mauve.Cli/tree/7694ba0315bcc5ca9f1983fa17a709f51040e249/examples/11-XmlDocumentation)

The declarative application derives help metadata from XML comments. The manual
application builds equivalent descriptions, structured nodes, handler metadata,
and `AddExample` entries. Neither writes todo data or contacts services.

```sh
dotnet run --project examples/11-XmlDocumentation/Declarative -- --help
dotnet run --project examples/11-XmlDocumentation/Declarative -- item add --help
dotnet run --project examples/11-XmlDocumentation/Manual -- item add --help
dotnet run --project examples/11-XmlDocumentation/Declarative -- item add --text "Buy milk" work
```

Command `<summary>` and `<remarks>` become short and long descriptions.
Option and positional `<summary>` becomes their description. Pack `<summary>`
becomes its title and `<remarks>` its description. Explicit attribute arguments
win, including empty text or null; `--dry-run` therefore displays
`Attribute description wins.` rather than its XML description.
If an option or positional has no `<summary>`, its `<value>` is used instead.
See the [XML documentation guide](../../docs/xml-documentation.md) for
supported inline tags, lists, and current limitations.

The root summary comes from the enrolled `Declarative/docs.xml` file via
`<include>`. The item command inherits its summary from `IItemDocumentation`. The add
command demonstrates paragraphs, inline code, a line break, a link, a bullet
list, a multiline code block and a related reference. Its handler's summary and
return description are separate structured metadata: custom renderers can
inspect `HelpDocument.HandlerDocumentation`, but built-in help omits them.
The manual version constructs the equivalent `CliDocumentation` nodes and
derives its long description with `GetText`.

One invocation per `<example><code>...</code></example>` is a shell example by
default. `language="shell"` states this explicitly. Other languages, including
the example's `language="csharp"` block, stay in XML documentation and do not
appear in help. Multiline C# blocks are fine; shell blocks contain one
nonempty line, optionally surrounded by documentation indentation.

The nested add command's help contains:

```text
Usage: <actual-executable> item add [OPTIONS] [category]

  Add a todo item.

  Attribute metadata overrides XML text when both are present.
  Use --dry-run to preview.
  Consult the guide.

  - work: Work tasks.
  - home: Personal tasks.

      var item = "Buy milk";
      Console.WriteLine(item);

Examples:
  todo item add --text AAA
  <actual-executable> item add --text "Buy milk" work
```

The `add` prefix acquires the missing canonical ancestors automatically.
Standalone `$0` is only the binary name from process argv zero, not a declared
application command. The second example is authored as
`$0 add --text "Buy milk" work`; expansion inserts `item` between the binary
and `add`. The actual executable value depends on the launch method. In
examples, an executable longer than 30 characters is displayed as `.../`
followed by its final path component.
`CliHostOptions(executableName: "todo-cli")` provides an explicit display name;
direct `HelpDocument.Create` uses the root label as its fallback.

Existing OptionPack behavior is unchanged: the Output group appears in root
help, and its explicitly inherited `--verbose` option also appears in child
help. Examples are inert display text, not executable shell scripts.
