using System.ComponentModel;

namespace Nullean.Argh.Help;

/// <summary>
/// Shells for which static completion script templates are provided (<see cref="CompletionScriptTemplates"/>).
/// </summary>
public enum CompletionShell
{
	/// <summary>Bourne-again shell (<c>bash</c>).</summary>
	Bash = 0,

	/// <summary>Z shell (<c>zsh</c>).</summary>
	Zsh = 1,

	/// <summary>Friendly interactive shell (<c>fish</c>).</summary>
	Fish = 2,
}

/// <summary>
/// Shell completion script templates. Each template is a single string containing <c>{0}</c> placeholders for the application executable name. Prefer <c>template.Replace("{0}", appName)</c> (or escape literal braces as <c>{{</c>/<c>}}</c> if you use <see cref="string.Format(string, object?)"/>), because shell syntax includes braces that would confuse <c>string.Format</c>. The app prints these when invoked as <c>__completion bash|zsh|fish</c>; installed scripts call <c>__complete</c> for tab candidates (see <see cref="CompletionProtocol"/>).
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CompletionScriptTemplates
{
	/// <summary>
	/// Bash completion script template. Replace <c>{0}</c> with the program name (e.g. <c>myapp</c>). The template assumes the CLI exposes a completion protocol such as <c>{0} __complete bash ...</c>.
	/// </summary>
	/// <returns>A format string with <c>{0}</c> for the executable name.</returns>
	public static string GetBash() =>
		"""
		# Generated completion — replace {0} with your executable name.
		# Works in bash 3.2+, the macOS default, so it has no mapfile (bash 4+).
		_{0}_completion() {
		  local app={0} line word strip= joined=
		  local -a words
		  COMPREPLY=()
		  # An app that is run by its path may not be on PATH
		  if [[ $1 == */* ]]; then app=${1/#\~/$HOME}; fi
		  # The words after the executable, up to the cursor. bash 4+ splits --flag=value at the '=', so put it together again
		  for word in "${COMP_WORDS[@]:1:COMP_CWORD}"; do
		    if [[ $word == = && ${#words[@]} -gt 0 && ${words[${#words[@]}-1]} == --* ]]; then
		      words[${#words[@]}-1]+==; joined=1
		    elif [[ -n $joined ]]; then
		      words[${#words[@]}-1]+=$word; joined=
		    else
		      words+=("$word")
		    fi
		  done
		  # bash replaces only what follows the '=', unless COMP_WORDBREAKS leaves it out
		  word=${words[${#words[@]}-1]}
		  if [[ $word == --*=* && $COMP_WORDBREAKS == *=* ]]; then strip=${word%=*}=; fi
		  while IFS= read -r line; do COMPREPLY+=("${line#"$strip"}"); done < <("$app" __complete bash -- "${words[@]}")
		}
		# Git Bash completes the command itself to {0}.exe
		complete -o default -F _{0}_completion {0} {0}.exe

		""".Replace(
			"\r\n",
			"\n"
		);

	/// <summary>
	/// Zsh completion script template. Replace <c>{0}</c> with the program name. The template assumes <c>{0} __complete zsh ...</c>.
	/// </summary>
	/// <returns>A format string with <c>{0}</c> for the executable name.</returns>
	public static string GetZsh() =>
		"# Generated completion — replace {0} with your executable name.\n" +
			"# Passes the words after the command name, up to the cursor (words[2,CURRENT], 1-based), so nested subcommands\n" +
			"# complete. When the cursor follows a space, words[CURRENT] is the empty word being completed.\n" + "#compdef {0}\n" + "_{0}_completion() {\n" +
			"  local -a reply\n" + "  reply=(${(f)\"$({0} __complete zsh -- \"${(@)words[2,CURRENT]}\")\"})\n" + "  compadd -a reply\n" + "}\n" +
			"compdef _{0}_completion {0}\n";

	/// <summary>
	/// Fish completion script template. Replace <c>{0}</c> with the program name. The template assumes <c>{0} __complete fish ...</c>.
	/// </summary>
	/// <returns>A format string with <c>{0}</c> for the executable name.</returns>
	public static string GetFish() =>
		"# Generated completion — replace {0} with your executable name.\n" +
			"# Passes the tokens before the cursor, without the program name, then the token being completed, as cobra does.\n" + "# Requires fish 3.4+.\n" +
			"complete -c {0} -f -a \"({0} __complete fish -- (commandline -opc)[2..-1] (commandline -ct))\"\n";
}
