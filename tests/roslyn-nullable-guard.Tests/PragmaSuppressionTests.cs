using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynNullableGuard.Tests;

public class PragmaSuppressionTests
{
    [Fact]
    public async Task PragmaDisableBeforeDereference_ReportsNoNg0001()
    {
        var source = """
            public static class C
            {
                public static int M(string? s)
                {
            #pragma warning disable CS8602
                    return s.Length;
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, DefaultOptions());

        Assert.Empty(Upgraded(diagnostics));
    }

    [Fact]
    public async Task PragmaRestoreBeforeDereference_ReportsOneNg0001()
    {
        var source = """
            public static class C
            {
                public static int M(string? s)
                {
            #pragma warning disable CS8602
            #pragma warning restore CS8602
                    return s.Length;
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, DefaultOptions());

        Assert.Single(Upgraded(diagnostics));
    }

    [Fact]
    public async Task SpecificDiagnosticOptionSuppress_ReportsNoNg0001()
    {
        var source = """
            public static class C
            {
                public static int M(string? s)
                {
                    return s.Length;
                }
            }
            """;
        var options = DefaultOptions().WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic>
        {
            ["CS8602"] = ReportDiagnostic.Suppress,
        });

        var diagnostics = await AnalyzeAsync(source, options);

        Assert.Empty(Upgraded(diagnostics));
    }

    [Fact]
    public async Task BarePragmaDisable_ReportsNoNg0001()
    {
        var source = """
            public static class C
            {
                public static int M(string? s)
                {
            #pragma warning disable
                    return s.Length;
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, DefaultOptions());

        Assert.Empty(Upgraded(diagnostics));
    }

    private static CSharpCompilationOptions DefaultOptions()
    {
        return new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable);
    }

    private static ImmutableArray<Diagnostic> Upgraded(ImmutableArray<Diagnostic> diagnostics)
    {
        return diagnostics.Where(d => d.Id == NullableGuardAnalyzer.UpgradedWarningId).ToImmutableArray();
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, CSharpCompilationOptions options)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: "Pragma.cs");
        var compilation = CSharpCompilation.Create(
            "PragmaSuppression",
            new[] { tree },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            options);

        return await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new NullableGuardAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
    }
}
