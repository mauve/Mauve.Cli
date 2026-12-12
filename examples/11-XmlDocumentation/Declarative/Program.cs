using System;
using System.Threading.Tasks;
using Mauve.Cli.Declarations;
using Mauve.Cli.Definitions;
using Mauve.Cli.Invocation;

namespace XmlDocumentation.Declarative;

/// <summary>Manage todo items.</summary>
/// <remarks>Help metadata and invocation examples come from XML comments.</remarks>
/// <example><code>$0 --help</code></example>
[CliCommand("todo", IsRoot = true)]
[CliChild<ItemCommand>]
internal sealed partial class TodoCommand(OutputPack output)
{
    public OutputPack Output { get; } = output;
}

/// <summary>Work with todo items.</summary>
internal interface IItemDocumentation
{
}

/// <inheritdoc cref="IItemDocumentation"/>
/// <include file="docs.xml" path="/doc/member[@name='item']/*"/>
[CliCommand]
[CliChild<AddCommand>]
internal sealed partial class ItemCommand : IItemDocumentation
{
}

/// <summary>Add a todo item.</summary>
/// <remarks>
/// Attribute metadata overrides XML text when both are present.
/// <para>Use <c>--dry-run</c> to preview.<br/>Consult the <a href="https://example.com/todo">guide</a>.</para>
/// <list type="bullet">
/// <item><term>work</term><description>Work tasks.</description></item>
/// <item><term>home</term><description>Personal tasks.</description></item>
/// </list>
/// <code language="csharp">
/// var item = "Buy milk";
/// Console.WriteLine(item);
/// </code>
/// </remarks>
/// <seealso href="https://example.com/todo"/>
/// <example><code>add --text AAA</code></example>
/// <example><code language="shell">$0 add --text "Buy milk" work</code></example>
/// <example><code language="csharp">
/// CommandModel model = TodoCommand.CreateModel();
/// </code></example>
[CliCommand]
internal sealed partial class AddCommand
{
    /// <summary>The text of the new item.</summary>
    [CliOption(IsRequired = true)]
    public required string Text { get; init; }

    /// <summary>This XML description is overridden.</summary>
    [CliOption(Description = "Attribute description wins.")]
    public bool DryRun { get; init; }

    /// <value>An optional category for the item.</value>
    [CliArgument(MinimumValues = 0)]
    public string? Category { get; init; }

    /// <summary>Writes the selected item.</summary>
    /// <returns>A successful exit code.</returns>
    [CliHandler]
    internal int Run()
    {
        string category = Category ?? "(none)";
        Console.WriteLine($"Add: {Text}; category: {category}; dry run: {DryRun}");
        return 0;
    }
}

/// <summary>Output</summary>
/// <remarks>Shared output options.</remarks>
[CliOptionPack]
internal sealed partial class OutputPack
{
    /// <summary>Enable verbose output.</summary>
    [CliOption(Scope = OptionScope.Inherited)]
    public bool Verbose { get; init; }
}

internal static class Program
{
    private static Task<int> Main(string[] args) => CliInvoker.RunAsync<TodoCommand>(args);
}
