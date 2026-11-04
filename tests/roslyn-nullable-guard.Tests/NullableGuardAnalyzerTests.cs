using Microsoft.CodeAnalysis;

namespace RoslynNullableGuard.Tests;

public class NullableGuardAnalyzerTests
{
    [Fact]
    public void SupportedDiagnostics_ContainsBothRules()
    {
        var analyzer = new NullableGuardAnalyzer();

        var ids = analyzer.SupportedDiagnostics.Select(d => d.Id).ToArray();

        Assert.Contains(NullableGuardAnalyzer.UpgradedWarningId, ids);
        Assert.Contains(NullableGuardAnalyzer.MissingNullCheckId, ids);
        Assert.Contains(NullableGuardAnalyzer.InvalidConfigurationId, ids);
    }

    [Fact]
    public void DefaultOptions_SeverityIsError()
    {
        Assert.Equal(DiagnosticSeverity.Error, NullableGuardOptions.Default.Severity);
        Assert.Equal(NullCheckFixStyle.Throw, NullableGuardOptions.Default.FixStyle);
        Assert.Empty(NullableGuardOptions.Default.UpgradeIds);
    }

    [Fact]
    public void CodeFix_TargetsMissingNullCheckOnly()
    {
        var fixer = new NullCheckCodeFixProvider();

        Assert.Equal(new[] { NullableGuardAnalyzer.MissingNullCheckId }, fixer.FixableDiagnosticIds);
    }
}
