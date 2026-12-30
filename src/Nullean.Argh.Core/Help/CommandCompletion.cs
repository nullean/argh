using System.ComponentModel;

namespace Nullean.Argh.Help;

/// <summary>A flag, as generated code describes it to <see cref="CommandCompletion"/>.</summary>
/// <param name="spellings">Every spelling of the flag with its dashes: long name, aliases, short option and <c>--no-</c> form.</param>
/// <param name="takesValue">Whether the next word is the flag's value.</param>
/// <param name="values">The values as a user types them, when the flag takes one of a fixed set.</param>
/// <param name="hidden">Not suggested. Once typed, its values complete like those of any other flag.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompletionFlag(string[] spellings, bool takesValue, string[]? values = null, bool hidden = false)
{
	internal string[] Spellings { get; } = spellings;

	internal bool TakesValue { get; } = takesValue;

	internal string[] Values { get; } = values ?? [];

	internal bool Hidden { get; } = hidden;

	/// <summary>Long names match ignoring case and short options match exactly, as they do when parsing.</summary>
	internal bool Matches(string flag)
	{
		foreach (var spelling in Spellings)
		{
			if (SpellingComparer.Instance.Equals(spelling, flag))
				return true;
		}

		return false;
	}

	internal sealed class SpellingComparer : IEqualityComparer<string>
	{
		public static readonly SpellingComparer Instance = new();

		private static bool IsLong(string flag) => flag.StartsWith("--", StringComparison.Ordinal);

		public bool Equals(string? x, string? y) =>
			string.Equals(x, y, x is not null && IsLong(x) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

		public int GetHashCode(string flag) => (IsLong(flag) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).GetHashCode(flag);
	}
}

/// <summary>A command, namespace or shortcut that can follow in a <see cref="CompletionScope"/>.</summary>
/// <param name="name">The name as a user types it.</param>
/// <param name="scope">What can follow the name; <see langword="null"/> for a shortcut, which is replaced before it is looked up.</param>
/// <param name="hidden">Not suggested. Once typed, it completes like any other.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompletionName(string name, Func<CompletionScope>? scope = null, bool hidden = false)
{
	internal string Name { get; } = name;

	internal Func<CompletionScope>? Scope { get; } = scope;

	internal bool Hidden { get; } = hidden;
}

/// <summary>What can be typed at the root, in a namespace or after a command.</summary>
/// <param name="flags">The flags declared here. Those of the enclosing scopes stay available.</param>
/// <param name="names">The commands, namespaces and shortcuts; <see langword="null"/> for a command.</param>
/// <param name="defaultCommand">The command that runs when no name is given.</param>
/// <param name="takesArguments">Whether a command takes positional arguments.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompletionScope(
	CompletionFlag[] flags,
	CompletionName[]? names = null,
	Func<CompletionScope>? defaultCommand = null,
	bool takesArguments = false
)
{
	private CompletionScope? _default;

	internal CompletionFlag[] Flags { get; } = flags;

	/// <summary>Whether a name can follow, which it can't after a command.</summary>
	internal bool HasNames { get; } = names is not null;

	internal CompletionName[] Names { get; } = names ?? [];

	internal CompletionScope? Default => _default ??= defaultCommand?.Invoke();

	internal bool TakesArguments { get; } = takesArguments;

	internal CompletionFlag? Find(string flag) => Array.Find(Flags, f => f.Matches(flag));
}

/// <summary>Answers <c>__complete</c>: walks the words on the command line and writes what can follow.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CommandCompletion
{
	private static readonly string[] HelpFlags = ["--help", "-h"];

	/// <summary>Writes the candidates for the last of <paramref name="words"/>, which is the word being typed.</summary>
	/// <param name="words">The words after the name of the app.</param>
	/// <param name="root">What can be typed at the root.</param>
	/// <param name="applyAliases">Replaces an alias at an index of the words by its target.</param>
	public static void Write(ReadOnlySpan<string> words, CompletionScope root, Func<string[], int, string[]>? applyAliases = null)
	{
		// Not words[..^1] and words[^1]: netstandard2.0 has no System.Index or System.Range.
		var partial = words.Length == 0 ? "" : words[words.Length - 1];
		var typed = words.Length > 1 ? words.Slice(0, words.Length - 1).ToArray() : [];

		// The scopes entered so far, innermost first: a flag there wins over an outer one spelled the same.
		var scopes = new List<CompletionScope> { root };
		var namesFollow = true;
		for (var i = 0; i < typed.Length; i++)
		{
			var word = typed[i];
			if (word == "--")
				return;

			if (IsFlag(word))
			{
				var flag = Find(scopes, word);
				if (flag is null && namesFollow && scopes[0].Default is { } handler && handler.Find(FlagName(word)) is { } own)
				{
					Enter(handler);
					flag = own;
				}

				// Bash splits --flag=value into three words. An unknown flag counts as a switch: its value can't be told from a name.
				if (i + 1 < typed.Length && typed[i + 1] == "=")
					i++;
				else if (flag is not { TakesValue: true } || word.IndexOf('=') >= 0)
					continue;

				if (++i < typed.Length)
					continue;
				// The flag's value is what is being typed. A flag may be typed there too, to correct the line.
				if (partial.StartsWith("-", StringComparison.Ordinal))
					break;
				CompletionWriter.WriteFiltered(flag?.Values ?? [], partial == "=" ? "" : partial);
				return;
			}

			if (!namesFollow)
				continue;

			if (scopes.Count == 1 && applyAliases is not null)
			{
				typed = applyAliases(typed, i);
				applyAliases = null;
				word = typed[i];
			}

			if (Array.Find(scopes[0].Names, n => string.Equals(n.Name, word, StringComparison.OrdinalIgnoreCase)) is { Scope: { } next })
			{
				scopes.Insert(0, next());
				namesFollow = scopes[0].HasNames;
			}
			else if (scopes[0].Default is { TakesArguments: true } handler)
				Enter(handler);
			else
				return;
		}

		WriteFor(scopes, namesFollow, partial);

		void Enter(CompletionScope command)
		{
			scopes.Insert(0, command);
			namesFollow = false;
		}
	}

	private static void WriteFor(List<CompletionScope> scopes, bool namesFollow, string partial)
	{
		if (!partial.StartsWith("-", StringComparison.Ordinal))
		{
			if (namesFollow)
				CompletionWriter.WriteFiltered(Array.ConvertAll(Array.FindAll(scopes[0].Names, static n => !n.Hidden), static n => n.Name), partial);
			return;
		}

		var atRoot = scopes.Count == 1;
		if (namesFollow && scopes[0].Default is { } handler)
			scopes.Insert(1, handler);

		var eq = partial.IndexOf('=');
		if (eq >= 0)
		{
			// The shell replaces the whole word, so the candidates repeat the flag.
			if (Find(scopes, partial) is { } flag)
				CompletionWriter.WriteFiltered(Array.ConvertAll(flag.Values, v => partial.Substring(0, eq + 1) + v), partial);
			return;
		}

		var flags = new HashSet<string>(HelpFlags, CompletionFlag.SpellingComparer.Instance);
		if (atRoot)
			flags.Add("--version");
		foreach (var scope in scopes)
		{
			foreach (var flag in scope.Flags)
			{
				if (!flag.Hidden)
					flags.UnionWith(flag.Spellings);
			}
		}

		CompletionWriter.WriteFiltered(flags.ToArray(), partial);
	}

	private static bool IsFlag(string word) => word.Length > 1 && word[0] == '-';

	/// <summary>The part before <c>=</c>.</summary>
	private static string FlagName(string word) => word.IndexOf('=') is >= 0 and var eq ? word.Substring(0, eq) : word;

	private static CompletionFlag? Find(List<CompletionScope> scopes, string word)
	{
		var name = FlagName(word);
		foreach (var scope in scopes)
		{
			if (scope.Find(name) is { } flag)
				return flag;
		}

		return null;
	}
}
