using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynNullableGuard;

/// <summary>
/// Syntax and symbol helpers shared by <see cref="NullableGuardAnalyzer"/> and
/// <see cref="NullCheckCodeFixProvider"/> to decide whether a possibly-null expression
/// is already guarded by a preceding check.
/// </summary>
internal static class NullCheckSyntaxHelper
{
    /// <summary>
    /// Returns true when <paramref name="expression"/> is guarded by a null check that precedes it
    /// in the same block or in an enclosing block. Recognised guards on the same symbol:
    /// <list type="bullet">
    /// <item><c>if (x is null) return/throw/continue/break/yield break/goto/[DoesNotReturn] call;</c> (also <c>== null</c>, and <c>||</c> operands)</item>
    /// <item><c>ArgumentNullException.ThrowIfNull(x);</c></item>
    /// <item><c>x ??= ...;</c></item>
    /// <item><c>if (x is not null) { ... }</c> or <c>if (x != null) { ... }</c> with the expression inside the block (also <c>&amp;&amp;</c> operands)</item>
    /// </list>
    /// Symbols are compared with <see cref="SymbolEqualityComparer.Default"/>. This is a syntactic
    /// heuristic: a guard in the same block is cleared by a later <c>=</c> from a possibly-null value
    /// or by an <c>out</c>/<c>ref</c> argument on the same symbol, but other flow (branches, loops,
    /// writes through receivers) is not tracked.
    /// </summary>
    /// <param name="expression">The possibly-null expression being used.</param>
    /// <param name="model">Semantic model for the tree containing <paramref name="expression"/>.</param>
    /// <param name="ct">Token used to abort the scan.</param>
    /// <returns><see langword="true"/> if a guard is found; otherwise <see langword="false"/>.</returns>
    internal static bool IsGuardedInEnclosingBlock(ExpressionSyntax expression, SemanticModel model, CancellationToken ct)
    {
        SyntaxNode child = expression;
        SyntaxNode? node = expression.Parent;
        while (node != null)
        {
            ct.ThrowIfCancellationRequested();

            if (node is BlockSyntax block && IsGuardedByPrecedingStatement(block, expression, model, ct))
            {
                return true;
            }

            if (node is IfStatementSyntax ifStatement
                && ifStatement.Statement == child
                && ImpliesNonNull(ifStatement.Condition, whenTrue: true, expression, model, ct))
            {
                return true;
            }

            child = node;
            node = node.Parent;
        }

        return false;
    }

    /// <summary>
    /// Returns the nearest statement enclosing <paramref name="node"/>, starting with <paramref name="node"/> itself.
    /// Returns <see langword="null"/> when the node sits in an expression-bodied member (<c>=&gt; expr</c>)
    /// before any statement is reached.
    /// </summary>
    /// <param name="node">The node to start from.</param>
    /// <returns>The containing statement, or <see langword="null"/>.</returns>
    internal static StatementSyntax? GetContainingStatement(SyntaxNode node)
    {
        for (SyntaxNode? current = node; current != null; current = current.Parent)
        {
            if (current is StatementSyntax statement)
            {
                return statement;
            }

            if (current is ArrowExpressionClauseSyntax)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the symbol behind an identifier or a simple member access.
    /// </summary>
    /// <param name="expression">The expression to resolve.</param>
    /// <param name="model">Semantic model for the tree containing <paramref name="expression"/>.</param>
    /// <param name="ct">Token used to abort the lookup.</param>
    /// <returns>
    /// The <see cref="ILocalSymbol"/>, <see cref="IParameterSymbol"/>, <see cref="IFieldSymbol"/>
    /// or <see cref="IPropertySymbol"/> the expression binds to; otherwise <see langword="null"/>.
    /// </returns>
    internal static ISymbol? GetLocalOrParameterSymbol(ExpressionSyntax expression, SemanticModel model, CancellationToken ct)
    {
        if (expression is not (IdentifierNameSyntax or MemberAccessExpressionSyntax))
        {
            return null;
        }

        var symbol = model.GetSymbolInfo(expression, ct).Symbol;
        return symbol is ILocalSymbol or IParameterSymbol or IFieldSymbol or IPropertySymbol
            ? symbol
            : null;
    }

    /// <summary>
    /// Checks the statements of <paramref name="block"/> that end before <paramref name="expression"/>.
    /// A guard is cleared by a later statement that may write a possibly-null value to the same reference.
    /// </summary>
    private static bool IsGuardedByPrecedingStatement(BlockSyntax block, ExpressionSyntax expression, SemanticModel model, CancellationToken ct)
    {
        var guarded = false;
        foreach (var statement in block.Statements)
        {
            if (statement.Span.End > expression.SpanStart)
            {
                break;
            }

            if (guarded && MayReassignPossiblyNull(statement, expression, model, ct))
            {
                guarded = false;
            }

            if (IsGuardStatement(statement, expression, model, ct))
            {
                guarded = true;
            }
        }

        return guarded;
    }

    /// <summary>
    /// Returns true if <paramref name="statement"/> (including nested statements) assigns a possibly-null value to
    /// <paramref name="target"/>, passes it as an <c>out</c> or <c>ref</c> argument, or assigns to it inside a tuple
    /// deconstruction. A simple assignment whose right-hand side is proven non-null does not count.
    /// </summary>
    private static bool MayReassignPossiblyNull(StatementSyntax statement, ExpressionSyntax target, SemanticModel model, CancellationToken ct)
    {
        foreach (var node in statement.DescendantNodesAndSelf())
        {
            ct.ThrowIfCancellationRequested();

            if (node is ArgumentSyntax argument
                && (argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword))
                && IsSameReference(argument.Expression, target, model, ct))
            {
                return true;
            }

            if (node is not AssignmentExpressionSyntax assignment
                || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
            {
                continue;
            }

            if (assignment.Left is TupleExpressionSyntax tuple)
            {
                foreach (var element in tuple.Arguments)
                {
                    if (IsSameReference(element.Expression, target, model, ct))
                    {
                        return true;
                    }
                }

                continue;
            }

            if (IsSameReference(assignment.Left, target, model, ct)
                && model.GetTypeInfo(assignment.Right, ct).Nullability.FlowState != NullableFlowState.NotNull)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true if <paramref name="statement"/> makes <paramref name="target"/> non-null for the code that follows it.
    /// </summary>
    private static bool IsGuardStatement(StatementSyntax statement, ExpressionSyntax target, SemanticModel model, CancellationToken ct)
    {
        switch (statement)
        {
            case IfStatementSyntax ifStatement:
                return ImpliesNonNull(ifStatement.Condition, whenTrue: false, target, model, ct)
                    && IsExit(ifStatement.Statement, model, ct);

            case ExpressionStatementSyntax expressionStatement:
                if (expressionStatement.Expression is AssignmentExpressionSyntax assignment)
                {
                    return assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                        && IsSameReference(assignment.Left, target, model, ct);
                }

                return expressionStatement.Expression is InvocationExpressionSyntax invocation
                    && IsThrowIfNull(invocation, model, ct)
                    && invocation.ArgumentList.Arguments.Count > 0
                    && IsSameReference(invocation.ArgumentList.Arguments[0].Expression, target, model, ct);

            default:
                return false;
        }
    }

    /// <summary>
    /// Returns true if <paramref name="statement"/> is a jump (see <see cref="IsJump"/>) or a block whose last statement is one.
    /// </summary>
    private static bool IsExit(StatementSyntax statement, SemanticModel model, CancellationToken ct)
    {
        if (statement is BlockSyntax block)
        {
            return block.Statements.Count > 0
                && IsJump(block.Statements[block.Statements.Count - 1], model, ct);
        }

        return IsJump(statement, model, ct);
    }

    /// <summary>
    /// Returns true if <paramref name="statement"/> leaves the enclosing flow: <c>return</c>, <c>throw</c>,
    /// <c>continue</c>, <c>break</c>, <c>yield break</c>, <c>goto</c>, or a call to a method annotated
    /// <c>[DoesNotReturn]</c> as an expression statement.
    /// </summary>
    private static bool IsJump(StatementSyntax statement, SemanticModel model, CancellationToken ct)
    {
        switch (statement)
        {
            case ReturnStatementSyntax or ThrowStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax or GotoStatementSyntax:
                return true;

            case YieldStatementSyntax yield:
                return yield.IsKind(SyntaxKind.YieldBreakStatement);

            case ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation }:
                return IsDoesNotReturn(invocation, model, ct);

            default:
                return false;
        }
    }

    /// <summary>
    /// Returns true if <paramref name="invocation"/> binds to a method annotated with
    /// <c>System.Diagnostics.CodeAnalysis.DoesNotReturnAttribute</c>.
    /// </summary>
    private static bool IsDoesNotReturn(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken ct)
    {
        if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol method)
        {
            return false;
        }

        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.DoesNotReturnAttribute")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true if <paramref name="invocation"/> calls <c>System.ArgumentNullException.ThrowIfNull</c>.
    /// </summary>
    private static bool IsThrowIfNull(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken ct)
    {
        return model.GetSymbolInfo(invocation, ct).Symbol is IMethodSymbol method
            && method.Name == "ThrowIfNull"
            && method.ContainingType?.ToDisplayString() == "System.ArgumentNullException";
    }

    /// <summary>
    /// Returns true if <paramref name="condition"/> evaluates to <paramref name="whenTrue"/> only when
    /// <paramref name="target"/> is non-null. For <c>whenTrue</c> that means <c>x is not null</c> / <c>x != null</c>
    /// (reached through <c>&amp;&amp;</c>); for <c>!whenTrue</c> it means <c>x is null</c> / <c>x == null</c>
    /// (reached through <c>||</c>), so the failing branch of <c>if (x is null || ...)</c> proves non-null.
    /// </summary>
    private static bool ImpliesNonNull(ExpressionSyntax condition, bool whenTrue, ExpressionSyntax target, SemanticModel model, CancellationToken ct)
    {
        condition = Unwrap(condition);

        if (condition is PrefixUnaryExpressionSyntax negation && negation.IsKind(SyntaxKind.LogicalNotExpression))
        {
            return ImpliesNonNull(negation.Operand, !whenTrue, target, model, ct);
        }

        if (whenTrue
                ? IsNotNullTest(condition, target, model, ct)
                : IsNullTest(condition, target, model, ct))
        {
            return true;
        }

        if (condition is not BinaryExpressionSyntax binary)
        {
            return false;
        }

        var connective = whenTrue ? SyntaxKind.LogicalAndExpression : SyntaxKind.LogicalOrExpression;
        return binary.IsKind(connective)
            && (ImpliesNonNull(binary.Left, whenTrue, target, model, ct)
                || ImpliesNonNull(binary.Right, whenTrue, target, model, ct));
    }

    /// <summary>
    /// Matches <c>target is null</c>, <c>target is not { }</c> or <c>target == null</c> (either operand order).
    /// </summary>
    private static bool IsNullTest(ExpressionSyntax condition, ExpressionSyntax target, SemanticModel model, CancellationToken ct)
    {
        if (condition is IsPatternExpressionSyntax isPattern)
        {
            return ((isPattern.Pattern is ConstantPatternSyntax constant && IsNullLiteral(constant.Expression))
                    || IsNotEmptyRecursivePattern(isPattern.Pattern))
                && IsSameReference(isPattern.Expression, target, model, ct);
        }

        return condition is BinaryExpressionSyntax binary
            && binary.IsKind(SyntaxKind.EqualsExpression)
            && IsNullComparison(binary, target, model, ct);
    }

    /// <summary>
    /// Matches <c>target is not null</c>, <c>target is { }</c>, <c>target is object</c> or <c>target != null</c>
    /// (either operand order for the null comparison).
    /// </summary>
    private static bool IsNotNullTest(ExpressionSyntax condition, ExpressionSyntax target, SemanticModel model, CancellationToken ct)
    {
        if (condition is IsPatternExpressionSyntax isPattern)
        {
            return (IsNotNullPattern(isPattern.Pattern) || IsEmptyRecursivePattern(isPattern.Pattern))
                && IsSameReference(isPattern.Expression, target, model, ct);
        }

        // "x is object" is a binary is-expression, not a pattern.
        if (condition is BinaryExpressionSyntax isExpression && isExpression.IsKind(SyntaxKind.IsExpression))
        {
            return IsObjectType(isExpression.Right, model, ct)
                && IsSameReference(isExpression.Left, target, model, ct);
        }

        return condition is BinaryExpressionSyntax binary
            && binary.IsKind(SyntaxKind.NotEqualsExpression)
            && IsNullComparison(binary, target, model, ct);
    }

    /// <summary>
    /// Returns true for <c>not null</c>, which excludes <c>null</c> for a reference type.
    /// </summary>
    private static bool IsNotNullPattern(PatternSyntax pattern)
    {
        return pattern is UnaryPatternSyntax notPattern
            && notPattern.IsKind(SyntaxKind.NotPattern)
            && notPattern.Pattern is ConstantPatternSyntax constant
            && IsNullLiteral(constant.Expression);
    }

    /// <summary>
    /// Returns true when <paramref name="type"/> binds to <see cref="object"/>. For a reference type, <c>is object</c>
    /// is equivalent to <c>is not null</c>.
    /// </summary>
    private static bool IsObjectType(ExpressionSyntax type, SemanticModel model, CancellationToken ct)
    {
        return model.GetSymbolInfo(type, ct).Symbol is ITypeSymbol { SpecialType: SpecialType.System_Object };
    }

    /// <summary>
    /// Returns true for a bare <c>{ }</c> property pattern: no type, designation, positional clause or subpatterns.
    /// </summary>
    private static bool IsEmptyRecursivePattern(PatternSyntax pattern)
    {
        return pattern is RecursivePatternSyntax recursive
            && recursive.Type is null
            && recursive.PositionalPatternClause is null
            && recursive.Designation is null
            && recursive.PropertyPatternClause is not null
            && recursive.PropertyPatternClause.Subpatterns.Count == 0;
    }

    /// <summary>
    /// Returns true for <c>not { }</c>, the negation of a bare <c>{ }</c> property pattern.
    /// </summary>
    private static bool IsNotEmptyRecursivePattern(PatternSyntax pattern)
    {
        return pattern is UnaryPatternSyntax notPattern
            && notPattern.IsKind(SyntaxKind.NotPattern)
            && IsEmptyRecursivePattern(notPattern.Pattern);
    }

    /// <summary>
    /// Returns true if one operand of <paramref name="binary"/> is the <c>null</c> literal and the other is <paramref name="target"/>.
    /// </summary>
    private static bool IsNullComparison(BinaryExpressionSyntax binary, ExpressionSyntax target, SemanticModel model, CancellationToken ct)
    {
        if (IsNullLiteral(binary.Right))
        {
            return IsSameReference(binary.Left, target, model, ct);
        }

        return IsNullLiteral(binary.Left)
            && IsSameReference(binary.Right, target, model, ct);
    }

    private static bool IsNullLiteral(ExpressionSyntax expression)
    {
        return expression is LiteralExpressionSyntax literal
            && literal.IsKind(SyntaxKind.NullLiteralExpression);
    }

    /// <summary>
    /// Returns true when both expressions resolve to the same local, parameter, field or property
    /// and, for member accesses, the receivers refer to the same instance (or both have no instance receiver).
    /// </summary>
    private static bool IsSameReference(ExpressionSyntax left, ExpressionSyntax right, SemanticModel model, CancellationToken ct)
    {
        var leftSymbol = GetLocalOrParameterSymbol(left, model, ct);
        var rightSymbol = GetLocalOrParameterSymbol(right, model, ct);
        if (leftSymbol == null
            || rightSymbol == null
            || !SymbolEqualityComparer.Default.Equals(leftSymbol, rightSymbol))
        {
            return false;
        }

        var leftReceiver = GetReceiver(left);
        var rightReceiver = GetReceiver(right);
        if (IsInstanceless(leftReceiver, model, ct) || IsInstanceless(rightReceiver, model, ct))
        {
            return IsInstanceless(leftReceiver, model, ct) && IsInstanceless(rightReceiver, model, ct);
        }

        return leftReceiver != null
            && rightReceiver != null
            && IsSameReference(leftReceiver, rightReceiver, model, ct);
    }

    /// <summary>
    /// Returns the receiver of a member access, or <see langword="null"/> for a bare identifier.
    /// </summary>
    private static ExpressionSyntax? GetReceiver(ExpressionSyntax expression)
    {
        return expression is MemberAccessExpressionSyntax memberAccess ? memberAccess.Expression : null;
    }

    /// <summary>
    /// Returns true when a receiver does not name an instance: none (implicit <c>this</c>), <c>this</c>, <c>base</c>, or a type.
    /// </summary>
    private static bool IsInstanceless(ExpressionSyntax? receiver, SemanticModel model, CancellationToken ct)
    {
        return receiver is null
            || receiver is ThisExpressionSyntax or BaseExpressionSyntax
            || model.GetSymbolInfo(receiver, ct).Symbol is ITypeSymbol;
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }
}
