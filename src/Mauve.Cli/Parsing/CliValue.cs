using System.Collections.Generic;

namespace Mauve.Cli.Parsing;

/// <summary>A typed CLI value together with its availability and provenance.</summary>
/// <typeparam name="T">The type of the parsed value.</typeparam>
public readonly record struct CliValue<T>
{
    /// <summary>Creates a value representing a declared default.</summary>
    /// <param name="value">The default value.</param>
    public CliValue(T value)
    {
        Value = value;
        IsAvailable = true;
        Presence = ValuePresence.Absent;
        Origin = ValueOrigin.Default;
        TokenIndices = [];
    }

    internal CliValue(T value, bool isAvailable, ValuePresence presence, ValueOrigin origin, IReadOnlyList<int> tokenIndices)
    {
        Value = value;
        IsAvailable = isAvailable;
        Presence = presence;
        Origin = origin;
        TokenIndices = tokenIndices;
    }

    /// <summary>Gets the value, or the type default when it is unavailable.</summary>
    public T Value { get; }

    /// <summary>Gets whether a value is available, including an available null.</summary>
    public bool IsAvailable { get; }

    /// <summary>Gets how the value was supplied.</summary>
    public ValuePresence Presence { get; }

    /// <summary>Gets whether the value is absent.</summary>
    public bool IsAbsent => Presence == ValuePresence.Absent;

    /// <summary>Gets whether the value is bare (supplied without an explicit flag or option).</summary>
    public bool IsBare => Presence == ValuePresence.Bare;

    /// <summary>Gets whether the value was supplied with an explicit flag or option.</summary>
    public bool HasValue => Presence == ValuePresence.WithValue;

    /// <summary>Gets where the value came from.</summary>
    public ValueOrigin Origin { get; }

    /// <summary>Gets the original argv indices that supplied the value.</summary>
    public IReadOnlyList<int> TokenIndices
    {
        get => field ?? [];
        private init;
    }
}
