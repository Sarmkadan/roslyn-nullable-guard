using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynNullableGuard;

/// <summary>
/// Configuration for the analyzer, read from <c>.editorconfig</c> under the
/// <c>nullable_guard.*</c> prefix or from <c>.globalconfig</c>.
/// </summary>
public sealed class NullableGuardOptions
{
    /// <summary>Key: <c>nullable_guard.severity</c> (error | warning | info).</summary>
    public const string SeverityKey = "nullable_guard.severity";

    /// <summary>Key: <c>nullable_guard.upgrade_ids</c>, comma-separated CS86xx list.</summary>
    public const string UpgradeIdsKey = "nullable_guard.upgrade_ids";

    /// <summary>Key: <c>nullable_guard.fix_style</c> (throw | guard_clause | null_conditional).</summary>
    public const string FixStyleKey = "nullable_guard.fix_style";

    /// <summary>Key: <c>nullable_guard.include_generated</c> (true | false).</summary>
    public const string IncludeGeneratedKey = "nullable_guard.include_generated";

    /// <summary>Gets the default option set.</summary>
    public static NullableGuardOptions Default { get; } = new NullableGuardOptions();

    /// <summary>Gets the severity applied to upgraded nullable diagnostics.</summary>
    public DiagnosticSeverity Severity { get; init; } = DiagnosticSeverity.Error;

    /// <summary>
    /// Gets the compiler diagnostic ids that are upgraded. Empty means "all CS86xx".
    /// </summary>
    public ImmutableHashSet<string> UpgradeIds { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>Gets the code shape the fixer emits when inserting a null check.</summary>
    public NullCheckFixStyle FixStyle { get; init; } = NullCheckFixStyle.Throw;

    /// <summary>Gets a value indicating whether generated files are analyzed.</summary>
    public bool IncludeGeneratedCode { get; init; }

    /// <summary>
    /// Reads options for <paramref name="tree"/> from the analyzer config, falling
    /// back to <see cref="Default"/> for missing keys.
    /// </summary>
    /// <param name="provider">Analyzer config provider from the analysis context.</param>
    /// <param name="tree">Syntax tree whose options are requested.</param>
    public static NullableGuardOptions FromAnalyzerConfig(AnalyzerConfigOptionsProvider provider, SyntaxTree tree)
    {
        throw new System.NotImplementedException();
    }
}

/// <summary>
/// Code shape used by the fixer when inserting a missing null check.
/// </summary>
public enum NullCheckFixStyle
{
    /// <summary><c>ArgumentNullException.ThrowIfNull(x);</c> or equivalent throw statement.</summary>
    Throw,

    /// <summary><c>if (x is null) return;</c> early-exit guard.</summary>
    GuardClause,

    /// <summary>Rewrite <c>x.Foo</c> as <c>x?.Foo</c>.</summary>
    NullConditional,
}
