using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class ArgumentMappingTests
{
    [Fact]
    public void Locate_PositionalArgument_ReportsSiteOnMatchingParameter()
    {
        var source = """
        public class C
        {
            void F(string? a, string b) { }
            void M(string? a, string? s) { F(a, s); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.NonNullableArgument, site.Kind);
        Assert.Equal("s", site.Expression.ToString());
        Assert.Equal("b", site.Symbol!.Name);
    }

    [Fact]
    public void Locate_NamedArgumentOutOfOrder_ReportsSiteOnNamedParameter()
    {
        var source = """
        public class C
        {
            void F(string? a, string b) { }
            void M(string? x, string? s) { F(b: s, a: x); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal("s", site.Expression.ToString());
        Assert.Equal("b", site.Symbol!.Name);
    }

    [Fact]
    public void Locate_ParamsExpandedArgument_ReportsSiteOnElement()
    {
        var source = """
        public class C
        {
            void P(params string[] items) { }
            void M(string? s) { P("x", s); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.NonNullableArgument, site.Kind);
        Assert.Equal("s", site.Expression.ToString());
    }

    [Fact]
    public void Locate_ParamsNullableElement_ReportsNothing()
    {
        var source = """
        public class C
        {
            void P(params string?[] items) { }
            void M(string? s) { P("x", s); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_ReducedExtensionInvocation_ReportsSiteOnParameterAfterReceiver()
    {
        var source = """
        public static class E
        {
            public static void Ext(this string self, string other) { }
        }
        public class C
        {
            void M(string s2, string? s) { s2.Ext(s); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal("s", site.Expression.ToString());
        Assert.Equal("other", site.Symbol!.Name);
    }

    [Fact]
    public void Locate_StaticFormExtensionInvocation_ReportsSiteOnParameterAfterReceiver()
    {
        var source = """
        public static class E
        {
            public static void Ext(this string self, string other) { }
        }
        public class C
        {
            void M(string t, string? s) { E.Ext(t, s); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal("s", site.Expression.ToString());
        Assert.Equal("other", site.Symbol!.Name);
    }
}
