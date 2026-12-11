using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class ConfigProblemReportingTests
{
    [Fact]
    public async Task SameAnalyzerInstance_InvalidSeverity_ReportsNg0003InEveryCompilation()
    {
        var provider = new FakeAnalyzerConfigOptionsProvider(new()
        {
            [NullableGuardOptions.SeverityKey] = "loud",
        });
        var compilation = CSharpCompilation.Create(
            "Reuse",
            new[] { CSharpSyntaxTree.ParseText("#nullable enable\nclass A { }", path: "A.cs") },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) });
        var analyzerOptions = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, provider);
        var sharedAnalyzer = new NullableGuardAnalyzer();
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(sharedAnalyzer);

        var first = await compilation.WithAnalyzers(analyzers, analyzerOptions).GetAnalyzerDiagnosticsAsync();
        var second = await compilation.WithAnalyzers(analyzers, analyzerOptions).GetAnalyzerDiagnosticsAsync();

        Assert.Single(first, d => d.Id == NullableGuardAnalyzer.InvalidConfigurationId);
        Assert.Single(second, d => d.Id == NullableGuardAnalyzer.InvalidConfigurationId);
    }
}
