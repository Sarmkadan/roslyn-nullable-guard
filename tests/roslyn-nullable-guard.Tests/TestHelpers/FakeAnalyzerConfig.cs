using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RoslynNullableGuard.Tests.TestHelpers;

/// <summary>
/// In-memory <see cref="AnalyzerConfigOptions"/> backed by a dictionary of <c>.editorconfig</c> keys.
/// </summary>
internal sealed class FakeAnalyzerConfigOptions : AnalyzerConfigOptions
{
    private readonly Dictionary<string, string> _values;

    /// <summary>Creates options that expose <paramref name="values"/> as analyzer config entries.</summary>
    /// <param name="values">Analyzer config key/value pairs.</param>
    public FakeAnalyzerConfigOptions(Dictionary<string, string> values)
    {
        _values = values;
    }

    /// <inheritdoc />
    public override bool TryGetValue(string key, out string value)
    {
        if (_values.TryGetValue(key, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }
}

/// <summary>
/// <see cref="AnalyzerConfigOptionsProvider"/> that returns the same <see cref="FakeAnalyzerConfigOptions"/>
/// for every syntax tree and additional file.
/// </summary>
internal sealed class FakeAnalyzerConfigOptionsProvider : AnalyzerConfigOptionsProvider
{
    private readonly FakeAnalyzerConfigOptions _options;

    /// <summary>Creates a provider whose options are backed by <paramref name="values"/>.</summary>
    /// <param name="values">Analyzer config key/value pairs.</param>
    public FakeAnalyzerConfigOptionsProvider(Dictionary<string, string> values)
    {
        _options = new FakeAnalyzerConfigOptions(values);
    }

    /// <inheritdoc />
    public override AnalyzerConfigOptions GlobalOptions => _options;

    /// <inheritdoc />
    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

    /// <inheritdoc />
    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
}
