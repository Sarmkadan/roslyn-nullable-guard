using System;
using System.Collections.Immutable;
using System.Composition;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;

namespace RoslynNullableGuard;

/// <summary>
/// Code fix for <see cref="NullableGuardAnalyzer.MissingNullCheckId"/>. Inserts a null
/// check shaped by <see cref="NullableGuardOptions.FixStyle"/> in front of the flagged use.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(NullCheckCodeFixProvider))]
[Shared]
public sealed class NullCheckCodeFixProvider : CodeFixProvider
{
    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(NullableGuardAnalyzer.MissingNullCheckId);

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        throw new NotImplementedException();
    }
}
