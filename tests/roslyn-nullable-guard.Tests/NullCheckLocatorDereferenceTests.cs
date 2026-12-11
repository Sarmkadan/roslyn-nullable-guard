using Microsoft.CodeAnalysis;
using RoslynNullableGuard.Tests.TestHelpers;

namespace RoslynNullableGuard.Tests;

public class NullCheckLocatorDereferenceTests
{
    private const string UserType = """
        public class User
        {
            public string Name { get; set; } = "";
        }
        """;

    [Fact]
    public void Locate_UnguardedDereference_ReportsReceiver()
    {
        var source = UserType + """

        public class Greeter
        {
            public string Greet(User? u) => u.Name;
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.Dereference, site.Kind);
        Assert.Equal("u", site.Expression.ToString());
        Assert.IsAssignableFrom<IParameterSymbol>(site.Symbol);
    }

    [Fact]
    public void Locate_NullCheckIfReturns_ReportsNothing()
    {
        var source = UserType + """

        public class Greeter
        {
            public string Greet(User? u)
            {
                if (u is null) return "";
                return u.Name;
            }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_ThrowIfNullGuard_ReportsNothing()
    {
        var source = "using System;\n" + UserType + """

        public class Greeter
        {
            public string Greet(User? u)
            {
                ArgumentNullException.ThrowIfNull(u);
                return u.Name;
            }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_NullConditionalAccess_ReportsNothing()
    {
        var source = UserType + """

        public class Greeter
        {
            public string? Greet(User? u) => u?.Name;
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_NonNullableParameter_ReportsNothing()
    {
        var source = UserType + """

        public class Greeter
        {
            public string Greet(User u) => u.Name;
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_NullableDisabledRegion_ReportsNothing()
    {
        var source = UserType + """

        public class Greeter
        {
        #nullable disable
            public string Greet(User? u) => u.Name;
        #nullable restore
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_CancelledToken_ThrowsOnEnumeration()
    {
        var source = UserType + """

        public class Greeter
        {
            public string Greet(User? u) => u.Name;
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Locate is an iterator: the cancellation check runs when the sequence is enumerated, not when it is called.
        Assert.Throws<OperationCanceledException>(
            () => analyzer.Locate(tree.GetRoot(), model, cts.Token).ToList());
    }

    [Fact]
    public void Locate_GuardThenReassignedFromNullableCall_ReportsDereference()
    {
        var source = """
        public class Greeter
        {
            private static string? Find() => null;

            public int Measure(string? s)
            {
                if (s is null) return 0;
                s = Find();
                return s.Length;
            }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.Dereference, site.Kind);
        Assert.Equal("s", site.Expression.ToString());
    }

    [Fact]
    public void Locate_GuardThenAssignedNonNullLiteral_ReportsNothing()
    {
        var source = """
        public class Greeter
        {
            public int Measure(string? s)
            {
                if (s is null) return 0;
                s = "x";
                return s.Length;
            }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        Assert.Empty(sites);
    }

    [Fact]
    public void Locate_GuardThenOutArgumentReassign_ReportsDereference()
    {
        var source = """
        public class Greeter
        {
            private static bool TryGet(out string? v)
            {
                v = null;
                return false;
            }

            public int Measure(string? s)
            {
                if (s is null) return 0;
                TryGet(out s);
                return s.Length;
            }
        }
        """;
        var (tree, model) = TestCompilation.Create(source);
        var analyzer = new NullableGuardAnalyzer();

        var sites = analyzer.Locate(tree.GetRoot(), model, CancellationToken.None).ToList();

        var site = Assert.Single(sites);
        Assert.Equal(NullCheckKind.Dereference, site.Kind);
        Assert.Equal("s", site.Expression.ToString());
    }
}
