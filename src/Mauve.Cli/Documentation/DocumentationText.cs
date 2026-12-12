using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Mauve.Cli.Documentation;

internal static class DocumentationText
{
    public static string? GetText(CliDocumentation documentation, DocumentationNodeKind kind)
    {
        IReadOnlyList<DocumentationLine>? lines = GetLines(documentation, kind);
        return lines is null ? null : string.Join("\n", lines.Select(static line => line.Text));
    }

    public static IReadOnlyList<DocumentationLine>? GetLines(CliDocumentation documentation, DocumentationNodeKind kind)
    {
        DocumentationNode? section = documentation.Sections.FirstOrDefault(node => node.Kind == kind);
        if (section is null)
        {
            return null;
        }

        TextBuilder output = new();
        AppendChildren(output, section, 0);
        string[] lines = output.Text.ToString().Split('\n');
        List<DocumentationLine> result = [];
        int offset = 0;
        foreach (string line in lines)
        {
            bool isCode = false;
            string value;
            if (output.Indentation.TryGetValue(offset, out int indentation))
            {
                isCode = indentation < 0;
                value = isCode
                    ? line.TrimEnd()
                    : string.Concat(new string(' ', indentation), Normalize(line));
            }
            else
            {
                value = Normalize(line);
            }

            result.Add(new DocumentationLine(value, isCode));
            offset += line.Length + 1;
        }

        int first = 0;
        int last = result.Count;
        while (first < last && result[first].Text.Length == 0)
        {
            first++;
        }

        while (last > first && result[last - 1].Text.Length == 0)
        {
            last--;
        }

        return result.GetRange(first, last - first);
    }

    private static string Normalize(string line)
        => string.Join(" ", line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static void AppendChildren(TextBuilder output, DocumentationNode node, int listDepth)
    {
        foreach (DocumentationNode child in node.Children)
        {
            AppendNode(output, child, listDepth);
        }
    }

    private static void AppendNode(TextBuilder output, DocumentationNode node, int listDepth)
    {
        StringBuilder text = output.Text;
        switch (node.Kind)
        {
            case DocumentationNodeKind.Text:
                _ = text.Append(node.Text?.Replace('\r', ' ').Replace('\n', ' '));
                break;
            case DocumentationNodeKind.Paragraph:
                _ = text.Append('\n');
                AppendChildren(output, node, listDepth);
                _ = text.Append('\n');
                break;
            case DocumentationNodeKind.LineBreak:
                _ = text.Append('\n');
                break;
            case DocumentationNodeKind.List:
                AppendList(output, node, listDepth);
                break;
            case DocumentationNodeKind.Code:
                AppendCode(output, node, listDepth);
                break;
            case DocumentationNodeKind.See:
            case DocumentationNodeKind.SeeAlso:
            case DocumentationNodeKind.ParameterReference:
            case DocumentationNodeKind.TypeParameterReference:
            case DocumentationNodeKind.Link:
                if (HasLiteralText(node))
                {
                    AppendChildren(output, node, listDepth);
                }
                else
                {
                    string? reference = node.Text ?? node.Name;
                    if (reference is null && node.Reference is string cref)
                    {
                        reference = cref.Length > 2 && cref[1] == ':' ? cref[2..] : cref;
                    }

                    _ = text.Append(reference ?? node.Link);
                }

                break;
            case DocumentationNodeKind.Summary:
            case DocumentationNodeKind.Remarks:
            case DocumentationNodeKind.Value:
            case DocumentationNodeKind.Returns:
            case DocumentationNodeKind.Parameter:
            case DocumentationNodeKind.TypeParameter:
            case DocumentationNodeKind.Exception:
            case DocumentationNodeKind.Safety:
            case DocumentationNodeKind.Example:
            case DocumentationNodeKind.ListHeader:
            case DocumentationNodeKind.Item:
            case DocumentationNodeKind.Term:
            case DocumentationNodeKind.Description:
            case DocumentationNodeKind.InlineCode:
            case DocumentationNodeKind.Bold:
            case DocumentationNodeKind.Italic:
            case DocumentationNodeKind.Underline:
            case DocumentationNodeKind.Monospace:
                AppendChildren(output, node, listDepth);
                break;
            default:
                throw new InvalidOperationException("The documentation node kind is invalid.");
        }
    }

    private static bool HasLiteralText(DocumentationNode node)
        => node.Children.Any(static child =>
            (child.Kind == DocumentationNodeKind.Text && !string.IsNullOrEmpty(child.Text)) || HasLiteralText(child));

    private static void AppendCode(TextBuilder output, DocumentationNode node, int listDepth)
    {
        StringBuilder content = new();
        foreach (DocumentationNode child in node.Children)
        {
            AppendCodeContent(content, child);
        }

        string[] lines = content.ToString().Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n').Replace('\t', ' ').Split('\n');
        int start = 0;
        int end = lines.Length;
        while (start < end && string.IsNullOrWhiteSpace(lines[start]))
        {
            start++;
        }

        while (end > start && string.IsNullOrWhiteSpace(lines[end - 1]))
        {
            end--;
        }

        int commonIndent = int.MaxValue;
        for (int index = start; index < end; index++)
        {
            if (!string.IsNullOrWhiteSpace(lines[index]))
            {
                commonIndent = Math.Min(commonIndent, lines[index].TakeWhile(static character => character == ' ').Count());
            }
        }

        if (start == end)
        {
            return;
        }

        _ = output.Text.Append('\n');
        for (int index = start; index < end; index++)
        {
            output.Indentation.Add(output.Text.Length, -1);
            _ = output.Text.Append(' ', 4 + (listDepth * 2));
            if (!string.IsNullOrWhiteSpace(lines[index]))
            {
                _ = output.Text.Append(lines[index].AsSpan(commonIndent));
            }

            _ = output.Text.Append('\n');
        }
    }

    private static void AppendCodeContent(StringBuilder output, DocumentationNode node)
    {
        if (node.Kind == DocumentationNodeKind.Text)
        {
            _ = output.Append(node.Text);
        }
        else if (node.Kind == DocumentationNodeKind.LineBreak)
        {
            _ = output.Append('\n');
        }
        else if (node.Children.Count > 0)
        {
            foreach (DocumentationNode child in node.Children)
            {
                AppendCodeContent(output, child);
            }
        }
        else if (node.Kind is DocumentationNodeKind.See or DocumentationNodeKind.SeeAlso
            or DocumentationNodeKind.ParameterReference or DocumentationNodeKind.TypeParameterReference
            or DocumentationNodeKind.Link)
        {
            string? reference = node.Text ?? node.Name;
            if (reference is null && node.Reference is string cref)
            {
                reference = cref.Length > 2 && cref[1] == ':' ? cref[2..] : cref;
            }

            _ = output.Append(reference ?? node.Link);
        }
    }

    private static void AppendList(TextBuilder output, DocumentationNode list, int listDepth)
    {
        StringBuilder text = output.Text;
        int number = 0;
        _ = text.Append('\n');
        foreach (DocumentationNode entry in list.Children)
        {
            bool isItem = entry.Kind == DocumentationNodeKind.Item;
            if (!isItem && entry.Kind != DocumentationNodeKind.ListHeader)
            {
                continue;
            }

            int entryStart = text.Length;
            if (listDepth > 0)
            {
                output.Indentation.Add(text.Length, listDepth * 2);
            }

            if (isItem && string.Equals(list.ListType, "bullet", StringComparison.OrdinalIgnoreCase))
            {
                _ = text.Append("- ");
            }
            else if (isItem && string.Equals(list.ListType, "number", StringComparison.OrdinalIgnoreCase))
            {
                _ = text.Append((++number).ToString(CultureInfo.InvariantCulture)).Append(". ");
            }

            bool hasTerm = false;
            bool structuredEntry = entry.Children.Any(static child =>
                child.Kind is DocumentationNodeKind.Term or DocumentationNodeKind.Description);
            foreach (DocumentationNode child in entry.Children)
            {
                if (structuredEntry && child.Kind == DocumentationNodeKind.Text && string.IsNullOrWhiteSpace(child.Text))
                {
                    continue;
                }

                if (child.Kind == DocumentationNodeKind.Term)
                {
                    AppendChildren(output, child, listDepth + 1);
                    hasTerm = true;
                }
                else if (child.Kind == DocumentationNodeKind.Description)
                {
                    if (hasTerm)
                    {
                        _ = text.Append(": ");
                    }

                    AppendChildren(output, child, listDepth + 1);
                }
                else
                {
                    AppendNode(output, child, listDepth + 1);
                }
            }

            if (text.Length == entryStart || text[^1] != '\n')
            {
                _ = text.Append('\n');
            }
        }
    }

    private sealed class TextBuilder
    {
        public StringBuilder Text { get; } = new();

        public Dictionary<int, int> Indentation { get; } = [];
    }
}

internal readonly record struct DocumentationLine(string Text, bool IsCode);
