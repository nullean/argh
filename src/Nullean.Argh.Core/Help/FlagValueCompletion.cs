using System.ComponentModel;

namespace Nullean.Argh.Help;

/// <summary>A flag with a fixed set of values, as generated code describes it to <see cref="FlagValueCompletion"/>.</summary>
/// <param name="spellings">Every spelling of the flag with its dashes: long name, aliases and short option.</param>
/// <param name="values">The values as a user types them.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class FlagChoices(string[] spellings, string[] values)
{
	/// <summary>The values as a user types them.</summary>
	public string[] Values { get; } = values;

	/// <summary>Long names match ignoring case and short options match exactly, as they do when parsing.</summary>
	internal bool Matches(string flag)
	{
		foreach (var spelling in spellings)
		{
			var comparison = spelling.StartsWith("--", StringComparison.Ordinal) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
			if (string.Equals(spelling, flag, comparison))
				return true;
		}

		return false;
	}
}

/// <summary>Completes the value of a flag that takes one of a fixed set of values.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class FlagValueCompletion
{
	/// <summary>
	/// Writes the matching values when the word being typed is the value of one of <paramref name="scopes"/>' flags: after <c>--flag </c>,
	/// inside <c>--flag=</c>, or after <c>--flag =</c>, which is how bash splits <c>--flag=</c>.
	/// </summary>
	/// <param name="committed">The words before the one being typed.</param>
	/// <param name="partial">The word being typed.</param>
	/// <param name="scopes">The flags of each scope, innermost first; the first match wins.</param>
	/// <returns><see langword="false"/> when the word is not the value of a known flag.</returns>
	public static bool TryWrite(string[] committed, string partial, params FlagChoices[][] scopes)
	{
		if (IsFlag(partial))
		{
			var eq = partial.IndexOf('=');
			if (eq < 0 || Find(scopes, partial.Substring(0, eq)) is not { } inline)
				return false;
			// The shell replaces the whole word, so the candidates repeat the flag.
			CompletionWriter.WriteFiltered(Array.ConvertAll(inline, v => partial.Substring(0, eq + 1) + v), partial);
			return true;
		}

		var last = committed.Length - 1;
		if (partial == "=")
			partial = "";
		else if (last > 0 && committed[last] == "=")
			last--;
		if (last < 0 || !IsFlag(committed[last]) || Find(scopes, committed[last]) is not { } values)
			return false;
		CompletionWriter.WriteFiltered(values, partial);
		return true;
	}

	private static bool IsFlag(string word) => word.Length > 1 && word[0] == '-';

	private static string[]? Find(FlagChoices[][] scopes, string flag)
	{
		foreach (var scope in scopes)
		{
			foreach (var choices in scope)
			{
				if (choices.Matches(flag))
					return choices.Values;
			}
		}

		return null;
	}
}
