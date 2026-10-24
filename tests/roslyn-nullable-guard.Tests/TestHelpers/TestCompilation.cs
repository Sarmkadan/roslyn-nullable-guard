using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace RoslynNullableGuard.Tests.TestHelpers;

/// <summary>
/// Builds in-memory C# compilations with nullable analysis enabled for tests that need a real semantic model.
/// </summary>
internal static class TestCompilation
{
    private static readonly string[] FrameworkAssemblyNames =
    {
        "System.Runtime.dll",
        "netstandard.dll",
        "System.Private.CoreLib.dll",
    };

    /// <summary>
    /// Compiles <paramref name="source"/> as a single file with <c>#nullable enable</c> across the whole compilation
    /// and returns its syntax tree and semantic model.
    /// </summary>
    /// <param name="source">C# source to compile.</param>
    /// <returns>The syntax tree of <paramref name="source"/> and the semantic model for that tree.</returns>
    public static (SyntaxTree tree, SemanticModel model) Create(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            assemblyName: "NullableGuardTests",
            syntaxTrees: new[] { tree },
            references: FrameworkReferences(),
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        return (tree, compilation.GetSemanticModel(tree));
    }

    private static MetadataReference[] FrameworkReferences()
    {
        var trusted = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
            ?? throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is not available in this runtime.");

        return trusted
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => FrameworkAssemblyNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
    }
}
