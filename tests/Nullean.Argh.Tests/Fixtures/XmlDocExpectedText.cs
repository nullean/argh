namespace Nullean.Argh.Tests.Fixtures;

/// <summary>
/// The text of <c>xml-docs tags</c>. Nullean.Argh.Tests generates it from the compiler's documentation XML and the CLI host
/// from the <c>///</c> comments, so both test projects compare with it.
/// </summary>
internal static class XmlDocExpectedText
{
	public const string SummaryLine =
		"First line, same paragraph. Second paragraph with code, null and Overload. After it and after a break. 1. one 2. two, over two lines run --fast --twice";

	public const string NamespaceSummaryLine = "Commands whose docs use every tag, over two lines.";

	public const string LevelLine = "The level, over two lines. With a paragraph.";

	public static string Help(string app) =>
		$"""
		Usage: {app} xml-docs tags --level <string>

		   First line, same paragraph.
		   Second paragraph with code, null and Overload.
		   After it
		   and after a break.
		     1. one
		     2. two, over two lines
		     run --fast
		       --twice

		Global options:
		  -h, --help            Show help.
		  -v, --verbose
		  --severity <enum>     Enum default for global-flag parsing regression. [default: information]
		                        One of: <trace|information|warning>
		  -m, --mode <string>   Test-only global mode label (non-bool global short-option coverage). [default: ]

		Options:
		  -l, --level <string>  [required] {LevelLine}

		Notes:

		  Kept line one,
		  kept line two.
		  A paragraph.
		  After it
		  and after a break.
		    Term: Meaning
		    - fast: skips checks
		    - slow
		    - no term
		    1. first
		        - nested
		    2. second
		    Code: Meaning
		    - 0: success
		  See Overload, List, Add,
		  Uri and the overload.
		  Example:
		    tags --level fast
		""".ReplaceLineEndings("\n");

	/// <summary>The remarks in <c>__schema</c>, without the example.</summary>
	public static readonly string Notes = """
		Kept line one,
		kept line two.
		A paragraph.

		After it
		and after a break.
		  Term: Meaning
		  - fast: skips checks
		  - slow
		  - no term

		  1. first
		      - nested
		  2. second

		  Code: Meaning
		  - 0: success

		See Overload, List, Add,
		Uri and the overload.
		""".ReplaceLineEndings(
		"\n"
	);

	/// <summary><paramref name="text"/> without colors and trailing spaces.</summary>
	public static string Normalize(string text) =>
		string.Join(
			"\n",
			System.Text.RegularExpressions.Regex.Replace(text, @"\x1b\[[0-9;]*m", "").ReplaceLineEndings("\n").Split('\n').Select(static l => l.TrimEnd())
		).TrimEnd('\n');
}
