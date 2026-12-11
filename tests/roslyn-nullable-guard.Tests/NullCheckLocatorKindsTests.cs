using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullCheckLocatorKindsTests
{
    [Fact]
    public void Locate_NullableArgumentToNonNullableParameter_ReportsNonNullableArgument()
    {
        var source = """
        public class C
        {
            void Take(string s) { }
            void M(string? x) { Take(x); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.NonNullableArgument, site.Kind);
        Assert.Equal("x", site.Expression.ToString());
    }

    [Fact]
    public void Locate_NullForgivingArgument_ReportsNothing()
    {
        var source = """
        public class C
        {
            void Take(string s) { }
            void M(string? x) { Take(x!); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_CoalescedArgument_ReportsNothing()
    {
        var source = """
        public class C
        {
            void Take(string s) { }
            void M(string? x) { Take(x ?? ""); }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_NullableValueAssignedToNonNullableField_ReportsNonNullableAssignment()
    {
        var source = """
        public class C
        {
            string _f = "";
            void M(string? x) { _f = x; }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.NonNullableAssignment, site.Kind);
        Assert.Equal("x", site.Expression.ToString());
    }

    [Fact]
    public void Locate_NullableReturnedFromBlockBody_ReportsNonNullableReturn()
    {
        var source = """
        public class C
        {
            string M(string? x) { return x; }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.NonNullableReturn, site.Kind);
        Assert.Equal("x", site.Expression.ToString());
    }

    [Fact]
    public void Locate_NullableReturnedFromExpressionBody_ReportsNonNullableReturn()
    {
        var source = """
        public class C
        {
            string M(string? x) => x;
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.NonNullableReturn, site.Kind);
        Assert.Equal("x", site.Expression.ToString());
    }

    [Fact]
    public void Locate_NullableReturnFromNullableReturnType_ReportsNothing()
    {
        var source = """
        public class C
        {
            string? M(string? x) => x;
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_ArgumentAfterNullThrowGuard_ReportsNothing()
    {
        var source = """
        using System;

        public class C
        {
            void Take(string s) { }
            void M(string? x)
            {
                if (x == null) throw new Exception();
                Take(x);
            }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_NullableIntBoxedIntoObject_ReportsNothing()
    {
        var source = """
        public class C
        {
            void M(int? n) { object o = n; }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.DoesNotContain(sites, s => s.Kind == NullCheckKind.NonNullableAssignment);
    }

    [Fact]
    public void Locate_AssignmentInNullableDisableRegion_ReportsNothing()
    {
        var source = """
        public class C
        {
            void M(string? s)
            {
        #nullable disable
                string t = s;
        #nullable restore
            }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }
}
