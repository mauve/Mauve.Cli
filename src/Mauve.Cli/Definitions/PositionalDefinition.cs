using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Mauve.Cli.Conversion;
using Mauve.Cli.Documentation;
using Mauve.Cli.Validation;

namespace Mauve.Cli.Definitions;

/// <summary>Describes one ordered positional argument.</summary>
public sealed class PositionalDefinition
{
    private readonly ReadOnlyCollection<IValueValidator> _validators;

    /// <summary>Creates an immutable positional argument definition.</summary>
    /// <param name="name">The diagnostic name of the positional argument.</param>
    /// <param name="valueType">The bound value type.</param>
    /// <param name="minimumValues">The minimum number of values accepted.</param>
    /// <param name="maximumValues">The maximum number, or <see langword="null"/> for a rest argument.</param>
    /// <param name="elementType">The element type for a rest argument.</param>
    /// <param name="allowsNull">Whether this definition permits a null value.</param>
    /// <param name="description">Optional display description.</param>
    /// <param name="isHidden">Whether ordinary help and completion hide this argument.</param>
    /// <param name="isSensitive">Whether values must be treated as sensitive.</param>
    /// <param name="defaultValuePolicy">The behavior when this positional is absent.</param>
    /// <param name="defaultValue">The constant used by <see cref="DefaultValuePolicy.Constant"/>.</param>
    /// <param name="defaultValueFactory">The factory used by <see cref="DefaultValuePolicy.Factory"/>.</param>
    /// <param name="validators">Ordered validators for available values.</param>
    /// <param name="defaultDisplay">Explicit non-sensitive text allowed in generated help.</param>
    /// <param name="converter">An exact scalar or collection-element conversion override.</param>
    public PositionalDefinition(
        string name,
        Type valueType,
        int minimumValues = 1,
        int? maximumValues = 1,
        Type? elementType = null,
        bool allowsNull = false,
        string? description = null,
        bool isHidden = false,
        bool isSensitive = false,
        DefaultValuePolicy defaultValuePolicy = DefaultValuePolicy.None,
        object? defaultValue = null,
        Func<object?>? defaultValueFactory = null,
        IEnumerable<IValueValidator>? validators = null,
        string? defaultDisplay = null,
        ValueConverterRegistration? converter = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(valueType);

        Name = name;
        ValueType = valueType;
        MinimumValues = minimumValues;
        MaximumValues = maximumValues;
        ElementType = elementType;
        AllowsNull = allowsNull;
        Description = description;
        IsHidden = isHidden;
        IsSensitive = isSensitive;
        DefaultValuePolicy = defaultValuePolicy;
        DefaultValue = defaultValue;
        DefaultValueFactory = defaultValueFactory;
        DefaultDisplay = defaultDisplay;
        Converter = converter;
        List<IValueValidator> validatorCopy = validators is null ? [] : [with(validators)];
        if (validatorCopy.Exists(static validator => validator is null))
        {
            throw new ArgumentException("Positional validators cannot contain null entries.", nameof(validators));
        }

        _validators = validatorCopy.AsReadOnly();
    }

    /// <summary>Gets the diagnostic name of the positional argument.</summary>
    public string Name { get; }

    /// <summary>Gets the bound value type.</summary>
    public Type ValueType { get; }

    /// <summary>Gets the minimum number of values accepted.</summary>
    public int MinimumValues { get; }

    /// <summary>Gets the maximum number of values, or <see langword="null"/> for a rest argument.</summary>
    public int? MaximumValues { get; }

    /// <summary>Gets the element type for a rest argument.</summary>
    public Type? ElementType { get; }

    /// <summary>Gets whether this definition permits a null value.</summary>
    public bool AllowsNull { get; }

    /// <summary>Gets the display description.</summary>
    public string? Description { get; }

    /// <summary>Gets the structured documentation for this argument.</summary>
    public CliDocumentation? Documentation { get; init; }

    /// <summary>Gets whether ordinary help and completion hide this argument.</summary>
    public bool IsHidden { get; }

    /// <summary>Gets whether values must be treated as sensitive.</summary>
    public bool IsSensitive { get; }

    /// <summary>Gets the behavior when this positional is absent.</summary>
    public DefaultValuePolicy DefaultValuePolicy { get; }

    /// <summary>Gets the constant used by <see cref="DefaultValuePolicy.Constant"/>.</summary>
    public object? DefaultValue { get; }

    /// <summary>Gets the factory used by <see cref="DefaultValuePolicy.Factory"/>.</summary>
    public Func<object?>? DefaultValueFactory { get; }

    /// <summary>Gets the ordered validators for available values.</summary>
    public IReadOnlyList<IValueValidator> Validators => _validators;

    /// <summary>Gets the allowed string values declared by a built-in validator, if any.</summary>
    public IReadOnlyList<string> AllowedValues =>
        _validators.OfType<IAllowedValues>().Select(static validator => validator.Values)
            .FirstOrDefault(static values => values.Count > 0) ?? [];

    /// <summary>Gets explicit display text for a declared default, when allowed.</summary>
    public string? DefaultDisplay { get; }

    /// <summary>Gets the definition-local scalar or element converter.</summary>
    public ValueConverterRegistration? Converter { get; }
}
