using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Mauve.Cli.Declarations;
using Mauve.Cli.Invocation;

namespace DocsTool;

/// <summary>Stages Markdown, tables of contents, llms.txt and llms-full.txt for one documentation version.</summary>
/// <remarks>
/// Run after <c>docfx metadata</c> so that the Markdown API metadata in <c>apimd/</c> is available
/// for the llms-full.txt API summary.
/// </remarks>
[CliCommand("stage", Description = "Stage documentation sources for one version.")]
internal sealed partial class StageCommand
{
    private static readonly string[] _rootDocuments = ["README.md", "FEATURES.md", "docs/xml-documentation.md", "CHANGELOG.md"];

    /// <summary>Checkout of the documented Git reference.</summary>
    [CliOption]
    public required DirectoryInfo Source { get; init; }

    /// <summary>Git reference used for links to repository files, such as a tag or commit SHA.</summary>
    [CliOption("ref")]
    public required string GitRef { get; init; }

    /// <summary>Site version folder: <c>main</c> or a SemVer version.</summary>
    [CliOption]
    public required string Version { get; init; }

    /// <summary>The llms.txt template whose <c>latest</c> links are rewritten to this version.</summary>
    [CliOption]
    public required FileInfo Llms { get; init; }

    /// <summary>DocFX staging directory; must already contain DocFX Markdown API metadata in <c>apimd/</c>.</summary>
    [CliOption]
    public required DirectoryInfo Out { get; init; }

    /// <summary>Repository URL used for links to files outside the site.</summary>
    [CliOption]
    public string Repository { get; init; } = "https://github.com/mauve/Mauve.Cli";

    /// <summary>Absolute site URL ending in a slash.</summary>
    [CliOption]
    public string SiteUrl { get; init; } = "https://mauve.github.io/Mauve.Cli/";

    [CliHandler]
    internal int Run()
    {
        if (!SiteVersion.IsValid(Version))
        {
            throw new CliExitCodeException(2, $"'{Version}' is not 'main' or a SemVer version without build metadata.");
        }

        DirectoryInfo apiMetadata = new(Path.Combine(Out.FullName, "apimd"));
        if (!Source.Exists || !Llms.Exists || !apiMetadata.Exists)
        {
            throw new CliExitCodeException(2, "The source directory, llms.txt template and apimd metadata directory must exist.");
        }

        List<string> documents = [.. _rootDocuments.Where(path => File.Exists(Path.Combine(Source.FullName, path)))];
        documents.AddRange(FindExampleReadmes());
        Dictionary<string, string> staged = documents.ToDictionary(
            static path => path,
            static path => path == "README.md" ? "index.md" : path,
            StringComparer.Ordinal);
        MarkdownLinkRewriter rewriter = new(Source.FullName, staged, Repository, GitRef, Console.Error);

        foreach (string document in documents)
        {
            string text = File.ReadAllText(Path.Combine(Source.FullName, document));
            string page = rewriter.Rewrite(text, document, absoluteBase: null);
            if (document.StartsWith("examples/", StringComparison.Ordinal))
            {
                page = InsertSourceLink(page, document[..^"/README.md".Length]);
            }

            Write(staged[document], page);
        }

        Write("toc.yml", CreateRootToc(documents));
        Write("examples/toc.yml", CreateExamplesToc(documents, staged));

        string versionBase = SiteUrl + Version + "/";
        string llms = File.ReadAllText(Llms.FullName).Replace(SiteUrl + SiteVersion.Latest + "/", versionBase, StringComparison.Ordinal);
        llms = RemoveMissingLinks(llms, versionBase, staged.Values.ToHashSet(StringComparer.Ordinal));
        Write("llms.txt", llms);
        Write("llms-full.txt", CreateLlmsFull(llms, documents, rewriter, versionBase, apiMetadata));
        Console.WriteLine($"Staged {documents.Count} documents for version {Version} in {Out.FullName}.");
        return 0;
    }

    /// <summary>Adds a link to the example's source folder below the page's first heading.</summary>
    private string InsertSourceLink(string page, string directory)
    {
        string link = $"> Source code: [{directory}]({Repository}/tree/{GitRef}/{directory})";
        List<string> lines = [.. page.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        int heading = lines.FindIndex(static line => line.StartsWith("# ", StringComparison.Ordinal));
        if (heading < 0)
        {
            lines.InsertRange(0, [link, string.Empty]);
        }
        else
        {
            lines.InsertRange(heading + 1, [string.Empty, link]);
        }

        return string.Join('\n', lines);
    }

    private IEnumerable<string> FindExampleReadmes()
    {
        string examples = Path.Combine(Source.FullName, "examples");
        return !Directory.Exists(examples)
            ? []
            : Directory.EnumerateFiles(examples, "README.md", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(Source.FullName, path).Replace('\\', '/'))
                .Where(static path => !path.Split('/').Any(static segment => segment is "bin" or "obj"))
                .OrderBy(static path => path[..^"README.md".Length], StringComparer.Ordinal);
    }

    private string CreateLlmsFull(string llms, IReadOnlyList<string> documents, MarkdownLinkRewriter rewriter, string versionBase, DirectoryInfo apiMetadata)
    {
        StringBuilder output = new();
        _ = output.Append(llms.TrimEnd()).Append("\n\n");
        _ = output.Append("# Full documentation\n\n");
        _ = output.Append("The sections below contain the guides, example READMEs, complete example sources and a public API summary for Mauve.Cli ")
            .Append(Version).Append(". Links point to ").Append(versionBase).Append(".\n");
        foreach (string document in documents)
        {
            string text = File.ReadAllText(Path.Combine(Source.FullName, document)).Replace("\r\n", "\n", StringComparison.Ordinal);
            AppendSection(output, document, rewriter.Rewrite(text, document, versionBase));
        }

        _ = output.Append("\n---\n\n# Example sources\n\nEach example has an equivalent Declarative (generated) and Manual (explicit model) implementation.\n");
        foreach (string source in FindExampleSources())
        {
            string code = File.ReadAllText(Path.Combine(Source.FullName, source)).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
            _ = output.Append("\n## ").Append(source).Append("\n\n```csharp\n").Append(code).Append("\n```\n");
        }

        _ = output.Append("\n---\n\n# Public API summary\n\nGenerated from the Mauve.Cli assembly. Full API pages: ")
            .Append(versionBase).Append("api/\n\n");
        _ = output.Append(ApiSummary.Create(apiMetadata).TrimEnd()).Append('\n');
        return output.ToString();
    }

    /// <summary>
    /// Removes llms.txt list items that link to pages this version does not have, such as a guide
    /// added after an older release that is documented with a newer llms.txt.
    /// </summary>
    private string RemoveMissingLinks(string llms, string versionBase, HashSet<string> stagedPaths)
    {
        Regex siteLink = new(@"\]\(" + Regex.Escape(versionBase) + @"(?<path>[^)#\s]*)", RegexOptions.CultureInvariant);
        IEnumerable<string> lines = llms.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(line =>
        {
            if (!line.StartsWith("- ", StringComparison.Ordinal))
            {
                return true;
            }

            string? missing = siteLink.Matches(line)
                .Select(match => match.Groups["path"].Value)
                .Where(static path => path.Length > 0)
                .FirstOrDefault(path => !SiteFileExists(path, stagedPaths));
            if (missing is not null)
            {
                Console.Error.WriteLine($"warning: llms.txt: version {Version} has no '{missing}'; removing: {line}");
            }

            return missing is null;
        });
        return string.Join('\n', lines);

        bool SiteFileExists(string path, HashSet<string> staged)
        {
            return path is "llms.txt" or "llms-full.txt" or "README.md" || staged.Contains(path)
                || (path.StartsWith("api/", StringComparison.Ordinal) && path.EndsWith(".html", StringComparison.Ordinal)
                    && File.Exists(Path.Combine(Out.FullName, path[..^".html".Length] + ".yml")));
        }
    }

    private static void AppendSection(StringBuilder output, string path, string text) =>
        output.Append("\n---\n\nSource: ").Append(path).Append("\n\n").Append(text.TrimEnd()).Append('\n');

    private IEnumerable<string> FindExampleSources()
    {
        string examples = Path.Combine(Source.FullName, "examples");
        return !Directory.Exists(examples)
            ? []
            : Directory.EnumerateFiles(examples, "*.cs", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(Source.FullName, path).Replace('\\', '/'))
                .Where(static path => !path.Split('/').Any(static segment => segment is "bin" or "obj"))
                .Order(StringComparer.Ordinal);
    }

    private string CreateRootToc(IReadOnlyList<string> documents)
    {
        StringBuilder toc = new();
        AppendTocItem(toc, "Overview", "index.md");
        if (documents.Contains("FEATURES.md"))
        {
            AppendTocItem(toc, "Features", "FEATURES.md");
        }

        if (documents.Contains("docs/xml-documentation.md"))
        {
            AppendTocItem(toc, "XML documentation", "docs/xml-documentation.md");
        }

        if (documents.Contains("examples/README.md"))
        {
            AppendTocItem(toc, "Examples", "examples/");
            _ = toc.Append("  topicHref: examples/README.md\n");
        }

        AppendTocItem(toc, "API", "api/");
        if (documents.Contains("CHANGELOG.md"))
        {
            AppendTocItem(toc, "Changelog", "CHANGELOG.md");
        }

        return toc.ToString();
    }

    private string CreateExamplesToc(IReadOnlyList<string> documents, Dictionary<string, string> staged)
    {
        StringBuilder toc = new();
        foreach (string document in documents.Where(static path => path.StartsWith("examples/", StringComparison.Ordinal)))
        {
            string title = File.ReadLines(Path.Combine(Source.FullName, document))
                .FirstOrDefault(static line => line.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim()
                ?? document;
            AppendTocItem(toc, title, staged[document]["examples/".Length..]);
        }

        return toc.ToString();
    }

    private static void AppendTocItem(StringBuilder toc, string name, string href) =>
        toc.Append("- name: \"").Append(name.Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\"\n  href: ").Append(href).Append('\n');

    private void Write(string relativePath, string content)
    {
        string path = Path.Combine(Out.FullName, relativePath);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
