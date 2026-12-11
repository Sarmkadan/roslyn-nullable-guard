using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullCheckSyntaxHelperExitTests
{
    [Fact]
    public void IsGuardedInEnclosingBlock_IteratorYieldBreakGuard_ReturnsTrue()
    {
        var source = """
        using System.Collections.Generic;
        public static class C
        {
            public static IEnumerable<char> Iterate(string? s)
            {
                if (s is null) yield break;
                foreach (var c in s) yield return c;
            }
        }
        """;

        Assert.True(IsGuardedAtLastUse(source, "s"));
    }

    [Fact]
    public void IsGuardedInEnclosingBlock_GotoGuard_ReturnsTrue()
    {
        var source = """
        public static class C
        {
            public static int M(string? s)
            {
                if (s is null) goto end;
                var n = s.Length;
                return n;
            end:
                return 0;
            }
        }
        """;

        Assert.True(IsGuardedAtLastUse(source, "s"));
    }

    [Fact]
    public void IsGuardedInEnclosingBlock_DoesNotReturnCallGuard_ReturnsTrue()
    {
        var source = """
        using System.Diagnostics.CodeAnalysis;
        public static class C
        {
            [DoesNotReturn]
            static void Fail() => throw new System.InvalidOperationException();

            public static int M(string? s)
            {
                if (s is null) Fail();
                return s.Length;
            }
        }
        """;

        Assert.True(IsGuardedAtLastUse(source, "s"));
    }

    [Fact]
    public void IsGuardedInEnclosingBlock_ReturningCallGuard_ReturnsFalse()
    {
        var source = """
        public static class C
        {
            static void Log() { }

            public static int M(string? s)
            {
                if (s is null) Log();
                return s.Length;
            }
        }
        """;

        Assert.False(IsGuardedAtLastUse(source, "s"));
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
