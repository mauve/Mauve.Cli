using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mauve.Cli.Definitions;
using Mauve.Cli.Parsing;
using Microsoft.Extensions.DependencyInjection;

namespace Mauve.Cli.Invocation;

internal delegate ValueTask<int> CommandHandler(
    CommandInvocationContext context,
    CancellationToken cancellationToken);

/// <summary>Provides typed values for one validated command invocation.</summary>
public sealed class CommandInvocationContext
{
    internal CommandInvocationContext(
        CommandDefinition command,
        ParseResult parseResult,
        CliHostOptions hostOptions,
        CancellationToken cancellationToken)
    {
        Command = command;
        ParseResult = parseResult;
        HostOptions = hostOptions;
        CancellationToken = cancellationToken;
    }

    /// <summary>Gets the host configuration for this invocation.</summary>
    public CliHostOptions HostOptions { get; }

    /// <summary>Gets the caller cancellation token for this invocation.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>Gets the output writer configured for this invocation.</summary>
    public TextWriter StandardOutput => HostOptions.StandardOutput;

    /// <summary>Gets the input reader configured for this invocation.</summary>
    public TextReader StandardInput => HostOptions.StandardInput;

    /// <summary>Gets the error writer configured for this invocation.</summary>
    public TextWriter StandardError => HostOptions.StandardError;

    /// <summary>Gets the invocation-local service provider, if one was configured.</summary>
    public IServiceProvider? Services => HostOptions.Services;

    /// <summary>Attempts to get a host service of the requested type.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The registered service, or the type default when unavailable.</returns>
    public T? GetService<T>() =>
        Services?.GetService(typeof(T)) is T service ? service : default;

    /// <summary>Attempts to get a named host service of the requested type.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="name">The exact service name.</param>
    /// <returns>The registered service, or the type default when unavailable.</returns>
    public T? GetService<T>(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return TryGetService(name, out T? service) ? service : default;
    }

    private bool TryGetService<T>(string name, out T? service)
    {
        if (string.Equals(name, "stdout", StringComparison.Ordinal) && StandardOutput is T standardOutput)
        {
            service = standardOutput;
            return true;
        }

        if (string.Equals(name, "stdin", StringComparison.Ordinal) && StandardInput is T standardInput)
        {
            service = standardInput;
            return true;
        }

        if (string.Equals(name, "stderr", StringComparison.Ordinal) && StandardError is T standardError)
        {
            service = standardError;
            return true;
        }

        if (Services is IKeyedServiceProvider keyed
            && keyed.GetKeyedService(typeof(T), name) is T namedService)
        {
            service = namedService;
            return true;
        }

        service = default;
        return false;
    }

    /// <summary>Attempts to get a host service of the requested type.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="service">The registered service, if available.</param>
    /// <returns>True when the provider returned a matching service.</returns>
    public bool TryGetService<T>(out T? service)
    {
        if (Services?.GetService(typeof(T)) is T resolved)
        {
            service = resolved;
            return true;
        }

        service = default;
        return false;
    }

    /// <summary>Gets a required host service of the requested type.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The registered service.</returns>
    /// <exception cref="InvalidOperationException">No matching service is available.</exception>
    public T GetRequiredService<T>()
    {
        return TryGetService(out T? service) && service is not null
            ? service
            : throw new InvalidOperationException($"No invocation-local host service of type '{typeof(T).FullName}' is configured.");
    }

    /// <summary>Gets a required named host service of the requested type.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="name">The exact service name.</param>
    /// <returns>The registered service.</returns>
    /// <exception cref="InvalidOperationException">No matching named service is available.</exception>
    public T GetRequiredService<T>(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return TryGetService(name, out T? service)
            ? service!
            : throw new InvalidOperationException(
                $"No invocation-local host service named '{name}' of type '{typeof(T).FullName}' is configured.");
    }

    /// <summary>Gets the selected command.</summary>
    public CommandDefinition Command { get; }

    /// <summary>Gets the validated parse result for this invocation.</summary>
    public ParseResult ParseResult { get; }

    /// <summary>Gets directive occurrences that completed before the command handler.</summary>
    public IReadOnlyList<ParsedDirective> Directives => ParseResult.Directives;

    /// <summary>Attempts to get a typed option value for the selected command.</summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="option">The option definition.</param>
    /// <param name="value">The value when available.</param>
    /// <returns>True when the value is available.</returns>
    public bool TryGetOptionValue<T>(OptionDefinition option, out T? value)
    {
        ArgumentNullException.ThrowIfNull(option);
        return ParseResult.TryGetOptionValue(option, out value);
    }

    /// <summary>Gets a typed option value with its provenance.</summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="option">The option definition.</param>
    /// <returns>The value and its metadata.</returns>
    public CliValue<T> GetOptionValue<T>(OptionDefinition option) => ParseResult.GetOptionValue<T>(option);

    /// <summary>Attempts to get an effective local or inherited option value by exact visible spelling.</summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="name">The canonical or alias option spelling.</param>
    /// <param name="value">The value when available.</param>
    /// <returns>True when the value is available.</returns>
    public bool TryGetOptionValue<T>(string name, out T? value)
    {
        ArgumentNullException.ThrowIfNull(name);
        OptionDefinition option = ResolveVisibleOption(name);
        return ParseResult.TryGetOptionValue(option, out value);
    }

    /// <summary>Gets an effective local or inherited option value with provenance by exact visible spelling.</summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="name">The canonical or alias option spelling.</param>
    /// <returns>The value and its metadata, including when unavailable.</returns>
    public CliValue<T> GetOptionValue<T>(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        OptionDefinition option = ResolveVisibleOption(name);
        return ParseResult.GetOptionValue<T>(option);
    }

    private OptionDefinition ResolveVisibleOption(string name)
    {
        OptionDefinition? resolved = null;
        for (int index = 0; index < ParseResult.SelectedPath.Count; index++)
        {
            CommandDefinition owner = ParseResult.SelectedPath[index];
            bool isSelected = index == ParseResult.SelectedPath.Count - 1;
            if (!TryGetVisibleOption(owner, name, out OptionDefinition? candidate)
                || candidate is null)
            {
                continue;
            }

            if (isSelected || candidate.Scope == OptionScope.Inherited)
            {
                if (resolved is not null)
                {
                    throw new ArgumentException(
                        $"The option spelling '{name}' resolves to more than one effective option.",
                        nameof(name));
                }

                resolved = candidate;
            }
        }

        return resolved is null
            ? throw new ArgumentException("The option spelling is not visible for the selected command.", nameof(name))
            : resolved;
    }

    private bool TryGetVisibleOption(CommandDefinition owner, string name, out OptionDefinition? option)
    {
        if (owner.TryGetOption(name, out option))
        {
            return true;
        }

        CliSyntaxOptions syntax = HostOptions.Syntax;
        foreach (OptionDefinition candidate in owner.Options)
        {
            if ((candidate.LongName is string longName && syntax.FormatLong(longName) == name)
                || (candidate.ShortName is char shortName && syntax.FormatShort(shortName) == name)
                || candidate.ShortAliases.Any(alias => syntax.FormatShort(alias) == name)
                || candidate.Aliases.Any(alias => syntax.FormatLong(alias.Name) == name))
            {
                option = candidate;
                return true;
            }
        }

        option = null;
        return false;
    }

    /// <summary>Attempts to get a typed positional value for the selected command.</summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="positional">The positional definition.</param>
    /// <param name="value">The value when available.</param>
    /// <returns>True when the value is available.</returns>
    public bool TryGetPositionalValue<T>(PositionalDefinition positional, out T? value)
    {
        ArgumentNullException.ThrowIfNull(positional);
        return ParseResult.TryGetPositionalValue(Command, positional, out value);
    }

    /// <summary>Gets a typed positional value with its provenance.</summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="positional">The positional definition.</param>
    /// <returns>The value and its metadata.</returns>
    public CliValue<T> GetPositionalValue<T>(PositionalDefinition positional) =>
        ParseResult.GetPositionalValue<T>(Command, positional);

    /// <summary>Gets an option-pack view included by the selected command.</summary>
    /// <param name="key">The top-level pack inclusion key.</param>
    /// <returns>The invocation-local pack view.</returns>
    public OptionPackContext GetOptionPack(string key) => GetOptionPack(Command, key);

    /// <summary>Gets an option-pack view included by a command on the selected path.</summary>
    /// <param name="owner">The command that declared the inclusion.</param>
    /// <param name="key">The top-level pack inclusion key.</param>
    /// <returns>The invocation-local pack view.</returns>
    public OptionPackContext GetOptionPack(CommandDefinition owner, string key)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(key);
        if (!ParseResult.SelectedPath.Contains(owner))
        {
            throw new ArgumentException("The pack owner is not part of the selected command path.", nameof(owner));
        }

        OptionPackSnapshot? pack = owner.OptionPacks.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, key, StringComparison.Ordinal));
        return pack is null
            ? throw new ArgumentException("The pack key does not belong to the owning command.", nameof(key))
            : new OptionPackContext(ParseResult, owner, pack);
    }
}
