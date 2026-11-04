using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullableGuardOptionsValidationTests
{
    [Fact]
    public void FromAnalyzerConfig_InvalidSeverity_YieldsOneProblemNamingKey()
    {
        var provider = new FakeAnalyzerConfigOptionsProvider(new()
        {
            [NullableGuardOptions.SeverityKey] = "loud",
        });
        var tree = CSharpSyntaxTree.ParseText("class C { }");

        var result = NullableGuardOptions.FromAnalyzerConfig(provider, tree, out var problems);

        var problem = Assert.Single(problems);
        Assert.Contains(NullableGuardOptions.SeverityKey, problem);
        Assert.Equal(DiagnosticSeverity.Error, result.Severity);
    }

    [Fact]
    public void FromAnalyzerConfig_ValidConfig_YieldsNoProblems()
    {
        var provider = new FakeAnalyzerConfigOptionsProvider(new()
        {
            [NullableGuardOptions.SeverityKey] = "warning",
            [NullableGuardOptions.UpgradeIdsKey] = "CS8600, CS8602",
            [NullableGuardOptions.FixStyleKey] = "guard_clause",
            [NullableGuardOptions.IncludeGeneratedKey] = "true",
        });
        var tree = CSharpSyntaxTree.ParseText("class C { }");

        NullableGuardOptions.FromAnalyzerConfig(provider, tree, out var problems);

        Assert.Empty(problems);
    }

    [Fact]
    public void FromAnalyzerConfig_InvalidValuesForEveryKey_ReportsEachKey()
    {
        var provider = new FakeAnalyzerConfigOptionsProvider(new()
        {
            [NullableGuardOptions.SeverityKey] = "loud",
            [NullableGuardOptions.UpgradeIdsKey] = "CS8600, CS1002",
            [NullableGuardOptions.FixStyleKey] = "magic",
            [NullableGuardOptions.IncludeGeneratedKey] = "yes",
        });
        var tree = CSharpSyntaxTree.ParseText("class C { }");

        NullableGuardOptions.FromAnalyzerConfig(provider, tree, out var problems);

        Assert.Equal(4, problems.Length);
        Assert.Single(problems, p => p.Contains(NullableGuardOptions.SeverityKey));
        Assert.Single(problems, p => p.Contains(NullableGuardOptions.UpgradeIdsKey) && p.Contains("CS1002"));
        Assert.Single(problems, p => p.Contains(NullableGuardOptions.FixStyleKey));
        Assert.Single(problems, p => p.Contains(NullableGuardOptions.IncludeGeneratedKey));
    }

    [Fact]
    public async Task Analyzer_InvalidSeverity_ReportsNg0003OncePerTree()
    {
        var provider = new FakeAnalyzerConfigOptionsProvider(new()
        {
            [NullableGuardOptions.SeverityKey] = "loud",
        });
        var compilation = CSharpCompilation.Create(
            "Validation",
            new[]
            {
                CSharpSyntaxTree.ParseText("#nullable enable\nclass A { }", path: "A.cs"),
                CSharpSyntaxTree.ParseText("#nullable enable\nclass B { }", path: "B.cs"),
            },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) });
        var analyzerOptions = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, provider);

        var diagnostics = await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new NullableGuardAnalyzer()), analyzerOptions)
            .GetAnalyzerDiagnosticsAsync();

        var ng0003 = diagnostics.Where(d => d.Id == NullableGuardAnalyzer.InvalidConfigurationId).ToArray();
        Assert.Equal(2, ng0003.Length);
        Assert.All(ng0003, d => Assert.Contains(NullableGuardOptions.SeverityKey, d.GetMessage()));
    }
}
