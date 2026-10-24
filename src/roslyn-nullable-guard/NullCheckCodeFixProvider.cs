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
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(NullCheckCodeFixProvider))]
[Shared]
public sealed class NullCheckCodeFixProvider : CodeFixProvider
{
    private const string ThrowTitle = "Add null check (throw)";
    private const string ThrowEquivalenceKey = "NG0002_Throw";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(NullableGuardAnalyzer.MissingNullCheckId);

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root == null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            // A missing style falls back to throw; so does an unrecognised one, matching the analyzer default.
            diagnostic.Properties.TryGetValue(NullableGuardAnalyzer.FixStyleProperty, out var rawStyle);
            NullableGuardOptions.TryParseFixStyle(rawStyle, out var style);
            if (style != NullCheckFixStyle.Throw)
            {
                continue;
            }

            var span = diagnostic.Location.SourceSpan;
            var (expression, statement) = Locate(root, span);

            // Expression-bodied members have no enclosing statement; NullConditional handles them.
            if (expression == null || statement == null)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    ThrowTitle,
                    ct => AddThrowGuardAsync(context.Document, span, ct),
                    equivalenceKey: ThrowEquivalenceKey),
                diagnostic);
        }
    }

    /// <summary>
    /// Finds the expression under <paramref name="span"/> and the statement that should receive a guard
    /// in front of it. Returns <c>(null, null)</c> when there is no such statement, or when the statement
    /// is not directly inside a block or switch section (for example an embedded <c>if</c> body).
    /// </summary>
    private static (ExpressionSyntax? Expression, StatementSyntax? Statement) Locate(SyntaxNode root, TextSpan span)
    {
        var expression = root.FindNode(span, getInnermostNodeForTie: true).FirstAncestorOrSelf<ExpressionSyntax>();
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
    /// Inserts a throw-style guard for the expression at <paramref name="span"/> before its statement
    /// and adds <c>using System;</c> when the document does not already have it.
    /// </summary>
    private static async Task<Document> AddThrowGuardAsync(Document document, TextSpan span, CancellationToken cancellationToken)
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

        var guard = CreateThrowGuard(expression, SupportsThrowIfNull(semanticModel))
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
        if (newRoot is CompilationUnitSyntax unit)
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

        // Parenthesize so that "is null" binds to the whole expression for non-trivial operands.
        var tested = value is IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax
            ? value
            : SyntaxFactory.ParenthesizedExpression(value);

        var exception = SyntaxFactory.ObjectCreationExpression(SyntaxFactory.IdentifierName("ArgumentNullException"))
            .WithArgumentList(SyntaxFactory.ArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(CreateArgumentNameExpression(value)))));

        return SyntaxFactory.IfStatement(
            SyntaxFactory.IsPatternExpression(
                tested,
                SyntaxFactory.ConstantPattern(SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression))),
            SyntaxFactory.Block(SyntaxFactory.ThrowStatement(exception)));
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
