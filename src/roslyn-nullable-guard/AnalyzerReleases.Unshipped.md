; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
NG0001 | Nullability | Error | NullableGuardAnalyzer.UpgradedWarningRule: compiler CS86xx nullable warning upgraded to the severity configured by nullable_guard.severity
NG0002 | Nullability | Error | NullableGuardAnalyzer.MissingNullCheckRule: possibly-null value used without a null check; fixed by NullCheckCodeFixProvider
NG0003 | Configuration | Warning | NullableGuardAnalyzer.InvalidConfigurationRule: nullable_guard.* value is present but unparseable and the default is used
