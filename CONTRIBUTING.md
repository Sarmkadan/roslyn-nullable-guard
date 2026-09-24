# Contributing

## Build

```bash
dotnet build
```

`TreatWarningsAsErrors` is on for the whole solution, including missing XML docs on public
members. Fix warnings; do not suppress them without a comment explaining why.

## Test

```bash
dotnet test
```

Analyzer tests should use `Microsoft.CodeAnalysis.CSharp.Analyzer.Testing` /
`Microsoft.CodeAnalysis.CSharp.CodeFix.Testing` verifiers with `[|...|]` markup for the expected
diagnostic span. One test class per diagnostic id.

## Pull requests

1. Branch from `main`; one logical change per PR.
2. Add or update a test for every behaviour change. New diagnostic ids need a README entry.
3. Run `dotnet build` and `dotnet test` locally before opening the PR.
4. Commit messages follow Conventional Commits (`feat:`, `fix:`, `test:`, `docs:`, `chore:`).
5. Keep the analyzer assembly free of dependencies beyond `Microsoft.CodeAnalysis.*`.
