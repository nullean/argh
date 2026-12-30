using System.ComponentModel;

namespace Nullean.Argh.Runtime;

/// <summary>
/// Merges global and namespace options given at different places on the command line. Called from generated code; not
/// intended for app code.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArghOptions
{
	private const string Negation = "no-";

	/// <summary>
	/// Adds the options in <paramref name="given"/>, which came earlier, to <paramref name="flags"/>. The later one wins:
	/// an option that <paramref name="flags"/> has already is left out, also when one of the two is the bare
	/// <c>--no-name</c> of the other.
	/// </summary>
	public static void AddGiven(Dictionary<string, string?> flags, IReadOnlyDictionary<string, string?> given)
	{
		if (given.Count == 0)
			return;

		foreach (var option in given.Where(option => !IsSet(flags, option.Key, option.Value)).ToList())
			flags[option.Key] = option.Value;
	}

	private static bool IsSet(Dictionary<string, string?> flags, string name, string? value) =>
		flags.ContainsKey(name) ||
			// A negation is a bare switch: --no-proxy <hosts> is an option of its own.
			(flags.TryGetValue(Negation + name, out var negated) && negated is null) ||
			(value is null && name.StartsWith(Negation, StringComparison.OrdinalIgnoreCase) && flags.ContainsKey(name.Substring(Negation.Length)));
}
