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

## Diagnostics

| id | title | default severity | what triggers it | code fix |
|----|-------|------------------|------------------|----------|
| `NG0001` | Nullable warning upgraded | `error` (follows `nullable_guard.severity`) | A compiler nullable warning `CS86xx` that is not suppressed, is below the configured severity, has a source location, and is listed in `upgrade_ids` (all `CS86xx` when the list is empty). The message is `CSxxxx: <original text>`. | No |
| `NG0002` | Missing null check | `error` (follows `nullable_guard.severity`) | A possibly-null value is dereferenced, passed to a non-nullable parameter, assigned to a non-nullable target, or returned from a non-nullable member, with no null check before it in the enclosing block. | Yes: `throw`, `guard_clause` and `null_conditional` styles, plus fix-all |

`NG0001` and `NG0002` are both reported at the severity set by `nullable_guard.severity`
(default `error`), so the defaults fail the build without any extra flag.

`NG0002` reports one of four kinds, available as the `Kind` property of the diagnostic
(`NullCheckKind`):

- `Dereference` - member access, element access or a bare call on a possibly-null receiver: `int n = name.Length;`
- `NonNullableArgument` - passed to a non-nullable reference parameter: `Print(name);`
- `NonNullableAssignment` - assigned to a non-nullable field, property or local: `_title = name;`
- `NonNullableReturn` - returned from a member with a non-nullable return type: `string Title() => name;`

In each example `name` is a `string?`. `ref` and `out` arguments are not reported as `NonNullableArgument`, and a literal `null` argument is skipped.

## Suppressing and CI

### Suppressing a single site

Use a pragma around the line or block:

```csharp
#pragma warning disable NG0002
var length = name.Length;
#pragma warning restore NG0002
```

Or put an attribute on the member that contains the site:

```csharp
using System.Diagnostics.CodeAnalysis;

[SuppressMessage("Nullability", "NG0002")]
public int Length(string? name)
{
    return name.Length;
}
```

### Downgrading per folder

Per-folder settings go in an `.editorconfig` inside the folder (or a section that matches its files):

```ini
# src/Legacy/.editorconfig
[*.cs]
dotnet_diagnostic.NG0001.severity = warning
```

`dotnet_diagnostic.NG0001.severity` changes the level of `NG0001` only. To change the level of
both `NG0001` and `NG0002` in the folder, set the analyzer's own severity instead:

```ini
# src/Legacy/.editorconfig
[*.cs]
nullable_guard.severity = warning
```

Use one of the two per folder. Use `dotnet_diagnostic.NG0002.severity = none` to turn off
only `NG0002` in a folder.

### Failing a pull request build

`dotnet build -warnaserror` turns any diagnostic left at `warning` into an error, so a folder
downgraded to `warning` still fails CI when the flag is set. Leave the flag out if downgraded
folders should pass. The GitHub Actions workflow below builds and tests every pull request:

```yaml
name: build

on:
  pull_request:
  push:
    branches: [main]

jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x
      - run: dotnet build -warnaserror
      - run: dotnet test --no-build
```

A file with an unguarded dereference fails the `dotnet build` step with a line like this:

```
Greeter.cs(12,16): error NG0002: 'user' may be null here and is used without a null check
```

## Status

Implemented, with unit tests (`dotnet test`, 86 passing):

- `NG0001`: `CS86xx` warnings are re-reported at the `nullable_guard.severity` level, filtered by `nullable_guard.upgrade_ids`.
- `NG0002`: detection for all four `NullCheckKind` values.
- Code fix for `NG0002` in three styles (`throw`, `guard_clause`, `null_conditional`), with fix-all.
- Options are read from `.editorconfig` and `.globalconfig`.

No `NotImplementedException` or `TODO` markers remain in `src/` or `tests/`.

## License

MIT - see [LICENSE](LICENSE).
