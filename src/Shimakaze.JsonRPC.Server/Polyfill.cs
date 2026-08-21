#if !NET11_0_OR_GREATER
#pragma warning disable
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Runtime.CompilerServices;

/// <summary>
/// Provides a common interface for accessing the contents of a union type at runtime.
/// </summary>
public interface IUnion
{
    /// <summary>
    /// Gets the value contained in the union, or <see langword="null" /> if the union has no value.
    /// </summary>
    object? Value { get; }
}

/// <summary>
/// Indicates that a class or struct is a union type, enabling compiler support for union behaviors.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class UnionAttribute : Attribute
{
}
#endif
