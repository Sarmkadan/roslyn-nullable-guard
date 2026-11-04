using Microsoft.CodeAnalysis.CSharp;

namespace RoslynNullableGuard.Tests;

public class MissingNullCheckTests
{
    [Fact]
    public void Constructor_NullExpression_ThrowsArgumentNullException()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => new MissingNullCheck(null!, symbol: null, NullCheckKind.Dereference));

        Assert.Equal("expression", ex.ParamName);
    }

    [Fact]
    public void Constructor_UndefinedKind_ThrowsArgumentOutOfRangeException()
    {
        var expression = SyntaxFactory.IdentifierName("x");

        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => new MissingNullCheck(expression, symbol: null, (NullCheckKind)42));

        Assert.Equal("kind", ex.ParamName);
    }

    [Fact]
    public void Constructor_ValidInput_ExposesExpressionLocation()
    {
        var expression = SyntaxFactory.IdentifierName("x");

        var check = new MissingNullCheck(expression, symbol: null, NullCheckKind.NonNullableArgument);

        Assert.Equal(expression.GetLocation(), check.Location);
    }
}
