using System;
using System.Threading.Tasks;
using Mauve.Cli.Definitions;
using Mauve.Cli.Documentation;
using Mauve.Cli.Invocation;

namespace XmlDocumentation.Manual;

internal static class Program
{
    private static Task<int> Main(string[] args) => CliInvoker.RunAsync(CreateModel(), args);

    private static CommandModel CreateModel()
    {
        CliDocumentation addDocumentation = new(
        [
            new DocumentationNode(DocumentationNodeKind.Summary, children:
                [new DocumentationNode(DocumentationNodeKind.Text, text: "Add a todo item.")]),
            new DocumentationNode(DocumentationNodeKind.Remarks, children:
            [
                new DocumentationNode(DocumentationNodeKind.Text, text: "Attribute metadata overrides XML text when both are present."),
                new DocumentationNode(DocumentationNodeKind.Paragraph, children:
                [
                    new DocumentationNode(DocumentationNodeKind.Text, text: "Use "),
                    new DocumentationNode(DocumentationNodeKind.InlineCode, children:
                        [new DocumentationNode(DocumentationNodeKind.Text, text: "--dry-run")]),
                    new DocumentationNode(DocumentationNodeKind.Text, text: " to preview."),
                    new DocumentationNode(DocumentationNodeKind.LineBreak),
                    new DocumentationNode(DocumentationNodeKind.Text, text: "Consult the "),
                    new DocumentationNode(DocumentationNodeKind.Link, link: "https://example.com/todo", children:
                        [new DocumentationNode(DocumentationNodeKind.Text, text: "guide")]),
                    new DocumentationNode(DocumentationNodeKind.Text, text: ".")
                ]),
                new DocumentationNode(DocumentationNodeKind.List, listType: "bullet", children:
                [
                    new DocumentationNode(DocumentationNodeKind.Item, children:
                    [
                        new DocumentationNode(DocumentationNodeKind.Term, children:
                            [new DocumentationNode(DocumentationNodeKind.Text, text: "work")]),
                        new DocumentationNode(DocumentationNodeKind.Description, children:
                            [new DocumentationNode(DocumentationNodeKind.Text, text: "Work tasks.")])
                    ]),
                    new DocumentationNode(DocumentationNodeKind.Item, children:
                    [
                        new DocumentationNode(DocumentationNodeKind.Term, children:
                            [new DocumentationNode(DocumentationNodeKind.Text, text: "home")]),
                        new DocumentationNode(DocumentationNodeKind.Description, children:
                            [new DocumentationNode(DocumentationNodeKind.Text, text: "Personal tasks.")])
                    ])
                ]),
                new DocumentationNode(DocumentationNodeKind.Code, language: "csharp", children:
                    [new DocumentationNode(DocumentationNodeKind.Text, text: "var item = \"Buy milk\";\nConsole.WriteLine(item);")])
            ]),
            new DocumentationNode(DocumentationNodeKind.SeeAlso, link: "https://example.com/todo"),
            new DocumentationNode(DocumentationNodeKind.Example, children:
                [new DocumentationNode(DocumentationNodeKind.Code, children:
                    [new DocumentationNode(DocumentationNodeKind.Text, text: "add --text AAA")])]),
            new DocumentationNode(DocumentationNodeKind.Example, children:
                [new DocumentationNode(DocumentationNodeKind.Code, language: "shell", children:
                    [new DocumentationNode(DocumentationNodeKind.Text, text: "$0 add --text \"Buy milk\" work")])]),
            new DocumentationNode(DocumentationNodeKind.Example, children:
                [new DocumentationNode(DocumentationNodeKind.Code, language: "csharp", children:
                    [new DocumentationNode(DocumentationNodeKind.Text, text: "CommandModel model = TodoCommand.CreateModel();")])])
        ]);
        OptionDefinition text = new("--text", typeof(string), OptionArity.RequiredScalar,
            isRequired: true, description: "The text of the new item.")
        {
            Documentation = Section(DocumentationNodeKind.Summary, "The text of the new item.")
        };
        OptionDefinition dryRun = new("--dry-run", typeof(bool), OptionArity.BooleanFlag,
            description: "Attribute description wins.")
        {
            Documentation = Section(DocumentationNodeKind.Summary, "This XML description is overridden.")
        };
        PositionalDefinition category = new("category", typeof(string), minimumValues: 0,
            allowsNull: true, description: "An optional category for the item.")
        {
            Documentation = Section(DocumentationNodeKind.Value, "An optional category for the item.")
        };
        CommandBuilder add = new("add")
        {
            Description = "Add a todo item.",
            LongDescription = addDocumentation.GetText(DocumentationNodeKind.Remarks),
            Documentation = addDocumentation,
            HandlerDocumentation = new CliDocumentation(
            [
                new DocumentationNode(DocumentationNodeKind.Summary, children:
                    [new DocumentationNode(DocumentationNodeKind.Text, text: "Writes the selected item.")]),
                new DocumentationNode(DocumentationNodeKind.Returns, children:
                    [new DocumentationNode(DocumentationNodeKind.Text, text: "A successful exit code.")])
            ])
        };
        _ = add.AddOption(text).AddOption(dryRun).AddPositional(category)
            .AddExample("add --text AAA")
            .AddExample("$0 add --text \"Buy milk\" work")
            .SetHandler((context, _) =>
            {
                string selectedCategory = context.TryGetPositionalValue(category, out string? value) ? value! : "(none)";
                if (!context.TryGetOptionValue(text, out string? itemText)
                    || !context.TryGetOptionValue(dryRun, out bool isDryRun))
                {
                    throw new InvalidOperationException("Validated item options are unavailable.");
                }

                Console.WriteLine($"Add: {itemText}; category: {selectedCategory}; dry run: {isDryRun}");
                return 0;
            });
        CommandBuilder item = new CommandBuilder("item")
        {
            Description = "Work with todo items.",
            LongDescription = "Shared documentation from a project-local XML file.",
            Documentation = new CliDocumentation(
            [
                TextSection(DocumentationNodeKind.Summary, "Work with todo items."),
                TextSection(DocumentationNodeKind.Remarks, "Shared documentation from a project-local XML file.")
            ])
        }.AddChild(add);
        OptionPackBuilder output = new OptionPackBuilder
        {
            Documentation = new CliDocumentation(
            [
                TextSection(DocumentationNodeKind.Summary, "Output"),
                TextSection(DocumentationNodeKind.Remarks, "Shared output options.")
            ])
        }
            .AddOption(new OptionDefinition("verbose", typeof(bool), OptionArity.BooleanFlag,
                description: "Enable verbose output.", scope: OptionScope.Inherited)
            {
                Documentation = Section(DocumentationNodeKind.Summary, "Enable verbose output.")
            });
        CommandBuilder root = new CommandBuilder("todo")
        {
            Description = "Manage todo items.",
            LongDescription = "Help metadata and invocation examples come from XML comments.",
            Documentation = new CliDocumentation(
            [
                TextSection(DocumentationNodeKind.Summary, "Manage todo items."),
                TextSection(DocumentationNodeKind.Remarks, "Help metadata and invocation examples come from XML comments."),
                new DocumentationNode(DocumentationNodeKind.Example, children:
                    [new DocumentationNode(DocumentationNodeKind.Code, children:
                        [new DocumentationNode(DocumentationNodeKind.Text, text: "$0 --help")])])
            ])
        }.AddExample("$0 --help").AddPack("output", output, "Output", "Shared output options.")
            .AddChild(item);
        return CommandModel.Create(root, includeStandardHelp: true);
    }

    private static CliDocumentation Section(DocumentationNodeKind kind, string text)
        => new([TextSection(kind, text)]);

    private static DocumentationNode TextSection(DocumentationNodeKind kind, string text)
        => new(kind, children: [new DocumentationNode(DocumentationNodeKind.Text, text: text)]);
}
