using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynNullableGuard;

/// <summary>
/// Main analyzer. Re-reports compiler nullable warnings (CS86xx) at the configured
/// severity and flags dereferences of possibly-null values that lack a guard.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NullableGuardAnalyzer : DiagnosticAnalyzer, INullableDiagnosticUpgrader, INullCheckLocator
{
    /// <summary>Diagnostic id for an upgraded compiler nullable warning.</summary>
    public const string UpgradedWarningId = "NG0001";

    /// <summary>Property key on an upgraded diagnostic holding the original compiler warning id.</summary>
    public const string OriginalIdProperty = "OriginalId";

    /// <summary>Diagnostic id for a missing null check the fixer can insert.</summary>
    public const string MissingNullCheckId = "NG0002";

    private const string Category = "Nullability";

    /// <summary>Descriptor for <see cref="UpgradedWarningId"/>.</summary>
    public static readonly DiagnosticDescriptor UpgradedWarningRule = new DiagnosticDescriptor(
        UpgradedWarningId,
        title: "Nullable warning upgraded",
        messageFormat: "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A compiler nullable warning was upgraded to the severity configured by nullable_guard.severity.");

    /// <summary>Descriptor for <see cref="MissingNullCheckId"/>.</summary>
    public static readonly DiagnosticDescriptor MissingNullCheckRule = new DiagnosticDescriptor(
        MissingNullCheckId,
        title: "Missing null check",
        messageFormat: "'{0}' may be null here and is used without a null check",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A possibly-null value is dereferenced or passed to a non-nullable target without a guard.");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UpgradedWarningRule, MissingNullCheckRule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSemanticModelAction(AnalyzeSemanticModel);
    }

    /// <inheritdoc />
    public bool ShouldUpgrade(Diagnostic diagnostic, NullableGuardOptions options)
    {
        var id = diagnostic.Id;
        if (!IsNullableWarningId(id))
        {
            return false;
        }

        if (diagnostic.IsSuppressed)
        {
            return false;
        }

        // Already at or above the configured severity; re-reporting adds nothing.
        if (diagnostic.Severity >= options.Severity)
        {
            return false;
        }

        // No source location means there is nowhere to report the upgraded diagnostic.
        if (diagnostic.Location.SourceTree == null)
        {
            return false;
        }

        if (options.UpgradeIds.IsEmpty)
        {
            return true;
        }

        // ParseUpgradeIds builds the set with a case-insensitive comparer.
        return options.UpgradeIds.Contains(id);
    }

    /// <summary>
    /// Returns true if <paramref name="id"/> starts with <c>CS86</c> followed by two digits (CS86xx).
    /// </summary>
    private static bool IsNullableWarningId(string id)
    {
        if (id.Length < 6
            || id[0] != 'C'
            || id[1] != 'S'
            || id[2] != '8'
            || id[3] != '6')
        {
            return false;
        }

        return IsAsciiDigit(id[4]) && IsAsciiDigit(id[5]);
    }

    private static bool IsAsciiDigit(char c)
    {
        return c >= '0' && c <= '9';
    }

    /// <inheritdoc />
    public Diagnostic Upgrade(Diagnostic source, NullableGuardOptions options)
    {
        var properties = ImmutableDictionary<string, string?>.Empty
            .Add(OriginalIdProperty, source.Id);

        return Diagnostic.Create(
            UpgradedWarningRule,
            source.Location,
            options.Severity,
            source.AdditionalLocations,
            properties,
            $"{source.Id}: {source.GetMessage(CultureInfo.InvariantCulture)}");
    }

    /// <inheritdoc />
    public IEnumerable<MissingNullCheck> Locate(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        return LocateAssignments(root, semanticModel, cancellationToken);
    }

    /// <summary>
    /// Finds assignments where a maybe-null value flows into a non-nullable target
    /// (local, field, or property) without a null check.
    /// </summary>
    private static IEnumerable<MissingNullCheck> LocateAssignments(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        foreach (var node in root.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (node)
            {
                // Simple assignment: target = rhs
                case AssignmentExpressionSyntax assignment
                    when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                {
                    var rhs = assignment.Right;
                    if (IsNullLiteral(rhs))
                    {
                        break;
                    }

                    var targetSymbol = GetAssignmentTargetSymbol(semanticModel, assignment.Left);
                    if (targetSymbol == null)
                    {
                        break;
                    }

                    if (!IsNonNullableReferenceType(targetSymbol))
                    {
                        break;
                    }

                    var rhsTypeInfo = semanticModel.GetTypeInfo(rhs, cancellationToken);
                    if (rhsTypeInfo.Nullability.FlowState == NullableFlowState.MaybeNull)
                    {
                        yield return new MissingNullCheck(rhs, targetSymbol, NullCheckKind.NonNullableAssignment);
                    }

                    break;
                }

                // Variable declarator with initializer: Type x = rhs (not var)
                case VariableDeclaratorSyntax declarator
                    when declarator.Initializer is EqualsValueClauseSyntax equalsClause:
                {
                    // Skip var declarations - only explicit types
                    if (declarator.Parent is VariableDeclarationSyntax declaration
                        && declaration.Type.IsVar)
                    {
                        break;
                    }

                    var rhs = equalsClause.Value;
                    if (IsNullLiteral(rhs))
                    {
                        break;
                    }

                    var targetSymbol = semanticModel.GetDeclaredSymbol(declarator, cancellationToken);
                    if (targetSymbol == null)
                    {
                        break;
                    }

                    if (!IsNonNullableReferenceType(targetSymbol))
                    {
                        break;
                    }

                    var rhsTypeInfo = semanticModel.GetTypeInfo(rhs, cancellationToken);
                    if (rhsTypeInfo.Nullability.FlowState == NullableFlowState.MaybeNull)
                    {
                        yield return new MissingNullCheck(rhs, targetSymbol, NullCheckKind.NonNullableAssignment);
                    }

                    break;
                }

                // Property with initializer: public string Foo { get; } = rhs;
                case PropertyDeclarationSyntax property
                    when property.Initializer is EqualsValueClauseSyntax propEqualsClause:
                {
                    var rhs = propEqualsClause.Value;
                    if (IsNullLiteral(rhs))
                    {
                        break;
                    }

                    var targetSymbol = semanticModel.GetDeclaredSymbol(property, cancellationToken);
                    if (targetSymbol == null)
                    {
                        break;
                    }

                    if (!IsNonNullableReferenceType(targetSymbol))
                    {
                        break;
                    }

                    var rhsTypeInfo = semanticModel.GetTypeInfo(rhs, cancellationToken);
                    if (rhsTypeInfo.Nullability.FlowState == NullableFlowState.MaybeNull)
                    {
                        yield return new MissingNullCheck(rhs, targetSymbol, NullCheckKind.NonNullableAssignment);
                    }

                    break;
                }
            }
        }
    }

    /// <summary>
    /// Returns true if the expression is a <c>null</c> literal (compiler already reports CS8625).
    /// </summary>
    private static bool IsNullLiteral(ExpressionSyntax expression)
    {
        return expression.IsKind(SyntaxKind.NullLiteralExpression);
    }

    /// <summary>
    /// Resolves the symbol for the left-hand side of an assignment expression.
    /// </summary>
    private static ISymbol? GetAssignmentTargetSymbol(SemanticModel model, ExpressionSyntax target)
    {
        var symbolInfo = model.GetSymbolInfo(target);
        return symbolInfo.Symbol;
    }

    /// <summary>
    /// Checks whether the symbol's type is a reference type annotated as non-nullable.
    /// </summary>
    private static bool IsNonNullableReferenceType(ISymbol symbol)
    {
        ITypeSymbol? type = symbol switch
        {
            ILocalSymbol local => local.Type,
            IFieldSymbol field => field.Type,
            IPropertySymbol prop => prop.Type,
            _ => null,
        };

        if (type == null)
        {
            return false;
        }

        // Must be a reference type with NotAnnotated nullable annotation
        return type.IsReferenceType
               && type.NullableAnnotation == NullableAnnotation.NotAnnotated;
    }

    private void AnalyzeSemanticModel(SemanticModelAnalysisContext context)
    {
        throw new NotImplementedException();
    }
}
