using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Mauve.Cli.Generators;

internal sealed class CliIncludeFiles
{
    private readonly Dictionary<string, (AdditionalText File, string Hash)> _files;
    private readonly string? _projectDirectory;

    public CliIncludeFiles(ImmutableArray<AdditionalText> files, AnalyzerConfigOptionsProvider options)
    {
        StringComparer comparer = Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        _files = [with(comparer)];
        HashSet<string> duplicates = [with(comparer)];
        if (options.GlobalOptions.TryGetValue("build_property.MSBuildProjectDirectory", out string? projectDirectory)
            && TryNormalize(projectDirectory, out string? root))
        {
            _projectDirectory = root;
        }

        foreach (AdditionalText file in files)
        {
            AnalyzerConfigOptions metadata = options.GetOptions(file);
            if (metadata.TryGetValue("build_metadata.AdditionalFiles.MauveCliOriginalPath", out string? original)
                && metadata.TryGetValue("build_metadata.AdditionalFiles.MauveCliContentHash", out string? hash)
                && TryNormalize(original, out string? path)
                && IsWithinProject(path))
            {
                if (_files.ContainsKey(path))
                {
                    _ = _files.Remove(path);
                    _ = duplicates.Add(path);
                }
                else if (!duplicates.Contains(path))
                {
                    _files.Add(path, (file, hash));
                }
            }
        }
    }

    public bool TryRead(string baseDirectory, string file, CancellationToken cancellationToken, out string path, out string content)
    {
        path = string.Empty;
        content = string.Empty;
        if (!TryResolve(baseDirectory, file, out string? resolved)
            || !IsWithinProject(resolved)
            || !_files.TryGetValue(resolved, out (AdditionalText File, string Hash) entry))
        {
            return false;
        }

        SourceText? text = entry.File.GetText(cancellationToken);
        if (text is null || text.Length > 1024 * 1024)
        {
            return false;
        }

        string value = text.ToString();
        using SHA256 algorithm = SHA256.Create();
        string digest = BitConverter.ToString(algorithm.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", string.Empty);
        if (!string.Equals(digest, entry.Hash, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        path = resolved;
        content = value;
        return true;
    }

    public bool TryGetSourceDirectory(string path, out string directory)
    {
        directory = string.Empty;
        if (_projectDirectory is null || string.IsNullOrEmpty(path))
        {
            return false;
        }

        bool valid = Path.IsPathRooted(path)
            ? TryNormalize(path, out string normalized)
            : TryResolve(_projectDirectory, path, out normalized);
        if (!valid || !IsWithinProject(normalized) || Path.GetDirectoryName(normalized) is not string result)
        {
            return false;
        }

        directory = result;
        return true;
    }

    private bool IsWithinProject(string path)
    {
        if (_projectDirectory is null)
        {
            return false;
        }

        string prefix = _projectDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        StringComparison comparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return path.StartsWith(prefix, comparison);
    }

    private static bool TryNormalize(string path, out string result)
    {
        result = string.Empty;
        try
        {
            if (!Path.IsPathRooted(path))
            {
                return false;
            }

            result = Path.GetFullPath(path);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (PathTooLongException)
        {
            return false;
        }
    }

    private static bool TryResolve(string directory, string file, out string result)
    {
        result = string.Empty;
        try
        {
            return !Path.IsPathRooted(file) && TryNormalize(Path.Combine(directory, file), out result);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (PathTooLongException)
        {
            return false;
        }
    }
}
