# XML documentation in generated help

The source generator reads XML documentation at build time for declarative
commands, options, positional arguments and option packs. It emits structured
metadata, ordinary model descriptions and example strings; it does not read
XML at runtime.
The [XML documentation example](../examples/11-XmlDocumentation/README.md)
shows generated and explicit models.

## Metadata sources

| Declaration | XML source | Model metadata |
| --- | --- | --- |
| `[CliCommand]` | `<summary>` / `<remarks>` | Description / LongDescription |
| `[CliOption]` or `[CliArgument]` property | `<summary>`, otherwise `<value>` | Description |
| `[CliOptionPack]` | `<summary>` / `<remarks>` | Title / Description |

An explicitly supplied attribute value takes precedence, including `""` or
`null`. An empty `<summary>` also takes precedence over `<value>`. Without
either element, the inferred metadata is `null`.

```csharp
/// <summary>Manage reports.</summary>
/// <remarks>Generate a report.<para>Use --help for the available options.</para></remarks>
[CliCommand("reports", IsRoot = true)]
public partial class ReportsCommand
{
    /// <value>Path to the report.</value>
    [CliOption]
    public string? Output { get; init; }
}
```

Illustrative help excerpt:

```text
  Manage reports.

  Generate a report.
  Use --help for the available options.

Options:
  --output <value>  Path to the report.
```

## Text and formatting

The generator preserves recognized tags in immutable structured metadata and
derives plain-text descriptions from that metadata. Whitespace inside each
description line is normalized. XML entities such as `&amp;` and `&lt;` are
decoded.

| Syntax | Result in a description |
| --- | --- |
| `<para>text</para>` | Text separated by line breaks |
| `<br/>` | A line break |
| `<list type="bullet">` | Entries prefixed with `-` |
| `<list type="number">` | Entries prefixed with `1.`, `2.`, and so on |
| `<list type="table">` | Header and items as separate lines |
| `<term>` and `<description>` in a list entry | `term: description` |
| `<c>`, `<b>`, `<i>`, `<u>` and `<tt>` | Child text without styling |
| `<code>` | A separate indented block with relative indentation and line breaks preserved |
| `<see>`, `<seealso>`, `<paramref>`, `<typeparamref>` and `<a>` | Child text, or the first available `langword`, `name`, `cref`, or `href` attribute |
| Other nested tags | Child text without special formatting |

For a `cref` fallback, Roslyn's documentation ID prefix, such as `T:`, is
removed. Link targets are displayed as inert text when there is no label; they
are not opened. A top-level `<seealso>` or method-specific tag such as
`<returns>`, `<param>`, or `<exception>` does not become a help section.

The recognized top-level sections are `<summary>`, `<remarks>`, `<value>`,
`<returns>`, `<param>`, `<typeparam>`, `<exception>`, `<safety>`,
`<example>`, and `<seealso>`. Their `name`, `cref`, `href`, `langword`,
`language`, and list `type` attributes are retained where applicable. These
sections remain separate; the built-in renderer does not add parameter,
return, exception, safety, non-shell example, or related-reference sections.
Unknown nested tags contribute their child text without gaining a typed
node. `<tt>` is supported for compatibility even though it is deprecated.

```csharp
/// <remarks>
/// Choose an output format:
/// <list type="bullet">
///   <item><term>text</term><description>Human-readable output.</description></item>
///   <item><term>json</term><description>Machine-readable output.</description></item>
/// </list>
/// More information: <see href="https://example.com"/>.
/// </remarks>
```

Illustrative help excerpt:

```text
  Choose an output format:

  - text: Human-readable output.
  - json: Machine-readable output.

  More information: https://example.com.
```

Help projection removes terminal control and bidi-control characters before
display. Text is wrapped to the configured help width; no ANSI or Markdown
formatting is interpreted.

## Shell examples

Each `<example><code>...</code></example>` on a command is an invocation
example if the code element has no `language`, or has `language="shell"`
(case-insensitive). A shell example must contain one nonempty line and no
nested elements. Other languages remain documentation and are not added to
help. Multiple shell examples keep their order.

```csharp
/// <example><code>$0 --help</code></example>
/// <example><code language="shell">reports --output report.txt</code></example>
/// <example><code language="csharp">new ReportsCommand();</code></example>
```

Illustrative help excerpt with `reports` as the executable name:

```text
Examples:
  reports --help
  reports --output report.txt
```

Examples are inert display text, never executed. Standalone `$0` denotes the
displayed executable name; help can add missing canonical command ancestors.
See the [example tutorial](../examples/11-XmlDocumentation/README.md) for
details.

## Structured metadata

Generated commands, options, arguments and packs expose a `Documentation`
property containing immutable `CliDocumentation` sections. The section and
node kinds include summaries, remarks, values, examples, member sections,
lists, formatting and references. `CliDocumentation.GetText` flattens the
first section of a requested kind using the same rules as generated
descriptions.

Explicit models can construct `DocumentationNode` trees and assign
`CliDocumentation` to builders and definitions. Their existing description
properties remain independent and should also be supplied when needed.
`HelpDocument` exposes a sanitized structured projection for custom
renderers; documentation for sensitive options and arguments is suppressed.
Command handlers have separate `HandlerDocumentation` metadata on the
builder, definition and help projection; their member sections and examples
are not added to built-in command help.
Only HTTP(S), mail and relative link targets are retained. The built-in text
renderer renders structured command summaries and remarks, including nested
lists and code blocks, when they match their plain-text descriptions. An
explicit description override wins. Additional member sections are not
rendered.

For an explicit model, construct the same metadata without XML:

```csharp
using Mauve.Cli.Definitions;
using Mauve.Cli.Documentation;

CliDocumentation docs = new([
    new DocumentationNode(DocumentationNodeKind.Summary, children: [
        new DocumentationNode(DocumentationNodeKind.Text, text: "Manage reports.")
    ])
]);
CommandBuilder command = new("reports") {
    Documentation = docs,
    Description = docs.GetText(DocumentationNodeKind.Summary)
};
```

Illustrative help excerpt:

```text
  Manage reports.
```

`DocumentationNode` and `CliDocumentation` copy their input collections.
They contain inert data and use no runtime XML reader or reflection. A custom
renderer should consume the sanitized `HelpDocument` projection rather than
raw model metadata: control and bidi characters are removed, sensitive option
and argument documentation is withheld, and unsafe links are discarded.

## Inherited documentation

Use `<inheritdoc/>` on a command or option/argument property to reuse
documentation from an overridden member, a base type, or an implemented
interface. More specific base declarations precede their ancestors, and base
declarations precede interfaces. Local XML elements override inherited
elements with the same tag and `name` or `cref`.

You can select a source with `cref` and filter its XML using `path`:

```csharp
/// <summary>Show status.</summary>
/// <remarks>Report the current state.</remarks>
public interface IStatus { }

/// <inheritdoc cref="IStatus" path="/remarks"/>
/// <summary>Status command.</summary>
[CliCommand("status", IsRoot = true)]
public partial class StatusCommand : IStatus { }
```

Illustrative help excerpt:

```text
  Status command.

  Report the current state.
```

An inline `<inheritdoc/>` inserts the contents of the corresponding inherited
element. The generator limits inheritance depth, processed nodes and XML size;
cycles, missing sources, invalid paths and empty selections report `MCLI002`.

## Limitations and errors

### Included documentation

Enable XML documentation parsing and enroll each included `.xml` file in the
project:

```xml
<PropertyGroup>
  <GenerateDocumentationFile>true</GenerateDocumentationFile>
</PropertyGroup>
<ItemGroup>
  <AdditionalFiles Include="docs/commands.xml" />
</ItemGroup>
```

```csharp
/// <include file="docs/commands.xml" path="/doc/command/*"/>
[CliCommand("reports", IsRoot = true)]
public partial class ReportsCommand { }
```

If `docs/commands.xml` contains
`<doc><command><summary>Manage reports.</summary></command></doc>`, an
illustrative help excerpt is:

```text
  Manage reports.
```

The path is relative to the source file; a nested include is relative to its
containing XML file. Each file must be enrolled, be inside the project, and
have no symlink or reparse-point components below the project root. XPath
must select XML nodes. Missing, duplicate, malformed, oversized, cyclic,
outside-project, symlinked or unenrolled inputs report `MCLI002` and suppress
generation. Ambiguous identical include declarations in partial files in
different directories also fail rather than choosing a directory.

The generator package supplies build-transitive assets that snapshot enrolled
XML inputs into the intermediate output directory and track their content for
rebuilds. The build host, project and intermediate directory must be trusted
and protected against untrusted writers; hash checks do not make a hostile
build directory a sandbox. Project references to the generator instead of the package must
explicitly import its `.props` and `.targets`, as the
[example project](https://github.com/mauve/Mauve.Cli/blob/2a2ec7a76d16eb9ca5a3d53cb886f621878c3be2/examples/11-XmlDocumentation/Declarative/XmlDocumentation.Declarative.csproj)
does. Snapshots on Unix are owner-only; on Windows they inherit the
intermediate directory's ACL. Ensure that directory is appropriately protected.
Linux is tested; Windows and macOS include handling is not yet verified.
The generator reads only verified snapshots and does not access the network.
The C# compiler's separate XML documentation emission can process its own
includes independently of these generator restrictions; do not rely on the
generator as a sandbox for compiler or other build tasks.

### Other limitations

Other top-level documentation tags do not automatically become CLI descriptions.
The explicit model uses its own builder and definition metadata; it does not
parse XML comments.

Documentation must be well-formed XML. DTDs and external entity resolution
are prohibited. Invalid XML or an invalid shell example reports `MCLI002` and
prevents generation of the affected root. Check the declaration's XML and
ensure each shell example is a single nonempty line without nested markup.
