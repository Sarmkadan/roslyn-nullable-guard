using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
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
        throw new NotImplementedException();
    }

    /// <inheritdoc />
    public Diagnostic Upgrade(Diagnostic source, NullableGuardOptions options)
    {
        throw new NotImplementedException();
    }

    /// <inheritdoc />
    public System.Collections.Generic.IEnumerable<MissingNullCheck> Locate(
        SyntaxNode root,
        SemanticModel semanticModel,
        System.Threading.CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    private void AnalyzeSemanticModel(SemanticModelAnalysisContext context)
    {
        throw new NotImplementedException();
    }
}
