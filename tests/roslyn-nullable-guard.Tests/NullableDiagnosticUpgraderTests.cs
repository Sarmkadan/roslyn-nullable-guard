using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace RoslynNullableGuard.Tests;

public class NullableDiagnosticUpgraderTests
{
    private const string NullDereferenceSource = """
        class C
        {
            void M()
            {
                string? s = null;
                s.ToString();
            }
        }
        """;

    private const string UnusedVariableSource = """
        class C
        {
            void M()
            {
                int unused = 5;
            }
        }
        """;

    [Fact]
    public void ShouldUpgrade_Cs8602_WithDefaultOptions_ReturnsTrue()
    {
        var upgrader = CreateUpgrader();
        var diagnostic = FindDiagnostic(NullDereferenceSource, "CS8602");

        Assert.True(upgrader.ShouldUpgrade(diagnostic, NullableGuardOptions.Default));
    }

    [Fact]
    public void ShouldUpgrade_Cs8602_WhenOnlyCs8600IsConfigured_ReturnsFalse()
    {
        var upgrader = CreateUpgrader();
        var diagnostic = FindDiagnostic(NullDereferenceSource, "CS8602");
        var options = new NullableGuardOptions
        {
            UpgradeIds = ImmutableHashSet.Create("CS8600"),
        };

        Assert.False(upgrader.ShouldUpgrade(diagnostic, options));
    }

    [Fact]
    public void ShouldUpgrade_Cs8602_WhenLowercaseIdIsConfigured_ReturnsTrue()
    {
        var upgrader = CreateUpgrader();
        var diagnostic = FindDiagnostic(NullDereferenceSource, "CS8602");
        var options = new NullableGuardOptions
        {
            UpgradeIds = NullableGuardOptions.ParseUpgradeIds("cs8602"),
        };

        Assert.True(upgrader.ShouldUpgrade(diagnostic, options));
    }

    [Fact]
    public void ShouldUpgrade_NonNullableDiagnostic_ReturnsFalse()
    {
        var upgrader = CreateUpgrader();
        var diagnostic = FindDiagnostic(UnusedVariableSource, "CS0219");

        Assert.False(upgrader.ShouldUpgrade(diagnostic, NullableGuardOptions.Default));
    }

    [Fact]
    public void ShouldUpgrade_AlreadyAtConfiguredSeverity_ReturnsFalse()
    {
        var upgrader = CreateUpgrader();
        var diagnostic = FindDiagnostic(NullDereferenceSource, "CS8602");
        var options = new NullableGuardOptions
        {
            Severity = DiagnosticSeverity.Warning,
        };

        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.False(upgrader.ShouldUpgrade(diagnostic, options));
    }

    [Fact]
    public void Upgrade_Cs8602_ReturnsDiagnosticMirroringSource()
    {
        var upgrader = CreateUpgrader();
        var source = FindDiagnostic(NullDereferenceSource, "CS8602");
        var options = NullableGuardOptions.Default;

        var upgraded = upgrader.Upgrade(source, options);

        Assert.Equal(NullableGuardAnalyzer.UpgradedWarningId, upgraded.Id);
        Assert.Equal(options.Severity, upgraded.Severity);
        Assert.Equal(source.Location, upgraded.Location);
        Assert.Contains("CS8602", upgraded.GetMessage());
        Assert.Equal("CS8602", upgraded.Properties[NullableGuardAnalyzer.OriginalIdProperty]);
    }

    private static NullableGuardAnalyzer CreateUpgrader()
    {
        return new NullableGuardAnalyzer();
    }

    private static Diagnostic FindDiagnostic(string source, string id)
    {
        var diagnostic = CompileDiagnostics(source).SingleOrDefault(d => d.Id == id);

        Assert.NotNull(diagnostic);
        return diagnostic!;
    }

    private static ImmutableArray<Diagnostic> CompileDiagnostics(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(
            source,
            new CSharpParseOptions(LanguageVersion.Latest));

        var compilation = CSharpCompilation.Create(
            "NullableUpgraderTests",
            new[] { syntaxTree },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        return compilation.GetDiagnostics();
    }
}
