using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace RoslynNullableGuard;

/// <summary>
/// Finds places in a syntax tree where a nullable value is dereferenced or
/// passed to a non-nullable parameter without a preceding null check.
/// </summary>
public interface INullCheckLocator
{
    /// <summary>
    /// Enumerates every dereference or argument site inside <paramref name="root"/>
    /// that lacks a guarding null check.
    /// </summary>
    /// <param name="root">Root node of the syntax tree to inspect.</param>
    /// <param name="semanticModel">Semantic model for <paramref name="root"/>'s tree.</param>
    /// <param name="cancellationToken">Token used to abort the scan.</param>
    IEnumerable<MissingNullCheck> Locate(
        SyntaxNode root,
        SemanticModel semanticModel,
        CancellationToken cancellationToken);
}
