using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Mauve.Cli.Documentation;

/// <summary>Immutable structured documentation for a CLI declaration.</summary>
public sealed class CliDocumentation
{
    private readonly ReadOnlyCollection<DocumentationNode> _sections;

    /// <summary>Creates documentation with an immutable snapshot of its sections.</summary>
    /// <param name="sections">Ordered top-level documentation nodes.</param>
    public CliDocumentation(IEnumerable<DocumentationNode> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        List<DocumentationNode> copy = [with(sections)];
        if (copy.Exists(static section => section is null))
        {
            throw new ArgumentException("Documentation sections cannot contain null entries.", nameof(sections));
        }

        Stack<(DocumentationNode Node, int Depth)> pending = new();
        foreach (DocumentationNode section in copy)
        {
            pending.Push((section, 1));
        }

        int nodeCount = 0;
        long characterCount = 0;
        while (pending.TryPop(out (DocumentationNode Node, int Depth) current))
        {
            DocumentationNode node = current.Node;
            nodeCount++;
            characterCount += (long)(node.Text?.Length ?? 0)
                + (node.Name?.Length ?? 0)
                + (node.Reference?.Length ?? 0)
                + (node.Link?.Length ?? 0)
                + (node.Language?.Length ?? 0)
                + (node.ListType?.Length ?? 0);
            if (current.Depth > 64 || nodeCount > 16384 || characterCount > 1024 * 1024)
            {
                throw new ArgumentException("Documentation exceeds the supported depth or size limits.", nameof(sections));
            }

            foreach (DocumentationNode child in node.Children)
            {
                pending.Push((child, current.Depth + 1));
            }
        }

        _sections = copy.AsReadOnly();
    }

    /// <summary>Gets ordered immutable documentation sections.</summary>
    public IReadOnlyList<DocumentationNode> Sections => _sections;

    /// <summary>Flattens the first section of the requested kind into plain text.</summary>
    /// <param name="kind">The section kind to flatten.</param>
    /// <returns>Plain text, or null if no matching section exists.</returns>
    public string? GetText(DocumentationNodeKind kind)
        => Enum.IsDefined(kind)
            ? DocumentationText.GetText(this, kind)
            : throw new ArgumentOutOfRangeException(nameof(kind));
}
