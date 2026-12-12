using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mauve.Cli.Generators;

internal static class CliInheritedDocumentation
{
    private const int _maximumDepth = 32;
    private const int _maximumCharacters = 1024 * 1024;
    private const int _maximumNodes = 16384;

    public static bool TryRead(
        ISymbol symbol,
        Compilation compilation,
        CliIncludeFiles includeFiles,
        CancellationToken cancellationToken,
        out XElement document)
    {
        HashSet<ISymbol> active = [with(SymbolEqualityComparer.Default)];
        int nodeCount = 0;
        int characterCount = 0;
        return TryReadCore(symbol, compilation, includeFiles, active, ref nodeCount, ref characterCount, cancellationToken, out document);
    }

    private static bool TryReadCore(
        ISymbol symbol,
        Compilation compilation,
        CliIncludeFiles includeFiles,
        HashSet<ISymbol> active,
        ref int nodeCount,
        ref int characterCount,
        CancellationToken cancellationToken,
        out XElement document)
    {
        document = new XElement("member");
        if (active.Count >= _maximumDepth || !active.Add(symbol))
        {
            return false;
        }

        try
        {
            foreach (SyntaxReference reference in symbol.DeclaringSyntaxReferences)
            {
                SyntaxNode declaration = reference.GetSyntax(cancellationToken);
                if (declaration.GetLeadingTrivia().Any(static trivia =>
                    trivia.GetStructure() is DocumentationCommentTriviaSyntax { ContainsDiagnostics: true }))
                {
                    return false;
                }
            }

            string xml = symbol.GetDocumentationCommentXml(expandIncludes: false, cancellationToken: cancellationToken) ?? string.Empty;
            characterCount += xml.Length;
            if (characterCount > _maximumCharacters)
            {
                return false;
            }

            if (xml.Length == 0)
            {
                return true;
            }

            try
            {
                using StringReader input = new(xml);
                using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = _maximumCharacters
                });
                document = XElement.Load(reader);
            }
            catch (XmlException)
            {
                return false;
            }

            nodeCount += document.DescendantNodesAndSelf().Count();
            if (nodeCount > _maximumNodes || !HasSupportedDepth(document))
            {
                return false;
            }

            if (document.Descendants("include").Any()
                && !TryExpandIncludes(document, null, symbol, includeFiles,
                    [with(Path.DirectorySeparatorChar == '\\'
                        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)], 0,
                    ref nodeCount, ref characterCount, cancellationToken))
            {
                return false;
            }

            foreach (XElement inherit in document.Descendants("inheritdoc").ToArray())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryResolveTarget(inherit, symbol, compilation, includeFiles, active,
                    ref nodeCount, ref characterCount, cancellationToken, out XElement inherited))
                {
                    return false;
                }

                string? path = (string?)inherit.Attribute("path");
                if (path is not null)
                {
                    if (!TrySelect(inherited, path, out XNode[] selected))
                    {
                        return false;
                    }

                    if (inherit.Parent == document)
                    {
                        XElement[] localElements = [.. document.Elements()];
                        selected = [.. selected.Where(node =>
                            node is not XElement element || !HasMatchingElement(localElements, element))];
                    }

                    inherit.ReplaceWith(selected);
                }
                else if (inherit.Parent == document)
                {
                    XElement[] localElements = [.. document.Elements()];
                    foreach (XElement element in inherited.Elements())
                    {
                        if (!HasMatchingElement(localElements, element))
                        {
                            inherit.AddBeforeSelf(new XElement(element));
                        }
                    }

                    inherit.Remove();
                }
                else if (inherit.Parent is XElement parent)
                {
                    XElement? matching = inherited.Elements(parent.Name).FirstOrDefault(element => SameKey(element, parent));
                    if (matching is null)
                    {
                        return false;
                    }

                    XNode[] replacement = [.. matching.Nodes().Select(CloneNode)];
                    inherit.ReplaceWith(replacement);
                }
            }

            return HasSupportedDepth(document)
                && document.DescendantNodesAndSelf().Take(_maximumNodes + 1).Count() <= _maximumNodes
                && document.Value.Length <= _maximumCharacters;
        }
        finally
        {
            _ = active.Remove(symbol);
        }
    }

    private static bool TryResolveTarget(
        XElement inherit,
        ISymbol symbol,
        Compilation compilation,
        CliIncludeFiles includeFiles,
        HashSet<ISymbol> active,
        ref int nodeCount,
        ref int characterCount,
        CancellationToken cancellationToken,
        out XElement inherited)
    {
        string? reference = (string?)inherit.Attribute("cref");
        IEnumerable<ISymbol> targets;
        if (reference is not null)
        {
            ISymbol? target = DocumentationCommentId.GetFirstSymbolForDeclarationId(reference, compilation)
                ?? DocumentationCommentId.GetFirstSymbolForReferenceId(reference, compilation);
            targets = target is null ? [] : [target];
        }
        else
        {
            targets = GetImplicitTargets(symbol);
        }

        inherited = new XElement("member");
        bool found = false;
        foreach (ISymbol target in targets)
        {
            if (!TryReadCore(target, compilation, includeFiles, active, ref nodeCount, ref characterCount, cancellationToken, out XElement candidate))
            {
                return false;
            }

            if (candidate.HasElements)
            {
                found = true;
                XElement[] existing = [.. inherited.Elements()];
                foreach (XElement element in candidate.Elements())
                {
                    IEnumerable<XElement> matchingCandidates = element.Name.LocalName is "exception" or "seealso"
                        ? inherited.Elements()
                        : existing;
                    if (!HasMatchingElement(matchingCandidates, element))
                    {
                        inherited.Add(new XElement(element));
                    }
                }
            }
        }

        return found;
    }

    private static IEnumerable<ISymbol> GetImplicitTargets(ISymbol symbol)
    {
        if (symbol is INamedTypeSymbol type)
        {
            for (INamedTypeSymbol? baseType = type.BaseType;
                baseType is { SpecialType: not SpecialType.System_Object };
                baseType = baseType.BaseType)
            {
                yield return baseType;
            }

            foreach (INamedTypeSymbol implemented in type.AllInterfaces)
            {
                yield return implemented;
            }
        }
        else
        {
            for (ISymbol? overridden = GetOverriddenMember(symbol);
                overridden is not null;
                overridden = GetOverriddenMember(overridden))
            {
                yield return overridden;
            }

            if (symbol.ContainingType is INamedTypeSymbol containingType)
            {
                foreach (INamedTypeSymbol implemented in containingType.AllInterfaces)
                {
                    foreach (ISymbol member in implemented.GetMembers(symbol.Name))
                    {
                        if (SymbolEqualityComparer.Default.Equals(containingType.FindImplementationForInterfaceMember(member), symbol))
                        {
                            yield return member;
                        }
                    }
                }
            }
        }
    }

    private static ISymbol? GetOverriddenMember(ISymbol symbol) => symbol switch
    {
        IPropertySymbol property => property.OverriddenProperty,
        IMethodSymbol method => method.OverriddenMethod,
        _ => null
    };

    private static bool TryGetSourceDirectory(
        ISymbol symbol, XElement include, CliIncludeFiles files, CancellationToken cancellationToken, out string directory)
    {
        directory = string.Empty;
        StringComparison comparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (SyntaxReference reference in symbol.DeclaringSyntaxReferences)
        {
            SyntaxNode syntax = reference.GetSyntax(cancellationToken);
            if (!syntax.GetLeadingTrivia().Any(trivia =>
                trivia.GetStructure() is DocumentationCommentTriviaSyntax documentation
                && documentation.DescendantNodes().Any(node => IsMatchingInclude(node, include))))
            {
                continue;
            }

            if (!files.TryGetSourceDirectory(syntax.SyntaxTree.FilePath, out string candidate))
            {
                return false;
            }

            if (directory.Length > 0 && !string.Equals(directory, candidate, comparison))
            {
                return false;
            }

            directory = candidate;
        }

        return directory.Length > 0;
    }

    private static bool IsMatchingInclude(SyntaxNode node, XElement include)
    {
        string? name;
        SyntaxList<XmlAttributeSyntax> attributes;
        if (node is XmlEmptyElementSyntax empty)
        {
            name = empty.Name.LocalName.ValueText;
            attributes = empty.Attributes;
        }
        else if (node is XmlElementSyntax element)
        {
            name = element.StartTag.Name.LocalName.ValueText;
            attributes = element.StartTag.Attributes;
        }
        else
        {
            return false;
        }

        if (name != "include")
        {
            return false;
        }

        string? file = null;
        string? path = null;
        foreach (XmlTextAttributeSyntax attribute in attributes.OfType<XmlTextAttributeSyntax>())
        {
            string value = string.Concat(attribute.TextTokens.Select(static token => token.ValueText));
            if (attribute.Name.LocalName.ValueText == "file")
            {
                file = value;
            }
            else if (attribute.Name.LocalName.ValueText == "path")
            {
                path = value;
            }
        }

        return string.Equals(file, (string?)include.Attribute("file"), StringComparison.Ordinal)
            && string.Equals(path, (string?)include.Attribute("path"), StringComparison.Ordinal);
    }

    private static bool TryExpandIncludes(
        XElement document,
        string? directory,
        ISymbol? sourceSymbol,
        CliIncludeFiles files,
        HashSet<string> active,
        int depth,
        ref int nodeCount,
        ref int characterCount,
        CancellationToken cancellationToken)
    {
        while (document.Descendants("include").FirstOrDefault() is XElement include)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? file = (string?)include.Attribute("file");
            string? path = (string?)include.Attribute("path");
            string? includeDirectory = directory;
            if (sourceSymbol is not null
                && !TryGetSourceDirectory(sourceSymbol, include, files, cancellationToken, out includeDirectory))
            {
                return false;
            }

            if (depth >= _maximumDepth || string.IsNullOrEmpty(file) || string.IsNullOrEmpty(path)
                || includeDirectory is null
                || !files.TryRead(includeDirectory, file!, cancellationToken, out string resolved, out string content)
                || !active.Add(resolved))
            {
                return false;
            }

            try
            {
                characterCount += content.Length;
                if (characterCount > _maximumCharacters)
                {
                    return false;
                }

                XDocument included;
                try
                {
                    using StringReader input = new(content);
                    using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null,
                        MaxCharactersInDocument = _maximumCharacters
                    });
                    included = XDocument.Load(reader);
                }
                catch (XmlException)
                {
                    return false;
                }

                nodeCount += included.DescendantNodes().Count();
                if (nodeCount > _maximumNodes || included.Root is null || !HasSupportedDepth(included.Root)
                    || !TrySelectInclude(included, path!, out XNode[] selected)
                    || Path.GetDirectoryName(resolved) is not string nestedDirectory)
                {
                    return false;
                }

                XElement replacement = new("replacement", selected);
                if (!TryExpandIncludes(replacement, nestedDirectory, null, files, active, depth + 1,
                    ref nodeCount, ref characterCount, cancellationToken))
                {
                    return false;
                }

                XNode[] replacementNodes = [.. replacement.Nodes()];
                include.ReplaceWith(replacementNodes);
            }
            finally
            {
                _ = active.Remove(resolved);
            }
        }

        return HasSupportedDepth(document)
            && document.DescendantNodesAndSelf().Take(_maximumNodes + 1).Count() <= _maximumNodes
            && document.Value.Length <= _maximumCharacters;
    }

    private static bool TrySelectInclude(XDocument document, string path, out XNode[] selected)
    {
        selected = [];
        if (path.Length > 1024)
        {
            return false;
        }

        try
        {
            if (document.XPathEvaluate(path) is not IEnumerable matches)
            {
                return false;
            }

            List<XNode> nodes = [];
            foreach (object match in matches)
            {
                if (match is not (XElement or XText or XComment or XProcessingInstruction)
                    || nodes.Count >= _maximumNodes)
                {
                    return false;
                }

                nodes.Add(CloneNode((XNode)match));
            }

            selected = [.. nodes];
            return selected.Length > 0;
        }
        catch (XPathException)
        {
            return false;
        }
    }

    private static bool HasMatchingElement(IEnumerable<XElement> elements, XElement candidate)
        => elements.Any(element => element.Name == candidate.Name && SameKey(element, candidate));

    private static bool HasSupportedDepth(XElement root)
    {
        Stack<(XElement Element, int Depth)> pending = new();
        pending.Push((root, 0));
        while (pending.Count > 0)
        {
            (XElement element, int depth) = pending.Pop();
            if (depth > 64)
            {
                return false;
            }

            foreach (XElement child in element.Elements())
            {
                pending.Push((child, depth + 1));
            }
        }

        return true;
    }

    private static bool SameKey(XElement left, XElement right)
        => string.Equals((string?)left.Attribute("name"), (string?)right.Attribute("name"), StringComparison.Ordinal)
            && string.Equals((string?)left.Attribute("cref"), (string?)right.Attribute("cref"), StringComparison.Ordinal)
            && (left.Name.LocalName != "seealso"
                || string.Equals((string?)left.Attribute("href"), (string?)right.Attribute("href"), StringComparison.Ordinal));

    private static bool TrySelect(XElement inherited, string path, out XNode[] selected)
    {
        selected = [];
        if (path.Length is 0 or > 1024)
        {
            return false;
        }

        try
        {
            XDocument source = new(new XElement(inherited));
            object result = path.StartsWith("/", StringComparison.Ordinal)
                ? source.XPathEvaluate(string.Concat("/member", path))
                : source.Root.XPathEvaluate(path);
            if (result is not IEnumerable matches)
            {
                return false;
            }

            List<XNode> nodes = [];
            foreach (object match in matches)
            {
                if (match is not XNode node
                    || node is not (XElement or XText or XComment or XProcessingInstruction)
                    || nodes.Count >= _maximumNodes)
                {
                    return false;
                }

                nodes.Add(CloneNode(node));
            }

            selected = [.. nodes];
            return selected.Length > 0;
        }
        catch (XPathException)
        {
            return false;
        }
    }

    private static XNode CloneNode(XNode node) => node switch
    {
        XElement element => new XElement(element),
        XCData cdata => new XCData(cdata.Value),
        XText text => new XText(text.Value),
        XComment comment => new XComment(comment.Value),
        XProcessingInstruction instruction => new XProcessingInstruction(instruction.Target, instruction.Data),
        _ => throw new InvalidOperationException("Unsupported XML documentation node.")
    };
}
