using Microsoft.CodeAnalysis;

namespace RoslynNullableGuard;

/// <summary>
/// Decides whether a compiler nullable warning (CS86xx) should be reported
/// again at a higher severity by the analyzer.
/// </summary>
public interface INullableDiagnosticUpgrader
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="diagnostic"/> is a nullable
    /// warning that must be upgraded according to <paramref name="options"/>.
    /// </summary>
    /// <param name="diagnostic">A diagnostic produced by the C# compiler.</param>
    /// <param name="options">Effective analyzer options for the compilation.</param>
    bool ShouldUpgrade(Diagnostic diagnostic, NullableGuardOptions options);

    /// <summary>
    /// Creates the upgraded diagnostic that mirrors <paramref name="source"/>
    /// at the severity configured in <paramref name="options"/>.
    /// </summary>
    /// <param name="source">The original compiler warning.</param>
    /// <param name="options">Effective analyzer options for the compilation.</param>
    Diagnostic Upgrade(Diagnostic source, NullableGuardOptions options);
}
