using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullCheckConditionTests
{
    [Theory]
    [InlineData("!(s is null)", true)]
    [InlineData("!(s == null)", true)]
    [InlineData("s is { }", true)]
    [InlineData("s is object", true)]
    [InlineData("!(s != null)", false)]
    [InlineData("s is { Length: 1 }", false)]
    public void IsGuardedInEnclosingBlock_NonNullCondition_MatchesExpected(string condition, bool expected)
    {
        var source = $$"""
        public static class C
        {
            public static int M(string? s)
            {
                if ({{condition}}) { _ = s.Length; }
                return 0;
            }
        }
        """;

        Assert.Equal(expected, IsGuardedAtLastUse(source, "s"));
    }

    [Theory]
    [InlineData("!(s is not null)", true)]
    [InlineData("s is not { }", true)]
    [InlineData("s is { Length: 1 }", false)]
    public void IsGuardedInEnclosingBlock_ExitOnNullCondition_MatchesExpected(string condition, bool expected)
    {
        var source = $$"""
        public static class C
        {
            public static int M(string? s)
            {
                if ({{condition}}) return 0;
                return s.Length;
            }
        }
        """;

        Assert.Equal(expected, IsGuardedAtLastUse(source, "s"));
    }

    private static bool IsGuardedAtLastUse(string source, string name)
    {
        var (tree, model) = TestCompilation.Create(source);
        var use = tree.GetRoot()
            .DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Last(identifier => identifier.Identifier.ValueText == name);

        return NullCheckSyntaxHelper.IsGuardedInEnclosingBlock(use, model, CancellationToken.None);
    }
}
