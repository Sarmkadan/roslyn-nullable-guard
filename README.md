# roslyn-nullable-guard

Roslyn analyzer that upgrades nullable warnings to errors and auto-fixes missing null checks.

The C# compiler reports nullable-flow problems (CS8600-CS8655) as warnings, which teams silence
or ignore. This analyzer re-reports them at error severity, adds its own check for unguarded
dereferences, and ships a code fix that inserts the missing guard.

## Features

- **NG0001** - mirrors any compiler nullable warning at a configurable severity (default: error),
  independent of `WarningsAsErrors` settings in the consuming project.
- **NG0002** - flags dereferences, arguments, assignments and returns where a possibly-null value
  reaches a non-nullable target without a guard.
- **Code fix** for NG0002 with three styles: `ArgumentNullException.ThrowIfNull`, early-exit guard
  clause, or null-conditional rewrite. Fix-all supported.
- Configured entirely through `.editorconfig`; no attributes or runtime dependency.
- Targets `netstandard2.0`, works in Visual Studio, Rider, VS Code and `dotnet build`.

## Quick start

```csharp
// Before: compiler emits CS8602 as a warning, build passes.
public string Greet(User? user)
{
    return user.Name.ToUpper();
}

// After installing the package: NG0001 (error) + NG0002 (error) with a fix.
// Applying the fix with style = throw:
public string Greet(User? user)
{
    ArgumentNullException.ThrowIfNull(user);
    return user.Name.ToUpper();
}
```

`.editorconfig`:

```ini
[*.cs]
nullable_guard.severity = error
nullable_guard.upgrade_ids = CS8600,CS8602,CS8603,CS8604
nullable_guard.fix_style = throw          # throw | guard_clause | null_conditional
nullable_guard.include_generated = false
```

## Installation

```bash
dotnet add package RoslynNullableGuard
```

Or in the `.csproj`:

```xml
<PackageReference Include="RoslynNullableGuard" Version="0.1.0" PrivateAssets="all" />
```

`<Nullable>enable</Nullable>` must be set in the consuming project; the analyzer is a no-op
in a nullable-disabled context.

## Status

Scaffold. Public API shape is in place; analysis and fixer bodies are not implemented yet.

## License

MIT - see [LICENSE](LICENSE).
