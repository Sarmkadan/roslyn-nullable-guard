# roslyn-nullable-guard

Roslyn analyzer + code fix: upgrades CS86xx nullable warnings to errors, flags unguarded
dereferences (NG0002), inserts null checks.

## Commands

```bash
dotnet build                                   # whole solution, warnings are errors
dotnet test                                    # xunit, tests/roslyn-nullable-guard.Tests
dotnet pack src/roslyn-nullable-guard -c Release   # produces analyzer nupkg
```

## Architecture

- `src/roslyn-nullable-guard/` (assembly `RoslynNullableGuard`, netstandard2.0 - Roslyn requirement)
  - `NullableGuardAnalyzer` - `DiagnosticAnalyzer`; owns descriptors NG0001/NG0002; also implements
    `INullableDiagnosticUpgrader` and `INullCheckLocator`.
  - `NullCheckCodeFixProvider` - `CodeFixProvider` for NG0002, batch fix-all.
  - `NullableGuardOptions` - config read from `.editorconfig` (`nullable_guard.*` keys).
  - `MissingNullCheck` / `NullCheckKind` - result model from the locator.
  - `IsExternalInit.cs` - polyfill for `init` on netstandard2.0.
- `tests/roslyn-nullable-guard.Tests/` - net8.0 xunit; use `Microsoft.CodeAnalysis.CSharp.Analyzer.Testing`
  verifiers when adding real tests.
- `Directory.Build.props` - Nullable enable, LangVersion latest, TreatWarningsAsErrors, XML docs on.

## Conventions

- File-scoped namespaces, 4 spaces, braces always (see `.editorconfig`).
- Every public member has XML docs (build fails otherwise - CS1591 is an error).
- The analyzer project has `ImplicitUsings` disabled: netstandard2.0 lacks several implicit namespaces.
  Write explicit `using` lines there.
- Analyzer must stay dependency-free beyond `Microsoft.CodeAnalysis.*`; packages are `PrivateAssets="all"`.
- Diagnostic ids: `NG` prefix, four digits, never reuse a retired id.
- Do not push to remote unless explicitly asked.
