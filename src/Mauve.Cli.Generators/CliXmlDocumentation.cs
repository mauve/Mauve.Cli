using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Mauve.Cli.Generators;

internal sealed class CliXmlDocumentation(string[] examples, bool isValid, string? expression = null)
{
    public string[] Examples { get; } = examples;

    public bool IsValid { get; } = isValid;

    public string Expression { get; } = expression ?? "null";

    public static CliXmlDocumentation Read(
        ISymbol symbol,
        Compilation compilation,
        CliIncludeFiles includeFiles,
        bool readExamples,
        CancellationToken cancellationToken)
    {
        if (!CliInheritedDocumentation.TryRead(symbol, compilation, includeFiles, cancellationToken, out XElement document))
        {
            return new CliXmlDocumentation([], false);
        }

        List<string> examples = [];
        bool valid = true;
        if (readExamples)
        {
            foreach (XElement code in document.Elements("example").SelectMany(static example => example.Elements("code")))
            {
                string? language = (string?)code.Attribute("language");
                if (language is not null && !string.Equals(language, "shell", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string text = code.Value.Trim();
                if (text.Length == 0 || text.IndexOfAny(['\r', '\n']) >= 0 || code.HasElements)
                {
                    valid = false;
                    continue;
                }

                examples.Add(text);
            }
        }

        return new CliXmlDocumentation(
            [.. examples],
            valid,
            CliStructuredDocumentation.Generate(document));
    }
}
