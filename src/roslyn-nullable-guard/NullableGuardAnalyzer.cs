using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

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

    /// <summary>Property key on a missing-null-check diagnostic holding the <see cref="NullCheckKind"/> name.</summary>
    public const string KindProperty = "Kind";

    /// <summary>Property key on a missing-null-check diagnostic holding the canonical fix style token.</summary>
    public const string FixStyleProperty = "FixStyle";

    /// <summary>Diagnostic id for a missing null check the fixer can insert.</summary>
    public const string MissingNullCheckId = "NG0002";

    /// <summary>Diagnostic id for a <c>nullable_guard.*</c> value that is present but unparseable.</summary>
    public const string InvalidConfigurationId = "NG0003";

    private const string Category = "Nullability";

    private const string GeneratedCodeKey = "generated_code";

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

    /// <summary>Descriptor for <see cref="InvalidConfigurationId"/>.</summary>
    public static readonly DiagnosticDescriptor InvalidConfigurationRule = new DiagnosticDescriptor(
        InvalidConfigurationId,
        title: "Invalid nullable_guard configuration",
        messageFormat: "{0}",
        "Configuration",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A nullable_guard.* value is present but unparseable, so the default is used instead.");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UpgradedWarningRule, MissingNullCheckRule, InvalidConfigurationRule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(start =>
        {
            var reportedConfigProblems = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            start.RegisterSemanticModelAction(c => AnalyzeSemanticModel(c, reportedConfigProblems));
        });
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="diagnostic"/> is a nullable
    /// warning that must be upgraded according to <paramref name="options"/>.
    /// </summary>
    /// <param name="diagnostic">A diagnostic produced by the C# compiler.</param>
    /// <param name="options">Effective analyzer options for the compilation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostic"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public bool ShouldUpgrade(Diagnostic diagnostic, NullableGuardOptions options)
    {
        if (diagnostic is null)
        {
            throw new ArgumentNullException(nameof(diagnostic));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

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

    /// <summary>
    /// Creates the upgraded diagnostic that mirrors <paramref name="source"/>
    /// at the severity configured in <paramref name="options"/>.
    /// </summary>
    /// <param name="source">The original compiler warning.</param>
    /// <param name="options">Effective analyzer options for the compilation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public Diagnostic Upgrade(Diagnostic source, NullableGuardOptions options)
    {
        if (source is null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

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

    /// <summary>
    /// Enumerates every dereference or argument site inside <paramref name="root"/>
    /// that lacks a guarding null check.
    /// </summary>
    /// <remarks>
    /// Arguments are validated eagerly, when this method is called. The scan itself is deferred
    /// until the returned sequence is enumerated.
    /// </remarks>
    /// <param name="root">Root node of the syntax tree to inspect.</param>
    /// <param name="semanticModel">Semantic model for <paramref name="root"/>'s tree.</param>
    /// <param name="cancellationToken">Token used to abort the scan.</param>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="semanticModel"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="root"/> does not belong to <paramref name="semanticModel"/>'s syntax tree.</exception>
    public IEnumerable<MissingNullCheck> Locate(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (root is null)
        {
            throw new ArgumentNullException(nameof(root));
        }

        if (semanticModel is null)
        {
            throw new ArgumentNullException(nameof(semanticModel));
        }

        if (root.SyntaxTree != semanticModel.SyntaxTree)
        {
            throw new ArgumentException("Root does not belong to the semantic model's syntax tree.", nameof(root));
        }

        return LocateCore(root, semanticModel, cancellationToken);
    }

    private static IEnumerable<MissingNullCheck> LocateCore(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        foreach (var site in LocateDereferences(root, semanticModel, cancellationToken))
        {
            yield return site;
        }

        foreach (var site in LocateArguments(root, semanticModel, cancellationToken))
        {
            yield return site;
        }

        foreach (var site in LocateAssignments(root, semanticModel, cancellationToken))
        {
            yield return site;
        }

        foreach (var site in LocateReturns(root, semanticModel, cancellationToken))
        {
            yield return site;
        }
    }

    /// <summary>
    /// Finds member accesses, element accesses and invocations whose receiver may be null
    /// and is not guarded by a preceding check.
    /// </summary>
    private static IEnumerable<MissingNullCheck> LocateDereferences(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        foreach (var node in root.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();

            ExpressionSyntax? receiver = node switch
            {
                // Only simple access: x?.Foo is null-safe by design.
                MemberAccessExpressionSyntax memberAccess
                    when memberAccess.IsKind(SyntaxKind.SimpleMemberAccessExpression) => memberAccess.Expression,
                ElementAccessExpressionSyntax elementAccess => elementAccess.Expression,

                // x.Foo() is already covered by the member access case, so only a bare call x() is new here.
                InvocationExpressionSyntax { Expression: IdentifierNameSyntax identifier } => identifier,
                _ => null,
            };

            if (receiver == null)
            {
                continue;
            }

            if (!IsPossiblyNullReferenceType(receiver, semanticModel, cancellationToken))
            {
                continue;
            }

            if (NullCheckSyntaxHelper.IsGuardedInEnclosingBlock(receiver, semanticModel, cancellationToken))
            {
                continue;
            }

            var symbol = semanticModel.GetSymbolInfo(receiver, cancellationToken).Symbol;
            yield return new MissingNullCheck(receiver, symbol, NullCheckKind.Dereference);
        }
    }

    /// <summary>
    /// Finds arguments of invocations and object creations where a maybe-null value is passed to a
    /// non-nullable reference parameter without a null check.
    /// </summary>
    private static IEnumerable<MissingNullCheck> LocateArguments(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        foreach (var node in root.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (node is not ArgumentSyntax argument
                || argument.Parent is not ArgumentListSyntax { Parent: InvocationExpressionSyntax or ObjectCreationExpressionSyntax } argumentList)
            {
                continue;
            }

            // out/ref arguments write to the variable instead of reading a value from it.
            if (argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                || argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword))
            {
                continue;
            }

            if (IsNullLiteral(argument.Expression))
            {
                continue;
            }

            var method = GetInvokedMethod(argumentList.Parent, semanticModel, cancellationToken);
            if (method == null)
            {
                continue;
            }

            // The compiler's binding is authoritative; the syntactic mapping is only a fallback.
            var binding = BindArgument(argument, semanticModel, cancellationToken);
            var parameter = binding?.Parameter ?? FindParameter(method, argumentList, argument);
            if (parameter == null || parameter.RefKind is RefKind.Ref or RefKind.Out)
            {
                continue;
            }

            var argumentType = semanticModel.GetTypeInfo(argument.Expression, cancellationToken).Type;
            var targetType = GetTargetType(parameter, binding?.Kind, argumentType);

            // Oblivious (unannotated) parameters have a None annotation and are skipped by this check.
            if (!targetType.IsReferenceType || targetType.NullableAnnotation != NullableAnnotation.NotAnnotated)
            {
                continue;
            }

            if (!IsPossiblyNullReferenceType(argument.Expression, semanticModel, cancellationToken))
            {
                continue;
            }

            if (NullCheckSyntaxHelper.IsGuardedInEnclosingBlock(argument.Expression, semanticModel, cancellationToken))
            {
                continue;
            }

            yield return new MissingNullCheck(argument.Expression, parameter, NullCheckKind.NonNullableArgument);
        }
    }

    /// <summary>
    /// Resolves the method or constructor invoked by an invocation or object creation expression.
    /// </summary>
    private static IMethodSymbol? GetInvokedMethod(SyntaxNode? invocation, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        ISymbol? symbol = invocation switch
        {
            InvocationExpressionSyntax invocationExpression => semanticModel.GetSymbolInfo(invocationExpression, cancellationToken).Symbol,
            ObjectCreationExpressionSyntax creation => semanticModel.GetSymbolInfo(creation, cancellationToken).Symbol,
            _ => null,
        };

        return symbol as IMethodSymbol;
    }

    /// <summary>
    /// Asks the compiler which parameter an argument binds to and how. Returns <see langword="null"/> when the
    /// compiler exposes no binding, in which case the caller falls back to syntactic mapping.
    /// </summary>
    /// <remarks>
    /// Expanded <c>params</c> elements have no <see cref="IArgumentOperation"/> of their own; they are found as
    /// elements of the <see cref="ArgumentKind.ParamArray"/> argument of the enclosing call.
    /// </remarks>
    private static (IParameterSymbol? Parameter, ArgumentKind Kind)? BindArgument(
        ArgumentSyntax argument,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (semanticModel.GetOperation(argument, cancellationToken) is IArgumentOperation direct)
        {
            return (direct.Parameter, direct.ArgumentKind);
        }

        var call = argument.Parent?.Parent;
        if (call is not (InvocationExpressionSyntax or ObjectCreationExpressionSyntax))
        {
            return null;
        }

        ImmutableArray<IArgumentOperation> bound = semanticModel.GetOperation(call, cancellationToken) switch
        {
            IInvocationOperation invocation => invocation.Arguments,
            IObjectCreationOperation creation => creation.Arguments,
            _ => ImmutableArray<IArgumentOperation>.Empty,
        };

        foreach (var candidate in bound)
        {
            if (candidate.ArgumentKind != ArgumentKind.ParamArray
                || candidate.Value is not IArrayCreationOperation { Initializer: { } initializer })
            {
                continue;
            }

            foreach (var element in initializer.ElementValues)
            {
                if (element.Syntax == argument.Expression)
                {
                    return (candidate.Parameter, ArgumentKind.ParamArray);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Maps an argument to the parameter it binds to: by name for named arguments, by position otherwise,
    /// and to the trailing <c>params</c> parameter for any position past the declared parameters.
    /// </summary>
    private static IParameterSymbol? FindParameter(IMethodSymbol method, ArgumentListSyntax argumentList, ArgumentSyntax argument)
    {
        var parameters = method.Parameters;
        if (parameters.IsEmpty)
        {
            return null;
        }

        if (argument.NameColon is { } nameColon)
        {
            var name = nameColon.Name.Identifier.ValueText;
            foreach (var parameter in parameters)
            {
                if (parameter.Name == name)
                {
                    return parameter;
                }
            }

            return null;
        }

        var index = argumentList.Arguments.IndexOf(argument);
        if (index < parameters.Length)
        {
            return parameters[index];
        }

        var last = parameters[parameters.Length - 1];
        return last.IsParams ? last : null;
    }

    /// <summary>
    /// Returns the type an argument is checked against: the parameter type, or the element type when the
    /// argument is one of the expanded <c>params</c> elements rather than the array itself.
    /// </summary>
    /// <param name="parameter">The parameter the argument binds to.</param>
    /// <param name="argumentKind">The bound argument kind when the compiler provided one; otherwise <see langword="null"/>.</param>
    /// <param name="argumentType">The type of the argument expression.</param>
    private static ITypeSymbol GetTargetType(IParameterSymbol parameter, ArgumentKind? argumentKind, ITypeSymbol? argumentType)
    {
        if (!parameter.IsParams || parameter.Type is not IArrayTypeSymbol arrayType)
        {
            return parameter.Type;
        }

        var expanded = argumentKind.HasValue
            ? argumentKind.Value == ArgumentKind.ParamArray
            : argumentType is not IArrayTypeSymbol;

        return expanded ? arrayType.ElementType : parameter.Type;
    }

    /// <summary>
    /// Returns true if <paramref name="receiver"/> is a reference type whose flow state is maybe-null,
    /// in a region where nullable annotations are enabled.
    /// </summary>
    private static bool IsPossiblyNullReferenceType(ExpressionSyntax receiver, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        // #nullable disable: the compiler does not track nullability here, so there is nothing to report.
        if ((semanticModel.GetNullableContext(receiver.SpanStart) & NullableContext.AnnotationsEnabled) == 0)
        {
            return false;
        }

        var typeInfo = semanticModel.GetTypeInfo(receiver, cancellationToken);

        // Value types (including Nullable<T>) are skipped: the compiler already reports those.
        if (typeInfo.Type is not { IsReferenceType: true })
        {
            return false;
        }

        return typeInfo.Nullability.FlowState == NullableFlowState.MaybeNull;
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
                    var site = TryCreateAssignmentSite(
                        assignment.Right,
                        GetAssignmentTargetSymbol(semanticModel, assignment.Left, cancellationToken),
                        semanticModel,
                        cancellationToken);
                    if (site != null)
                    {
                        yield return site;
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

                    var site = TryCreateAssignmentSite(
                        equalsClause.Value,
                        semanticModel.GetDeclaredSymbol(declarator, cancellationToken),
                        semanticModel,
                        cancellationToken);
                    if (site != null)
                    {
                        yield return site;
                    }

                    break;
                }

                // Property with initializer: public string Foo { get; } = rhs;
                case PropertyDeclarationSyntax property
                    when property.Initializer is EqualsValueClauseSyntax propEqualsClause:
                {
                    var site = TryCreateAssignmentSite(
                        propEqualsClause.Value,
                        semanticModel.GetDeclaredSymbol(property, cancellationToken),
                        semanticModel,
                        cancellationToken);
                    if (site != null)
                    {
                        yield return site;
                    }

                    break;
                }
            }
        }
    }

    /// <summary>
    /// Returns a <see cref="NullCheckKind.NonNullableAssignment"/> site when <paramref name="rhs"/> is a possibly-null
    /// reference value assigned to <paramref name="target"/>, a non-nullable reference local, field or property.
    /// Returns <see langword="null"/> for null literals, unresolved targets, and nullable or value-typed sources.
    /// </summary>
    private static MissingNullCheck? TryCreateAssignmentSite(
        ExpressionSyntax rhs,
        ISymbol? target,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (IsNullLiteral(rhs) || target == null || !IsNonNullableReferenceType(target))
        {
            return null;
        }

        if (!IsPossiblyNullReferenceType(rhs, semanticModel, cancellationToken))
        {
            return null;
        }

        return new MissingNullCheck(rhs, target, NullCheckKind.NonNullableAssignment);
    }

    /// <summary>
    /// Finds returned values (<c>return x;</c>, expression-bodied members and lambda expression bodies)
    /// where a maybe-null value flows out of a method-like member declared with a non-nullable reference
    /// return type without a null check. <c>yield return</c> is not a <see cref="ReturnStatementSyntax"/>
    /// and is therefore never matched.
    /// </summary>
    private static IEnumerable<MissingNullCheck> LocateReturns(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        foreach (var node in root.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();

            ExpressionSyntax? returned = node switch
            {
                ReturnStatementSyntax { Expression: { } expression } => expression,
                ArrowExpressionClauseSyntax arrow => arrow.Expression,
                LambdaExpressionSyntax { ExpressionBody: { } body } => body,
                _ => null,
            };

            if (returned == null)
            {
                continue;
            }

            var owner = semanticModel.GetEnclosingSymbol(returned.SpanStart, cancellationToken);
            var returnType = GetDeclaredReturnType(owner);
            if (returnType == null)
            {
                continue;
            }

            if (!IsPossiblyNullReferenceType(returned, semanticModel, cancellationToken))
            {
                continue;
            }

            if (NullCheckSyntaxHelper.IsGuardedInEnclosingBlock(returned, semanticModel, cancellationToken))
            {
                continue;
            }

            yield return new MissingNullCheck(returned, owner, NullCheckKind.NonNullableReturn);
        }
    }

    /// <summary>
    /// Returns the declared reference type a member hands back to its caller, or <see langword="null"/>
    /// when the member is not method-like, the type is not a non-nullable reference type, or the member
    /// is a <c>Task</c>/<c>ValueTask</c>-returning async method without a single type argument.
    /// For async methods the <c>Task&lt;T&gt;</c>/<c>ValueTask&lt;T&gt;</c> wrapper is unwrapped to <c>T</c>.
    /// </summary>
    private static ITypeSymbol? GetDeclaredReturnType(ISymbol? owner)
    {
        ITypeSymbol? type;
        switch (owner)
        {
            case IMethodSymbol method:
                type = method.IsAsync ? UnwrapTaskType(method.ReturnType) : method.ReturnType;
                break;

            case IPropertySymbol property:
                type = property.Type;
                break;

            default:
                return null;
        }

        if (type == null)
        {
            return null;
        }

        return type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.NotAnnotated
            ? type
            : null;
    }

    /// <summary>
    /// Returns <c>T</c> for <c>Task&lt;T&gt;</c> or <c>ValueTask&lt;T&gt;</c>; returns <see langword="null"/> for any other type.
    /// </summary>
    private static ITypeSymbol? UnwrapTaskType(ITypeSymbol? type)
    {
        if (type is INamedTypeSymbol { TypeArguments.Length: 1 } named
            && named.OriginalDefinition.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks"
            && named.Name is "Task" or "ValueTask")
        {
            return named.TypeArguments[0];
        }

        return null;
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
    private static ISymbol? GetAssignmentTargetSymbol(SemanticModel model, ExpressionSyntax target, CancellationToken cancellationToken)
    {
        var symbolInfo = model.GetSymbolInfo(target, cancellationToken);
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

    private void AnalyzeSemanticModel(
        SemanticModelAnalysisContext context,
        ConcurrentDictionary<string, byte> reportedConfigProblems)
    {
        try
        {
            var tree = context.SemanticModel.SyntaxTree;
            var options = NullableGuardOptions.FromAnalyzerConfig(
                context.Options.AnalyzerConfigOptionsProvider, tree, out var configProblems);
            var root = tree.GetRoot(context.CancellationToken);

            // The set is created per compilation (analyzer instances are reused across compilations by IDE/build-server hosts).
            foreach (var problem in configProblems)
            {
                if (reportedConfigProblems.TryAdd($"{tree.FilePath}|{problem}", 0))
                {
                    context.ReportDiagnostic(Diagnostic.Create(InvalidConfigurationRule, Location.None, problem));
                }
            }

            if (!options.IncludeGeneratedCode
                && (IsGeneratedFile(tree, root)
                    || IsMarkedGeneratedByConfig(context.Options.AnalyzerConfigOptionsProvider, tree)))
            {
                return;
            }

            // Nullable is disabled for the whole compilation and this file does not opt in, so the compiler tracks nothing here.
            if (context.SemanticModel.Compilation.Options.NullableContextOptions == NullableContextOptions.Disable
                && !HasNullableEnableDirective(root))
            {
                return;
            }

            foreach (var diagnostic in context.SemanticModel.GetDiagnostics(cancellationToken: context.CancellationToken))
            {
                if (ShouldUpgrade(diagnostic, options))
                {
                    context.ReportDiagnostic(Upgrade(diagnostic, options));
                }
            }

            foreach (var missing in Locate(root, context.SemanticModel, context.CancellationToken))
            {
                context.ReportDiagnostic(missing.ToDiagnostic(options));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // An analyzer exception makes the compiler disable this analyzer for the whole build.
            // Skip this file instead; the compiler's own nullable warnings still surface.
        }
    }

    /// <summary>
    /// Returns true when the file is generated: by file name suffix (<c>.g.cs</c>, <c>.designer.cs</c>,
    /// <c>.generated.cs</c>) or by a leading <c>// &lt;auto-generated</c>, <c>// &lt;autogenerated</c>
    /// or <c>/* &lt;auto-generated</c> comment in the compilation unit.
    /// </summary>
    private static bool IsGeneratedFile(SyntaxTree tree, SyntaxNode root)
    {
        var path = tree.FilePath;
        if (!string.IsNullOrEmpty(path)
            && (path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        foreach (var trivia in root.GetLeadingTrivia())
        {
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                var text = trivia.ToString();
                if (text.StartsWith("// <auto-generated", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("// <autogenerated", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
                && trivia.ToString().StartsWith("/* <auto-generated", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true when the <c>generated_code</c> analyzer config entry for <paramref name="tree"/> is <c>true</c>.
    /// </summary>
    private static bool IsMarkedGeneratedByConfig(AnalyzerConfigOptionsProvider provider, SyntaxTree tree)
    {
        return provider.GetOptions(tree).TryGetValue(GeneratedCodeKey, out var value)
               && string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true when the tree contains a <c>#nullable enable</c> directive anywhere.
    /// </summary>
    private static bool HasNullableEnableDirective(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes(descendIntoTrivia: true))
        {
            if (node is NullableDirectiveTriviaSyntax directive
                && directive.SettingToken.IsKind(SyntaxKind.EnableKeyword))
            {
                return true;
            }
        }

        return false;
    }
}
