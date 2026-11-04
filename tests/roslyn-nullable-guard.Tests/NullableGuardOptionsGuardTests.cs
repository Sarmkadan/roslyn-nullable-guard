using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullableGuardOptionsGuardTests
{
    [Fact]
    public void FromAnalyzerConfig_NullProvider_ThrowsWithParamName()
    {
        var tree = CSharpSyntaxTree.ParseText("class C { }");

        var ex = Assert.Throws<ArgumentNullException>(
            () => NullableGuardOptions.FromAnalyzerConfig(null!, tree));

        Assert.Equal("provider", ex.ParamName);
    }

    [Fact]
    public void FromAnalyzerConfig_NullTree_ThrowsWithParamName()
    {
        var provider = new FakeAnalyzerConfigOptionsProvider(new());

        var ex = Assert.Throws<ArgumentNullException>(
            () => NullableGuardOptions.FromAnalyzerConfig(provider, null!));

        Assert.Equal("tree", ex.ParamName);
    }

    [Fact]
    public void FromAnalyzerConfig_NullOptions_ThrowsWithParamName()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => NullableGuardOptions.FromAnalyzerConfig((AnalyzerConfigOptions)null!));

        Assert.Equal("options", ex.ParamName);
    }

    [Fact]
    public void Validate_Default_DoesNotThrow()
    {
        NullableGuardOptions.Default.Validate();
    }

    [Fact]
    public void Validate_UpgradeIdOutsideCs86xx_ThrowsNamingTheId()
    {
        var options = new NullableGuardOptions { UpgradeIds = ImmutableHashSet.Create("CS0219") };

        var ex = Assert.Throws<InvalidOperationException>(options.Validate);

        Assert.Contains("CS0219", ex.Message);
    }

    [Fact]
    public void Validate_HiddenSeverityWithUpgradeIds_Throws()
    {
        var options = new NullableGuardOptions
        {
            Severity = DiagnosticSeverity.Hidden,
            UpgradeIds = ImmutableHashSet.Create("CS8600"),
        };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }
}
