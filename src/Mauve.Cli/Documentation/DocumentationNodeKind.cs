namespace Mauve.Cli.Documentation;

/// <summary>Identifies a part of structured documentation.</summary>
public enum DocumentationNodeKind
{
    /// <summary>Plain text.</summary>
    Text,
    /// <summary>A short description.</summary>
    Summary,
    /// <summary>Supplementary description.</summary>
    Remarks,
    /// <summary>A property value description.</summary>
    Value,
    /// <summary>A return value description.</summary>
    Returns,
    /// <summary>A parameter description.</summary>
    Parameter,
    /// <summary>A type parameter description.</summary>
    TypeParameter,
    /// <summary>An exception description.</summary>
    Exception,
    /// <summary>A safety contract.</summary>
    Safety,
    /// <summary>An example.</summary>
    Example,
    /// <summary>A related reference.</summary>
    SeeAlso,
    /// <summary>A paragraph.</summary>
    Paragraph,
    /// <summary>A block of code.</summary>
    Code,
    /// <summary>A list or table.</summary>
    List,
    /// <summary>A list or table header.</summary>
    ListHeader,
    /// <summary>A list or table entry.</summary>
    Item,
    /// <summary>A term in an entry.</summary>
    Term,
    /// <summary>A description in an entry.</summary>
    Description,
    /// <summary>Inline code.</summary>
    InlineCode,
    /// <summary>Bold text.</summary>
    Bold,
    /// <summary>Italic text.</summary>
    Italic,
    /// <summary>Underlined text.</summary>
    Underline,
    /// <summary>Monospaced text.</summary>
    Monospace,
    /// <summary>A line break.</summary>
    LineBreak,
    /// <summary>A hyperlink.</summary>
    Link,
    /// <summary>A reference to a symbol or language keyword.</summary>
    See,
    /// <summary>A parameter reference.</summary>
    ParameterReference,
    /// <summary>A type parameter reference.</summary>
    TypeParameterReference
}
