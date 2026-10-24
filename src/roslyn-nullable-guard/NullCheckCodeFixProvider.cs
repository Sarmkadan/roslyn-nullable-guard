using System;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace RoslynNullableGuard;

/// <summary>
/// Code fix for <see cref="NullableGuardAnalyzer.MissingNullCheckId"/>. Inserts a null
/// check shaped by <see cref="NullableGuardOptions.FixStyle"/> in front of the flagged use.
/// The requested style is offered first; the throw fix is always offered as well when applicable.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(NullCheckCodeFixProvider))]
[Shared]
public sealed class NullCheckCodeFixProvider : CodeFixProvider
{
    private const string ThrowTitle = "Add null check (throw)";
    private const string ThrowEquivalenceKey = "NG0002_Throw";
    private const string GuardClauseTitle = "Add null check (guard clause)";
    private const string GuardClauseEquivalenceKey = "NG0002_GuardClause";
    private const string NullConditionalTitle = "Use null-conditional access";
    private const string NullConditionalEquivalenceKey = "NG0002_NullConditional";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(NullableGuardAnalyzer.MissingNullCheckId);

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root == null || semanticModel == null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            // A missing style falls back to throw; so does an unrecognised one, matching the analyzer default.
            diagnostic.Properties.TryGetValue(NullableGuardAnalyzer.FixStyleProperty, out var rawStyle);
            NullableGuardOptions.TryParseFixStyle(rawStyle, out var style);

            var span = diagnostic.Location.SourceSpan;
            var (expression, statement) = Locate(root, span);
            var insertable = expression != null && statement != null;

            // The requested style is registered first. Throw is the secondary choice, so the user can pick it instead.
            if (style == NullCheckFixStyle.GuardClause
                && expression != null
                && statement != null
                && CreateGuardClause(semanticModel, expression, statement) != null)
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        GuardClauseTitle,
                        ct => AddGuardClauseAsync(context.Document, span, ct),
                        equivalenceKey: GuardClauseEquivalenceKey),
                    diagnostic);
            }

            if (style == NullCheckFixStyle.NullConditional && PlanNullConditional(semanticModel, root, span) != null)
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        NullConditionalTitle,
                        ct => AddNullConditionalAsync(context.Document, span, ct),
                        equivalenceKey: NullConditionalEquivalenceKey),
                    diagnostic);
            }

            // Expression-bodied members have no enclosing statement; only null-conditional can fix them.
            if (insertable)
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        ThrowTitle,
                        ct => AddThrowGuardAsync(context.Document, span, ct),
                        equivalenceKey: ThrowEquivalenceKey),
                    diagnostic);
            }
        }
    }

    /// <summary>
    /// Finds the expression under <paramref name="span"/> and the statement that should receive a guard
    /// in front of it. Returns <c>(null, null)</c> when there is no such statement, or when the statement
    /// is not directly inside a block or switch section (for example an embedded <c>if</c> body).
    /// </summary>
    private static (ExpressionSyntax? Expression, StatementSyntax? Statement) Locate(SyntaxNode root, TextSpan span)
    {
        var expression = FindExpression(root, span);
        if (expression == null)
        {
            return (null, null);
        }

        for (SyntaxNode? node = expression; node != null; node = node.Parent)
        {
            // Expression-bodied member, accessor, local function or lambda: no statement owns the use.
            if (node is ArrowExpressionClauseSyntax
                || (node is AnonymousFunctionExpressionSyntax lambda && lambda.Block == null))
            {
                return (null, null);
            }

            if (node is StatementSyntax statement)
            {
                var insertable = statement.Parent is BlockSyntax or SwitchSectionSyntax;
                return insertable ? (expression, statement) : (null, null);
            }
        }

        return (null, null);
    }

    /// <summary>
    /// Returns the innermost expression that covers <paramref name="span"/>, or <see langword="null"/> when there is none.
    /// </summary>
    private static ExpressionSyntax? FindExpression(SyntaxNode root, TextSpan span)
    {
        return root.FindNode(span, getInnermostNodeForTie: true).FirstAncestorOrSelf<ExpressionSyntax>();
    }

    /// <summary>
    /// Inserts a throw-style guard for the expression at <paramref name="span"/> before its statement
    /// and adds <c>using System;</c> when the document does not already have it.
    /// </summary>
    private static Task<Document> AddThrowGuardAsync(Document document, TextSpan span, CancellationToken cancellationToken)
    {
        return InsertGuardAsync(
            document,
            span,
            (semanticModel, expression, _) => CreateThrowGuard(expression, SupportsThrowIfNull(semanticModel)),
            addSystemUsing: true,
            cancellationToken);
    }

    /// <summary>
    /// Inserts <c>if (x is null) { return; }</c>, <c>return default;</c> or <c>continue;</c> before the statement
    /// at <paramref name="span"/>, depending on the enclosing loop and member.
    /// </summary>
    private static Task<Document> AddGuardClauseAsync(Document document, TextSpan span, CancellationToken cancellationToken)
    {
        return InsertGuardAsync(
            document,
            span,
            CreateGuardClause,
            addSystemUsing: false,
            cancellationToken);
    }

    /// <summary>
    /// Shared insertion path for statement-shaped fixes: locates the use at <paramref name="span"/>, builds
    /// the guard with <paramref name="createGuard"/> and places it before the containing statement.
    /// Returns the document unchanged when the guard cannot be built. <paramref name="addSystemUsing"/> adds
    /// <c>using System;</c> when the guard refers to types in that namespace.
    /// </summary>
    private static async Task<Document> InsertGuardAsync(
        Document document,
        TextSpan span,
        Func<SemanticModel, ExpressionSyntax, StatementSyntax, StatementSyntax?> createGuard,
        bool addSystemUsing,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root == null || semanticModel == null)
        {
            return document;
        }

        var (expression, statement) = Locate(root, span);
        if (expression == null || statement == null)
        {
            return document;
        }

        var built = createGuard(semanticModel, expression, statement);
        if (built == null)
        {
            return document;
        }

        var guard = built
            .WithLeadingTrivia(statement.GetLeadingTrivia())
            .WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)
            .WithAdditionalAnnotations(Formatter.Annotation);

        // The original statement keeps only its indentation; the guard takes over leading comments and trivia.
        var indentation = GetIndentation(statement.GetLeadingTrivia());
        var adjusted = statement.WithLeadingTrivia(indentation);

        var parent = statement.Parent!;
        SyntaxNode newParent = parent switch
        {
            BlockSyntax block => block.WithStatements(InsertBefore(block.Statements, statement, adjusted, guard)),
            SwitchSectionSyntax section => section.WithStatements(InsertBefore(section.Statements, statement, adjusted, guard)),
            _ => parent,
        };

        var newRoot = root.ReplaceNode(parent, newParent);
        if (addSystemUsing && newRoot is CompilationUnitSyntax unit)
        {
            newRoot = AddSystemUsingIfMissing(unit);
        }

        return document.WithSyntaxRoot(newRoot);
    }

    /// <summary>
    /// Replaces <paramref name="statement"/> with <paramref name="adjusted"/> and places <paramref name="guard"/> just before it.
    /// </summary>
    private static SyntaxList<StatementSyntax> InsertBefore(
        SyntaxList<StatementSyntax> statements,
        StatementSyntax statement,
        StatementSyntax adjusted,
        StatementSyntax guard)
    {
        var index = statements.IndexOf(statement);
        return statements.Replace(statement, adjusted).Insert(index, guard);
    }

    /// <summary>
    /// Returns true when <c>System.ArgumentNullException</c> exposes <c>ThrowIfNull</c> (.NET 6+).
    /// </summary>
    private static bool SupportsThrowIfNull(SemanticModel semanticModel)
    {
        var type = semanticModel.Compilation.GetTypeByMetadataName("System.ArgumentNullException");
        return type != null && !type.GetMembers("ThrowIfNull").IsEmpty;
    }

    /// <summary>
    /// Builds <c>ArgumentNullException.ThrowIfNull(x);</c> or <c>if (x is null) { throw new ArgumentNullException(...); }</c>.
    /// </summary>
    private static StatementSyntax CreateThrowGuard(ExpressionSyntax expression, bool useThrowIfNull)
    {
        var value = expression.WithoutTrivia();

        if (useThrowIfNull)
        {
            return SyntaxFactory.ExpressionStatement(
                SyntaxFactory.InvocationExpression(
                    SyntaxFactory.MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        SyntaxFactory.IdentifierName("ArgumentNullException"),
                        SyntaxFactory.IdentifierName("ThrowIfNull")),
                    SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(value)))));
        }

        var exception = SyntaxFactory.ObjectCreationExpression(SyntaxFactory.IdentifierName("ArgumentNullException"))
            .WithArgumentList(SyntaxFactory.ArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(CreateArgumentNameExpression(value)))));

        return SyntaxFactory.IfStatement(
            CreateNullTest(value),
            SyntaxFactory.Block(SyntaxFactory.ThrowStatement(exception)));
    }

    /// <summary>
    /// Builds <c>if (x is null) { return; }</c> (or <c>return default;</c>, or <c>continue;</c> inside a loop).
    /// Returns <see langword="null"/> when no early exit is valid for the enclosing member.
    /// </summary>
    private static StatementSyntax? CreateGuardClause(SemanticModel semanticModel, ExpressionSyntax expression, StatementSyntax statement)
    {
        StatementSyntax? exit = IsInsideLoop(statement)
            ? SyntaxFactory.ContinueStatement()
            : CreateReturnForEnclosingMember(semanticModel, statement);
        if (exit == null)
        {
            return null;
        }

        return SyntaxFactory.IfStatement(
            CreateNullTest(expression.WithoutTrivia()),
            SyntaxFactory.Block(exit));
    }

    /// <summary>
    /// Returns <c>return;</c> for void members and async non-generic <c>Task</c> members, and <c>return default;</c>
    /// otherwise. Returns <see langword="null"/> for a non-async <c>Task</c>/<c>Task&lt;T&gt;</c> member, where
    /// <c>return default;</c> would hand the caller a null task, and for iterators, which would need <c>yield break;</c>.
    /// </summary>
    private static ReturnStatementSyntax? CreateReturnForEnclosingMember(SemanticModel semanticModel, StatementSyntax statement)
    {
        var member = statement.Ancestors().FirstOrDefault(IsFunction);
        if (member == null)
        {
            return null;
        }

        var symbol = member is AnonymousFunctionExpressionSyntax
            ? semanticModel.GetSymbolInfo(member).Symbol
            : semanticModel.GetDeclaredSymbol(member);
        if (symbol is not IMethodSymbol method)
        {
            return null;
        }

        var returnType = method.ReturnType;
        if (method.ReturnsVoid || (method.IsAsync && IsNonGenericTask(returnType)))
        {
            return SyntaxFactory.ReturnStatement();
        }

        if (!method.IsAsync && IsTaskType(returnType))
        {
            return null;
        }

        if (member.DescendantNodes().OfType<YieldStatementSyntax>().Any())
        {
            return null;
        }

        return SyntaxFactory.ReturnStatement(SyntaxFactory.LiteralExpression(SyntaxKind.DefaultLiteralExpression));
    }

    /// <summary>
    /// Returns true when <paramref name="statement"/> sits in a loop body within the same member, so that
    /// a guard can <c>continue</c> instead of returning. A lambda or local function is a boundary.
    /// </summary>
    private static bool IsInsideLoop(StatementSyntax statement)
    {
        foreach (var ancestor in statement.Ancestors())
        {
            if (ancestor is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax)
            {
                return true;
            }

            if (IsFunction(ancestor))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true for the nodes that introduce a return target: methods, constructors, operators, accessors,
    /// local functions, lambdas and anonymous methods.
    /// </summary>
    private static bool IsFunction(SyntaxNode node)
    {
        return node is BaseMethodDeclarationSyntax
            or AccessorDeclarationSyntax
            or LocalFunctionStatementSyntax
            or AnonymousFunctionExpressionSyntax;
    }

    /// <summary>
    /// Returns true for <c>System.Threading.Tasks.Task</c> or <c>Task&lt;T&gt;</c>.
    /// </summary>
    private static bool IsTaskType(ITypeSymbol type)
    {
        return type is INamedTypeSymbol { Name: "Task" } named
            && named.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";
    }

    /// <summary>
    /// Returns true for the non-generic <c>System.Threading.Tasks.Task</c>.
    /// </summary>
    private static bool IsNonGenericTask(ITypeSymbol type)
    {
        return type is INamedTypeSymbol { Arity: 0 } && IsTaskType(type);
    }

    /// <summary>
    /// Builds the condition <c>value is null</c>, parenthesizing operands that need it to bind as a whole.
    /// </summary>
    private static ExpressionSyntax CreateNullTest(ExpressionSyntax value)
    {
        // Parenthesize so that "is null" binds to the whole expression for non-trivial operands.
        var tested = value is IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax
            ? value
            : SyntaxFactory.ParenthesizedExpression(value);

        return SyntaxFactory.IsPatternExpression(
            tested,
            SyntaxFactory.ConstantPattern(SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression)));
    }

    /// <summary>
    /// Plans the null-conditional rewrite for the use at <paramref name="span"/>: <c>x.Foo</c> becomes <c>x?.Foo</c>,
    /// <c>x[i]</c> becomes <c>x?[i]</c>, and a bare call <c>x()</c> becomes <c>x?.Invoke()</c>. The whole access chain
    /// after the receiver is moved under the conditional, so <c>x.Foo.Bar()</c> becomes <c>x?.Foo.Bar()</c>.
    /// Returns the outermost node of that chain (to replace) and its replacement, or <see langword="null"/> when the
    /// receiver is not the target of a member access, element access or invocation, or when the chain is written to
    /// (<c>x?.Foo = 1</c>, <c>x?.Count++</c> and <c>ref</c>/<c>out</c> arguments are not valid C#), or when the chain
    /// yields a non-nullable value type (<c>int n = x.Length;</c> would become <c>int?</c> and no longer compile).
    /// </summary>
    private static (SyntaxNode Top, ExpressionSyntax Replacement)? PlanNullConditional(
        SemanticModel semanticModel,
        SyntaxNode root,
        TextSpan span)
    {
        if (FindExpression(root, span) is not { } receiver
            || receiver.Parent is not ExpressionSyntax first
            || !IsAccessOf(first, receiver))
        {
            return null;
        }

        var top = first;
        while (top.Parent is ExpressionSyntax parent && IsAccessOf(parent, top))
        {
            top = parent;
        }

        if (IsWriteTarget(top) || YieldsNonNullableValue(semanticModel, top))
        {
            return null;
        }

        // Rebuild the chain upward from the binding that replaces the first access, e.g. .Foo.Bar() under x?.
        var chain = CreateBinding(first);
        for (SyntaxNode current = first; current != top; current = current.Parent!)
        {
            chain = WithExpression((ExpressionSyntax)current.Parent!, chain);
        }

        var replacement = SyntaxFactory.ConditionalAccessExpression(receiver.WithoutTrivia(), chain)
            .WithTriviaFrom(top)
            .WithAdditionalAnnotations(Formatter.Annotation);

        return (top, replacement);
    }

    /// <summary>
    /// Returns true when <paramref name="parent"/> is a member access, element access or invocation whose
    /// expression is <paramref name="child"/>.
    /// </summary>
    private static bool IsAccessOf(ExpressionSyntax parent, SyntaxNode child)
    {
        return parent switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Expression == child,
            ElementAccessExpressionSyntax elementAccess => elementAccess.Expression == child,
            InvocationExpressionSyntax invocation => invocation.Expression == child,
            _ => false,
        };
    }

    /// <summary>
    /// Returns the conditional binding that replaces <paramref name="access"/> inside a null-conditional chain:
    /// <c>.Foo</c>, <c>[i]</c>, or <c>.Invoke(args)</c> for a bare delegate call.
    /// </summary>
    private static ExpressionSyntax CreateBinding(ExpressionSyntax access)
    {
        return access switch
        {
            MemberAccessExpressionSyntax memberAccess => SyntaxFactory.MemberBindingExpression(memberAccess.Name),
            ElementAccessExpressionSyntax elementAccess => SyntaxFactory.ElementBindingExpression(elementAccess.ArgumentList),
            InvocationExpressionSyntax invocation => SyntaxFactory.InvocationExpression(
                SyntaxFactory.MemberBindingExpression(SyntaxFactory.IdentifierName("Invoke")),
                invocation.ArgumentList),
            _ => throw new ArgumentOutOfRangeException(nameof(access)),
        };
    }

    /// <summary>
    /// Returns <paramref name="access"/> with its expression replaced by <paramref name="expression"/>.
    /// </summary>
    private static ExpressionSyntax WithExpression(ExpressionSyntax access, ExpressionSyntax expression)
    {
        return access switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.WithExpression(expression),
            ElementAccessExpressionSyntax elementAccess => elementAccess.WithExpression(expression),
            InvocationExpressionSyntax invocation => invocation.WithExpression(expression),
            _ => throw new ArgumentOutOfRangeException(nameof(access)),
        };
    }

    /// <summary>
    /// Returns true when <paramref name="top"/> is assigned to, incremented, decremented, or passed by <c>ref</c>/<c>out</c>.
    /// </summary>
    private static bool IsWriteTarget(ExpressionSyntax top)
    {
        return top.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left == top,
            PrefixUnaryExpressionSyntax prefix => prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression),
            PostfixUnaryExpressionSyntax postfix => postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression),
            ArgumentSyntax argument => argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword),
            _ => false,
        };
    }

    /// <summary>
    /// Returns true when <paramref name="expression"/> has a non-nullable value type (not <c>void</c>), which a
    /// conditional access would widen to <c>Nullable&lt;T&gt;</c>.
    /// </summary>
    private static bool YieldsNonNullableValue(SemanticModel semanticModel, ExpressionSyntax expression)
    {
        var type = semanticModel.GetTypeInfo(expression).Type;
        if (type == null || type.SpecialType == SpecialType.System_Void)
        {
            return false;
        }

        return type.IsValueType && type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;
    }

    /// <summary>
    /// Applies the null-conditional rewrite for the use at <paramref name="span"/>.
    /// </summary>
    private static async Task<Document> AddNullConditionalAsync(Document document, TextSpan span, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root == null || semanticModel == null)
        {
            return document;
        }

        var plan = PlanNullConditional(semanticModel, root, span);
        if (plan == null)
        {
            return document;
        }

        var (top, replacement) = plan.Value;
        return document.WithSyntaxRoot(root.ReplaceNode(top, replacement));
    }

    /// <summary>
    /// Returns <c>nameof(x)</c> for a plain identifier, otherwise the expression text as a string literal.
    /// </summary>
    private static ExpressionSyntax CreateArgumentNameExpression(ExpressionSyntax value)
    {
        if (value is IdentifierNameSyntax)
        {
            return SyntaxFactory.InvocationExpression(
                SyntaxFactory.IdentifierName("nameof"),
                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(value))));
        }

        return SyntaxFactory.LiteralExpression(
            SyntaxKind.StringLiteralExpression,
            SyntaxFactory.Literal(value.ToString()));
    }

    /// <summary>
    /// Returns the trailing whitespace of <paramref name="leading"/> (the statement's indentation), or an empty list.
    /// </summary>
    private static SyntaxTriviaList GetIndentation(SyntaxTriviaList leading)
    {
        if (leading.Count > 0 && leading[leading.Count - 1].IsKind(SyntaxKind.WhitespaceTrivia))
        {
            return SyntaxFactory.TriviaList(leading[leading.Count - 1]);
        }

        return default;
    }

    /// <summary>
    /// Adds <c>using System;</c> to <paramref name="root"/> unless it already appears at compilation-unit
    /// or namespace level.
    /// </summary>
    private static CompilationUnitSyntax AddSystemUsingIfMissing(CompilationUnitSyntax root)
    {
        var hasSystem = root.DescendantNodes()
            .OfType<UsingDirectiveSyntax>()
            .Any(u => u.Alias == null
                && !u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                && string.Equals(u.Name?.ToString(), "System", StringComparison.Ordinal));

        if (hasSystem)
        {
            return root;
        }

        return root.AddUsings(
            SyntaxFactory.UsingDirective(SyntaxFactory.IdentifierName("System"))
                .WithAdditionalAnnotations(Formatter.Annotation));
    }
}
