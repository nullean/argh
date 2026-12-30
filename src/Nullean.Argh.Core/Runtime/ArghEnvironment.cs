using System.ComponentModel;

namespace Nullean.Argh.Runtime;

/// <summary>Reads environment variables for generated code; not intended for app code.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArghEnvironment
{
	/// <summary>The variable's value, or <see langword="null"/> when it's unset, or empty and <paramref name="treatEmptyAsUnset"/>.</summary>
	public static string? Read(string variable, bool treatEmptyAsUnset)
	{
		var value = Environment.GetEnvironmentVariable(variable);
		return value is { Length: 0 } && treatEmptyAsUnset ? null : value;
	}
}
