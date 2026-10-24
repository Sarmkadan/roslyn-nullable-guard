using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullableGuardOptionsTests
{
    [Fact]
    public void FromAnalyzerConfig_EmptyConfig_ReturnsDefault()
    {
        var result = NullableGuardOptions.FromAnalyzerConfig(Options(new()));

        var expected = NullableGuardOptions.Default;
        Assert.Equal(expected.Severity, result.Severity);
        Assert.Equal(expected.FixStyle, result.FixStyle);
        Assert.Equal(expected.IncludeGeneratedCode, result.IncludeGeneratedCode);
        Assert.True(expected.UpgradeIds.SetEquals(result.UpgradeIds));
    }

    [Fact]
    public void FromAnalyzerConfig_ProviderOverload_ReadsOptionsForTree()
    {
        var provider = new FakeAnalyzerConfigOptionsProvider(new()
        {
            [NullableGuardOptions.SeverityKey] = "warning",
        });
        var tree = CSharpSyntaxTree.ParseText("class C { }");

        var result = NullableGuardOptions.FromAnalyzerConfig(provider, tree);

        Assert.Equal(DiagnosticSeverity.Warning, result.Severity);
    }

    [Theory]
    [InlineData("warning", DiagnosticSeverity.Warning)]
    [InlineData("Info", DiagnosticSeverity.Info)]
    [InlineData("ERROR", DiagnosticSeverity.Error)]
    [InlineData("garbage", DiagnosticSeverity.Error)]
    public void FromAnalyzerConfig_Severity_ParsesOrFallsBackToError(string raw, DiagnosticSeverity expected)
    {
        var result = NullableGuardOptions.FromAnalyzerConfig(Options(NullableGuardOptions.SeverityKey, raw));

        Assert.Equal(expected, result.Severity);
    }

    [Fact]
    public void FromAnalyzerConfig_UpgradeIds_KeepsOnlyValidCs86xxIds()
    {
        var result = NullableGuardOptions.FromAnalyzerConfig(
            Options(NullableGuardOptions.UpgradeIdsKey, "CS8600, cs8602;CS9999,foo"));

        Assert.Equal(new[] { "CS8600", "CS8602" }, result.UpgradeIds.OrderBy(id => id));
    }

    [Theory]
    [InlineData("throw", NullCheckFixStyle.Throw)]
    [InlineData("guard_clause", NullCheckFixStyle.GuardClause)]
    [InlineData("null_conditional", NullCheckFixStyle.NullConditional)]
    [InlineData("not_a_style", NullCheckFixStyle.Throw)]
    public void FromAnalyzerConfig_FixStyle_ParsesOrFallsBackToThrow(string raw, NullCheckFixStyle expected)
    {
        var result = NullableGuardOptions.FromAnalyzerConfig(Options(NullableGuardOptions.FixStyleKey, raw));

        Assert.Equal(expected, result.FixStyle);
    }

    [Theory]
    [InlineData("TRUE", true)]
    [InlineData("true", true)]
    [InlineData("yes", false)]
    [InlineData("false", false)]
    public void FromAnalyzerConfig_IncludeGenerated_OnlyAcceptsTrueOrFalse(string raw, bool expected)
    {
        var result = NullableGuardOptions.FromAnalyzerConfig(Options(NullableGuardOptions.IncludeGeneratedKey, raw));

        Assert.Equal(expected, result.IncludeGeneratedCode);
    }

    [Theory]
    [InlineData("warning", DiagnosticSeverity.Warning)]
    [InlineData("  Error ", DiagnosticSeverity.Error)]
    [InlineData("info", DiagnosticSeverity.Info)]
    [InlineData("Suggestion", DiagnosticSeverity.Info)]
    [InlineData("hidden", DiagnosticSeverity.Hidden)]
    [InlineData("silent", DiagnosticSeverity.Hidden)]
    public void TryParseSeverity_RecognizedValues_ReturnTrue(string raw, DiagnosticSeverity expected)
    {
        var ok = NullableGuardOptions.TryParseSeverity(raw, out var severity);

        Assert.True(ok);
        Assert.Equal(expected, severity);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseSeverity_UnrecognizedValues_ReturnFalseAndError(string? raw)
    {
        var ok = NullableGuardOptions.TryParseSeverity(raw, out var severity);

        Assert.False(ok);
        Assert.Equal(DiagnosticSeverity.Error, severity);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseUpgradeIds_NullOrBlank_ReturnsEmpty(string? raw)
    {
        Assert.Empty(NullableGuardOptions.ParseUpgradeIds(raw));
    }

    [Fact]
    public void ParseUpgradeIds_DeduplicatesAndIgnoresCase()
    {
        var ids = NullableGuardOptions.ParseUpgradeIds("CS8600;cs8600, Cs8600");

        Assert.Single(ids);
        Assert.Contains("CS8600", ids);
        Assert.Contains("cs8600", ids);
    }

    [Theory]
    [InlineData("CS1002")]
    [InlineData("CS860")]
    [InlineData("CS86000")]
    [InlineData("NG0002")]
    public void ParseUpgradeIds_DropsIdsOutsideCs86xx(string raw)
    {
        Assert.Empty(NullableGuardOptions.ParseUpgradeIds(raw));
    }

    [Theory]
    [InlineData("throw", NullCheckFixStyle.Throw)]
    [InlineData("guard_clause", NullCheckFixStyle.GuardClause)]
    [InlineData("guard", NullCheckFixStyle.GuardClause)]
    [InlineData("GuardClause", NullCheckFixStyle.GuardClause)]
    [InlineData("null_conditional", NullCheckFixStyle.NullConditional)]
    [InlineData("nullconditional", NullCheckFixStyle.NullConditional)]
    [InlineData("  ELVIS ", NullCheckFixStyle.NullConditional)]
    public void TryParseFixStyle_RecognizedValues_ReturnTrue(string raw, NullCheckFixStyle expected)
    {
        var ok = NullableGuardOptions.TryParseFixStyle(raw, out var style);

        Assert.True(ok);
        Assert.Equal(expected, style);
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseFixStyle_UnrecognizedValues_ReturnFalseAndThrow(string? raw)
    {
        var ok = NullableGuardOptions.TryParseFixStyle(raw, out var style);

        Assert.False(ok);
        Assert.Equal(NullCheckFixStyle.Throw, style);
    }

    [Theory]
    [InlineData(NullCheckFixStyle.Throw)]
    [InlineData(NullCheckFixStyle.GuardClause)]
    [InlineData(NullCheckFixStyle.NullConditional)]
    public void ToConfigValue_RoundTripsThroughTryParseFixStyle(NullCheckFixStyle style)
    {
        var ok = NullableGuardOptions.TryParseFixStyle(NullableGuardOptions.ToConfigValue(style), out var parsed);

        Assert.True(ok);
        Assert.Equal(style, parsed);
    }

    private static FakeAnalyzerConfigOptions Options(Dictionary<string, string> values)
    {
        return new FakeAnalyzerConfigOptions(values);
    }

    private static FakeAnalyzerConfigOptions Options(string key, string value)
    {
        return new FakeAnalyzerConfigOptions(new() { [key] = value });
    }
}
