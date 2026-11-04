using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullableGuardAnalyzerGuardTests
{
    private const string Source = """
    public class C
    {
        void Take(string s) { }
        void M(string? x) { Take(x); }
    }
    """;

    [Fact]
    public void ShouldUpgrade_NullDiagnostic_ThrowsArgumentNullException()
    {
        var analyzer = new NullableGuardAnalyzer();

        var ex = Assert.Throws<ArgumentNullException>(
            () => analyzer.ShouldUpgrade(null!, NullableGuardOptions.Default));

        Assert.Equal("diagnostic", ex.ParamName);
    }

    [Fact]
    public void ShouldUpgrade_NullOptions_ThrowsArgumentNullException()
    {
        var analyzer = new NullableGuardAnalyzer();
        var diagnostic = Diagnostic.Create(
            "CS8602",
            "Test",
            "msg",
            DiagnosticSeverity.Warning,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            warningLevel: 1);

        var ex = Assert.Throws<ArgumentNullException>(
            () => analyzer.ShouldUpgrade(diagnostic, null!));

        Assert.Equal("options", ex.ParamName);
    }

    [Fact]
    public void Upgrade_NullSource_ThrowsArgumentNullException()
    {
        var analyzer = new NullableGuardAnalyzer();

        var ex = Assert.Throws<ArgumentNullException>(
            () => analyzer.Upgrade(null!, NullableGuardOptions.Default));

        Assert.Equal("source", ex.ParamName);
    }

    [Fact]
    public void Upgrade_NullOptions_ThrowsArgumentNullException()
    {
        var analyzer = new NullableGuardAnalyzer();
        var diagnostic = Diagnostic.Create(
            "CS8602",
            "Test",
            "msg",
            DiagnosticSeverity.Warning,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            warningLevel: 1);

        var ex = Assert.Throws<ArgumentNullException>(
            () => analyzer.Upgrade(diagnostic, null!));

        Assert.Equal("options", ex.ParamName);
    }

    [Fact]
    public void Locate_NullRoot_ThrowsArgumentNullException()
    {
        var (_, model) = TestCompilation.Create(Source);
        var analyzer = new NullableGuardAnalyzer();

        var ex = Assert.Throws<ArgumentNullException>(
            () => analyzer.Locate(null!, model, CancellationToken.None));

        Assert.Equal("root", ex.ParamName);
    }

    [Fact]
    public void Locate_NullSemanticModel_ThrowsArgumentNullException()
    {
        var (tree, _) = TestCompilation.Create(Source);
        var analyzer = new NullableGuardAnalyzer();

        var ex = Assert.Throws<ArgumentNullException>(
            () => analyzer.Locate(tree.GetRoot(), null!, CancellationToken.None));

        Assert.Equal("semanticModel", ex.ParamName);
    }

    [Fact]
    public void Locate_RootFromDifferentTree_ThrowsArgumentException()
    {
        var rootTree = CSharpSyntaxTree.ParseText(Source);
        var modelTree = CSharpSyntaxTree.ParseText(Source);
        var compilation = CSharpCompilation.Create(
            "MismatchedTrees",
            new[] { modelTree });
        var model = compilation.GetSemanticModel(modelTree);
        var analyzer = new NullableGuardAnalyzer();

        var ex = Assert.Throws<ArgumentException>(
            () => analyzer.Locate(rootTree.GetRoot(), model, CancellationToken.None));

        Assert.Equal("root", ex.ParamName);
        Assert.Equal("Root does not belong to the semantic model's syntax tree. (Parameter 'root')", ex.Message);
    }

    [Fact]
    public void Locate_NullArgumentThrowsBeforeEnumeration()
    {
        var analyzer = new NullableGuardAnalyzer();

        // Validation is eager: the throw happens at the call, not on the first MoveNext.
        Assert.Throws<ArgumentNullException>(
            () => analyzer.Locate(null!, null!, CancellationToken.None));
    }
}
