using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Mauve.Cli.Documentation;

/// <summary>An immutable part of structured CLI documentation.</summary>
public sealed class DocumentationNode
{
    private readonly ReadOnlyCollection<DocumentationNode> _children;

    /// <summary>Creates a documentation node with an immutable snapshot of its children.</summary>
    /// <param name="kind">The node's semantic kind.</param>
    /// <param name="text">Optional text or language keyword.</param>
    /// <param name="name">Optional parameter or type-parameter name.</param>
    /// <param name="reference">Optional documentation identifier.</param>
    /// <param name="link">Optional hyperlink target.</param>
    /// <param name="language">Optional code language.</param>
    /// <param name="listType">Optional XML list type.</param>
    /// <param name="children">Ordered child nodes.</param>
    public DocumentationNode(
        DocumentationNodeKind kind,
        string? text = null,
        string? name = null,
        string? reference = null,
        string? link = null,
        string? language = null,
        string? listType = null,
        IEnumerable<DocumentationNode>? children = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        Text = text;
        Name = name;
        Reference = reference;
        Link = link;
        Language = language;
        ListType = listType;
        List<DocumentationNode> copy = children is null ? [] : [with(children)];
        if (copy.Exists(static child => child is null))
        {
            throw new ArgumentException("Documentation children cannot contain null entries.", nameof(children));
        }

        _children = copy.AsReadOnly();
    }

    /// <summary>Gets the semantic kind.</summary>
    public DocumentationNodeKind Kind { get; }

    /// <summary>Gets text or a language keyword, if present.</summary>
    public string? Text { get; }

    /// <summary>Gets a parameter or type-parameter name, if present.</summary>
    public string? Name { get; }

    /// <summary>Gets a documentation identifier, if present.</summary>
    public string? Reference { get; }

    /// <summary>Gets a hyperlink target, if present.</summary>
    public string? Link { get; }

    /// <summary>Gets a code language, if present.</summary>
    public string? Language { get; }

    /// <summary>Gets the XML list type, if present.</summary>
    public string? ListType { get; }

    /// <summary>Gets ordered immutable child nodes.</summary>
    public IReadOnlyList<DocumentationNode> Children => _children;
}
