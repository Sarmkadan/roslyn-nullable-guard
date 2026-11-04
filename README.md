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

## Configuration

Keys are read from `.editorconfig` under the `nullable_guard.*` prefix. Missing keys use the default.

| key | allowed values | default | effect |
|-----|----------------|---------|--------|
| `nullable_guard.severity` | `error`, `warning`, `info` (alias `suggestion`), `hidden` (alias `silent`) | `error` | Severity of re-reported CS86xx diagnostics (NG0001). Unrecognized value falls back to `error`. `Validate()` rejects `hidden` combined with a non-empty `upgrade_ids`. |
| `nullable_guard.upgrade_ids` | Comma- or semicolon-separated `CS86NN` ids, case-insensitive. Entries outside CS86xx are dropped. | empty (all CS86xx) | Limits which compiler nullable warnings are upgraded. |
| `nullable_guard.fix_style` | `throw`, `guard_clause` (alias `guard`, `guardclause`), `null_conditional` (alias `nullconditional`, `elvis`) | `throw` | Shape of the NG0002 code fix. Unrecognized value falls back to `throw`. |
| `nullable_guard.include_generated` | `true`, `false` | `false` | Whether generated files are analyzed. Unrecognized value keeps the default. |

### Fix styles

`NullCheckCodeFixProvider` offers the configured style first. The throw fix is also offered
whenever the use sits directly in a block or switch section. Examples use the Quick start `Greet` method.

`throw` - `ArgumentNullException.ThrowIfNull` (.NET 6+), `using System;` added if missing:

```csharp
public string Greet(User? user)
{
    ArgumentNullException.ThrowIfNull(user);
    return user.Name.ToUpper();
}
```

Without .NET 6+ APIs, the fixer emits `if (user is null) { throw new ArgumentNullException(nameof(user)); }` instead.

`guard_clause` - early exit before the statement. Emits `return default;`, `return;` (void and
non-generic async `Task` members), or `continue;` inside a loop. Not offered for non-async `Task` members or iterators:

```csharp
public string Greet(User? user)
{
    if (user is null)
    {
        return default;
    }

    return user.Name.ToUpper();
}
```

`null_conditional` - rewrites the access chain after the receiver to `?.`. Not offered for writes,
`ref`/`out` arguments, or non-nullable value types:

```csharp
public string Greet(User? user)
{
    return user?.Name.ToUpper();
}
```

Note: `user?.Name.ToUpper()` has type `string?`. Returning it from a `string` method
produces CS8603; the fixer does not check this.

### .globalconfig

Options can also be set in a `.globalconfig` file (`is_global = true`), which applies across the solution:

```ini
is_global = true

nullable_guard.severity = error
nullable_guard.upgrade_ids = CS8600,CS8602,CS8603,CS8604
nullable_guard.fix_style = throw
nullable_guard.include_generated = false
```

A value in a per-directory `.editorconfig` takes precedence over the same key in `.globalconfig`.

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
