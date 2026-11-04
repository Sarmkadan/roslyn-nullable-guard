using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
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

    private static readonly Regex UpgradeIdPattern = new Regex("^CS86[0-9]{2}$", RegexOptions.CultureInvariant);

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
    /// Checks that this option set is internally consistent and well formed.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Severity"/> is <see cref="DiagnosticSeverity.Hidden"/> while <see cref="UpgradeIds"/>
    /// is non-empty, or an entry in <see cref="UpgradeIds"/> is not a <c>CS86\d\d</c> id.
    /// </exception>
    public void Validate()
    {
        if (Severity == DiagnosticSeverity.Hidden && !UpgradeIds.IsEmpty)
        {
            throw new InvalidOperationException(
                "Hidden severity with upgrade_ids is pointless: hidden upgrades have no effect.");
        }

        foreach (var id in UpgradeIds)
        {
            if (!UpgradeIdPattern.IsMatch(id))
            {
                throw new InvalidOperationException(
                    $"Upgrade id '{id}' is not a CS86xx nullable diagnostic id.");
            }
        }
    }

    /// <summary>
    /// Reads options for <paramref name="tree"/> from the analyzer config, falling
    /// back to <see cref="Default"/> for missing keys.
    /// </summary>
    /// <param name="provider">Analyzer config provider from the analysis context.</param>
    /// <param name="tree">Syntax tree whose options are requested.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="provider"/> or <paramref name="tree"/> is <c>null</c>.
    /// </exception>
    public static NullableGuardOptions FromAnalyzerConfig(AnalyzerConfigOptionsProvider provider, SyntaxTree tree)
    {
        return FromAnalyzerConfig(provider, tree, out _);
    }

    /// <summary>
    /// Reads options for <paramref name="tree"/> from the analyzer config, falling back to
    /// <see cref="Default"/> for missing or unparseable values, and reports those values in
    /// <paramref name="problems"/>.
    /// </summary>
    /// <param name="provider">Analyzer config provider from the analysis context.</param>
    /// <param name="tree">Syntax tree whose options are requested.</param>
    /// <param name="problems">
    /// One human-readable message per key whose value is present but unparseable; empty when the
    /// configuration is valid.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="provider"/> or <paramref name="tree"/> is <c>null</c>.
    /// </exception>
    public static NullableGuardOptions FromAnalyzerConfig(
        AnalyzerConfigOptionsProvider provider,
        SyntaxTree tree,
        out ImmutableArray<string> problems)
    {
        if (provider is null)
        {
            throw new ArgumentNullException(nameof(provider));
        }

        if (tree is null)
        {
            throw new ArgumentNullException(nameof(tree));
        }

        return Parse(provider.GetOptions(tree), out problems);
    }

    /// <summary>
    /// Reads options from an already-resolved set of analyzer config options, falling back to
    /// <see cref="Default"/> for missing or unparseable values.
    /// </summary>
    /// <param name="options">Analyzer config options for a syntax tree.</param>
    /// <returns>A new option set; never <c>null</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <c>null</c>.</exception>
    public static NullableGuardOptions FromAnalyzerConfig(AnalyzerConfigOptions options)
    {
        return Parse(options, out _);
    }

    private static NullableGuardOptions Parse(AnalyzerConfigOptions options, out ImmutableArray<string> problems)
    {
        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var issues = ImmutableArray.CreateBuilder<string>();

        var severity = Default.Severity;
        if (options.TryGetValue(SeverityKey, out var rawSeverity))
        {
            if (TryParseSeverity(rawSeverity, out var parsedSeverity))
            {
                severity = parsedSeverity;
            }
            else
            {
                issues.Add($"{SeverityKey}: '{rawSeverity}' is not one of error, warning, info, hidden");
            }
        }

        var upgradeIds = Default.UpgradeIds;
        if (options.TryGetValue(UpgradeIdsKey, out var rawUpgradeIds))
        {
            upgradeIds = ParseUpgradeIds(rawUpgradeIds);
            foreach (var entry in SplitUpgradeIds(rawUpgradeIds))
            {
                if (!UpgradeIdPattern.IsMatch(entry.ToUpperInvariant()))
                {
                    issues.Add($"{UpgradeIdsKey}: '{entry}' is not a CS86xx id");
                }
            }
        }

        var fixStyle = Default.FixStyle;
        if (options.TryGetValue(FixStyleKey, out var rawFixStyle))
        {
            if (TryParseFixStyle(rawFixStyle, out var parsedFixStyle))
            {
                fixStyle = parsedFixStyle;
            }
            else
            {
                issues.Add($"{FixStyleKey}: '{rawFixStyle}' is not one of throw, guard_clause, null_conditional");
            }
        }

        var includeGenerated = Default.IncludeGeneratedCode;
        if (options.TryGetValue(IncludeGeneratedKey, out var rawIncludeGenerated))
        {
            var trimmed = rawIncludeGenerated?.Trim();
            if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
            {
                includeGenerated = true;
            }
            else if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
            {
                includeGenerated = false;
            }
            else
            {
                issues.Add($"{IncludeGeneratedKey}: '{rawIncludeGenerated}' is not one of true, false");
            }
        }

        problems = issues.ToImmutable();

        return new NullableGuardOptions
        {
            Severity = severity,
            UpgradeIds = upgradeIds,
            FixStyle = fixStyle,
            IncludeGeneratedCode = includeGenerated,
        };
    }

    /// <summary>
    /// Parses the raw <see cref="UpgradeIdsKey"/> value into a set of CS86xx diagnostic ids.
    /// Entries may be separated by commas or semicolons; each entry is trimmed and uppercased,
    /// entries that are not <c>CS86\d\d</c> are dropped, and duplicates are removed.
    /// </summary>
    /// <example>
    /// <code>
    /// ParseUpgradeIds("CS8600, cs8602;CS8604;CS1002");
    /// // { "CS8600", "CS8602", "CS8604" } - CS1002 is outside CS86xx and is dropped.
    /// ParseUpgradeIds("   ");
    /// // ImmutableHashSet&lt;string&gt;.Empty - meaning "all CS86xx".
    /// </code>
    /// </example>
    /// <param name="value">Raw configuration value; may be <c>null</c> or blank.</param>
    /// <returns>
    /// The recognized ids, compared case-insensitively, or <see cref="ImmutableHashSet{T}.Empty"/>
    /// when <paramref name="value"/> is <c>null</c> or blank (meaning "all CS86xx").
    /// </returns>
    public static ImmutableHashSet<string> ParseUpgradeIds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ImmutableHashSet<string>.Empty;
        }

        var builder = ImmutableHashSet.CreateBuilder<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in SplitUpgradeIds(value))
        {
            var id = entry.ToUpperInvariant();
            if (UpgradeIdPattern.IsMatch(id))
            {
                builder.Add(id);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// Splits a raw <see cref="UpgradeIdsKey"/> value into its trimmed, non-blank entries, in order.
    /// Entries are not validated.
    /// </summary>
    private static IEnumerable<string> SplitUpgradeIds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            yield break;
        }

        foreach (var entry in value!.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = entry.Trim();
            if (trimmed.Length > 0)
            {
                yield return trimmed;
            }
        }
    }

    /// <summary>
    /// Parses a severity name as used by <see cref="SeverityKey"/>. Matching is case-insensitive
    /// and ignores surrounding whitespace. <c>suggestion</c> is an alias for <c>info</c>, and
    /// <c>silent</c> is an alias for <c>hidden</c>.
    /// </summary>
    /// <param name="value">Raw configuration value; may be <c>null</c> or empty.</param>
    /// <param name="severity">
    /// The parsed severity when the value is recognized; otherwise <see cref="DiagnosticSeverity.Error"/>.
    /// </param>
    /// <returns><c>true</c> if the value was recognized; otherwise <c>false</c>.</returns>
    public static bool TryParseSeverity(string? value, out DiagnosticSeverity severity)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "error":
                severity = DiagnosticSeverity.Error;
                return true;

            case "warning":
                severity = DiagnosticSeverity.Warning;
                return true;

            case "info":
            case "suggestion":
                severity = DiagnosticSeverity.Info;
                return true;

            case "hidden":
            case "silent":
                severity = DiagnosticSeverity.Hidden;
                return true;

            default:
                severity = DiagnosticSeverity.Error;
                return false;
        }
    }

    /// <summary>
    /// Parses a fix style token as used by <see cref="FixStyleKey"/>. Matching is case-insensitive
    /// and ignores surrounding whitespace. <c>guard</c> and <c>guardclause</c> are aliases for
    /// <c>guard_clause</c>; <c>nullconditional</c> and <c>elvis</c> are aliases for
    /// <c>null_conditional</c>.
    /// </summary>
    /// <param name="value">Raw configuration value; may be <c>null</c> or empty.</param>
    /// <param name="style">
    /// The parsed style when the value is recognized; otherwise <see cref="NullCheckFixStyle.Throw"/>.
    /// </param>
    /// <returns><c>true</c> if the value was recognized; otherwise <c>false</c>.</returns>
    public static bool TryParseFixStyle(string? value, out NullCheckFixStyle style)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "throw":
                style = NullCheckFixStyle.Throw;
                return true;

            case "guard_clause":
            case "guard":
            case "guardclause":
                style = NullCheckFixStyle.GuardClause;
                return true;

            case "null_conditional":
            case "nullconditional":
            case "elvis":
                style = NullCheckFixStyle.NullConditional;
                return true;

            default:
                style = NullCheckFixStyle.Throw;
                return false;
        }
    }

    /// <summary>
    /// Returns the canonical <c>.editorconfig</c> token for a fix style, as stored under
    /// <see cref="FixStyleKey"/>. The result is always accepted by <see cref="TryParseFixStyle"/>.
    /// </summary>
    /// <param name="style">The fix style to serialize.</param>
    /// <returns><c>throw</c>, <c>guard_clause</c>, or <c>null_conditional</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="style"/> is not a defined <see cref="NullCheckFixStyle"/> value.
    /// </exception>
    public static string ToConfigValue(NullCheckFixStyle style)
    {
        switch (style)
        {
            case NullCheckFixStyle.Throw:
                return "throw";

            case NullCheckFixStyle.GuardClause:
                return "guard_clause";

            case NullCheckFixStyle.NullConditional:
                return "null_conditional";

            default:
                throw new ArgumentOutOfRangeException(nameof(style), style, "Unknown fix style.");
        }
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
