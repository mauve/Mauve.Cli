#if NET10_0
#pragma warning disable IDE0130 // These types must use the namespace recognized by the C# union compiler.

namespace System.Runtime.CompilerServices;

/// <summary>Marks a type as a union for C# 15 when targeting .NET 10.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class UnionAttribute : Attribute;

/// <summary>Provides the active value of a C# 15 union when targeting .NET 10.</summary>
public interface IUnion
{
    /// <summary>Gets the active union case value.</summary>
    object? Value { get; }
}
#endif
