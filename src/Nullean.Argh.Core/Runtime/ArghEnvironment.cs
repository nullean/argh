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

	/// <summary>
	/// The values of a collection's variable: split at <paramref name="separator"/> with empty parts left out, or the one
	/// value it holds without a separator. Empty when it's unset.
	/// </summary>
	public static List<string> ReadValues(string variable, bool treatEmptyAsUnset, string? separator)
	{
		if (Read(variable, treatEmptyAsUnset) is not { } value)
			return [];
		return separator is null ? [value] : [.. value.Split([separator], StringSplitOptions.RemoveEmptyEntries)];
	}
}
