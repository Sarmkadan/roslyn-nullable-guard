using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace RoslynNullableGuard;

/// <summary>
/// Describes one site where a possibly-null expression is used without a guard.
/// </summary>
public sealed class MissingNullCheck
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MissingNullCheck"/> class.
    /// </summary>
    /// <param name="expression">The expression whose value may be <see langword="null"/>.</param>
    /// <param name="symbol">Symbol the expression resolves to, if any.</param>
    /// <param name="kind">How the value is consumed at this site.</param>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a defined <see cref="NullCheckKind"/> value.</exception>
    public MissingNullCheck(SyntaxNode expression, ISymbol? symbol, NullCheckKind kind)
    {
        if (expression is null)
        {
            throw new ArgumentNullException(nameof(expression));
        }

        if (!Enum.IsDefined(typeof(NullCheckKind), kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown null check kind.");
        }

        Expression = expression;
        Symbol = symbol;
        Kind = kind;
    }

    /// <summary>Gets the expression that may evaluate to <see langword="null"/>.</summary>
    public SyntaxNode Expression { get; }

    /// <summary>Gets the symbol behind <see cref="Expression"/>, or <see langword="null"/> when unresolved.</summary>
    public ISymbol? Symbol { get; }

    /// <summary>Gets the way the value is consumed.</summary>
    public NullCheckKind Kind { get; }

    /// <summary>Gets the source location of <see cref="Expression"/>.</summary>
    public Location Location => Expression.GetLocation();

    /// <summary>Gets the symbol name behind <see cref="Expression"/>, falling back to the expression text.</summary>
    public string SymbolName => Symbol?.Name ?? Expression.ToString();

    /// <summary>
    /// Builds the NG0002 diagnostic for this site at the severity and fix style from <paramref name="options"/>.
    /// </summary>
    /// <param name="options">Analyzer options for the syntax tree containing <see cref="Expression"/>.</param>
    /// <returns>A diagnostic ready to report.</returns>
    public Diagnostic ToDiagnostic(NullableGuardOptions options)
    {
        var properties = ImmutableDictionary<string, string?>.Empty
            .Add(NullableGuardAnalyzer.KindProperty, Kind.ToString())
            .Add(NullableGuardAnalyzer.FixStyleProperty, NullableGuardOptions.ToConfigValue(options.FixStyle));

        return Diagnostic.Create(
            NullableGuardAnalyzer.MissingNullCheckRule,
            Location,
            options.Severity,
            additionalLocations: null,
            properties: properties,
            messageArgs: Expression.ToString().Trim());
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"{Kind}: {SymbolName} @ {Location.GetLineSpan().StartLinePosition}";
    }
}

/// <summary>
/// Classifies how a possibly-null value is consumed.
/// </summary>
public enum NullCheckKind
{
    /// <summary>Member access or invocation on the value (<c>x.Foo</c>, <c>x()</c>).</summary>
    Dereference,

    /// <summary>Value passed to a parameter declared as non-nullable.</summary>
    NonNullableArgument,

    /// <summary>Value assigned to a non-nullable field, property or local.</summary>
    NonNullableAssignment,

    /// <summary>Value returned from a method declared with a non-nullable return type.</summary>
    NonNullableReturn,
}
