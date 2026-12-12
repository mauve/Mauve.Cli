using System.Collections.Generic;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Mauve.Cli.Generators;

internal static class CliStructuredDocumentation
{
    private const string _node = "global::Mauve.Cli.Documentation.DocumentationNode";
    private const string _kind = "global::Mauve.Cli.Documentation.DocumentationNodeKind.";

    public static string Generate(XElement document)
    {
        List<string> sections = [];
        foreach (XElement element in document.Elements())
        {
            if (GetKind(element.Name.LocalName) is not null)
            {
                AppendNode(sections, element);
            }
        }

        return sections.Count == 0
            ? "null"
            : string.Concat("new global::Mauve.Cli.Documentation.CliDocumentation(new ", _node, "[] { ",
                string.Join(", ", sections), " })");
    }

    private static void AppendNode(List<string> output, XNode node)
    {
        if (node is XText text)
        {
            output.Add(string.Concat("new ", _node, "(", _kind, "Text, text: ", Literal(text.Value), ")"));
        }
        else if (node is XElement element)
        {
            string? kind = GetKind(element.Name.LocalName);
            if (kind is null)
            {
                foreach (XNode child in element.Nodes())
                {
                    AppendNode(output, child);
                }

                return;
            }

            List<string> children = [];
            foreach (XNode child in element.Nodes())
            {
                AppendNode(children, child);
            }

            StringBuilder result = new();
            _ = result.Append("new ").Append(_node).Append('(').Append(_kind).Append(kind);
            AppendAttribute(result, "text", (string?)element.Attribute("langword"));
            AppendAttribute(result, "name", (string?)element.Attribute("name"));
            AppendAttribute(result, "reference", (string?)element.Attribute("cref"));
            AppendAttribute(result, "link", (string?)element.Attribute("href"));
            AppendAttribute(result, "language", (string?)element.Attribute("language"));
            AppendAttribute(result, "listType", (string?)element.Attribute("type"));
            if (children.Count > 0)
            {
                _ = result.Append(", children: new ").Append(_node).Append("[] { ")
                    .Append(string.Join(", ", children)).Append(" }");
            }

            _ = result.Append(')');
            output.Add(result.ToString());
        }
    }

    private static void AppendAttribute(StringBuilder output, string name, string? value)
    {
        if (value is not null)
        {
            _ = output.Append(", ").Append(name).Append(": ").Append(Literal(value));
        }
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    private static string? GetKind(string name) => name switch
    {
        "summary" => "Summary",
        "remarks" => "Remarks",
        "value" => "Value",
        "returns" => "Returns",
        "param" => "Parameter",
        "typeparam" => "TypeParameter",
        "exception" => "Exception",
        "safety" => "Safety",
        "example" => "Example",
        "seealso" => "SeeAlso",
        "para" => "Paragraph",
        "code" => "Code",
        "list" => "List",
        "listheader" => "ListHeader",
        "item" => "Item",
        "term" => "Term",
        "description" => "Description",
        "c" => "InlineCode",
        "b" => "Bold",
        "i" => "Italic",
        "u" => "Underline",
        "tt" => "Monospace",
        "br" => "LineBreak",
        "a" => "Link",
        "see" => "See",
        "paramref" => "ParameterReference",
        "typeparamref" => "TypeParameterReference",
        _ => null
    };
}
