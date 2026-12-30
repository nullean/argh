using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Help;

/// <summary>The text of <c>--help</c>, as written: these tests don't trim lines.</summary>
public class HelpTextTests
{
	private static readonly Dictionary<string, string> NoColor = new(StringComparer.Ordinal) { ["NO_COLOR"] = "1" };

	private static string Stdout(params string[] args) => ConsoleOutput.Normalize(CliHostRunner.StdoutText(CliHostRunner.Run(NoColor, args)));

	private static string Stderr(params string[] args) => ConsoleOutput.Normalize(CliHostRunner.StderrText(CliHostRunner.Run(NoColor, args)));

	[Test]
	[Arguments("--path", @"[default: c:\temp\x]")]
	[Arguments("--quote", "[default: \"]")]
	[Arguments("--tab", @"[default: a\tb]")]
	[Arguments("--apostrophe", "[default: ']")]
	[Arguments("--backslash", @"[default: \]")]
	public void Text_default_shows_its_value(string option, string expected) =>
		Stdout("help-text", "defaults", "--help")
			.Split('\n')
			.Single(l => l.StartsWith("  " + option + " ", StringComparison.Ordinal))
			.Should()
			.EndWith("  " + expected);

	[Test]
	public void Schema_has_the_value_of_a_text_default()
	{
		using var schema = JsonDocument.Parse(Stdout("__schema"));

		var ns = schema.RootElement.GetProperty("namespaces").EnumerateArray().Single(static n => n.GetProperty("segment").GetString() == "help-text");
		var command = ns.GetProperty("commands").EnumerateArray().Single(static c => c.GetProperty("name").GetString() == "defaults");
		var defaults = command
			.GetProperty("parameters")
			.EnumerateArray()
			.Where(static p => p.TryGetProperty("defaultValue", out _))
			.ToDictionary(static p => p.GetProperty("name").GetString()!, static p => p.GetProperty("defaultValue").GetString());
		defaults["path"].Should().Be(@"c:\temp\x");
		defaults["quote"].Should().Be("\"");
		defaults["tab"].Should().Be("a\tb");
	}

	[Test]
	[Arguments("One of: <fast|complete|undocumented> (fast: Skips checks.; complete: Checks everything.)")]
	[Arguments("One or more of: <fast|complete|undocumented> (fast: Skips checks.; complete: Checks everything.)")]
	[Arguments("One of: <online|offline> (online: Uses the network.; offline: Uses the cache.)")]
	public void Enum_members_show_their_docs(string expected) => Stdout("help-text", "enums", "--help").Should().Contain(expected);

	[Test]
	public void Enum_members_of_a_parameter_object_show_their_docs() =>
		Stdout("help-text", "enum-members", "--help")
			.Split('\n')
			.Count(static l => l.EndsWith("(fast: Skips checks.; complete: Checks everything.)", StringComparison.Ordinal))
			.Should()
			.Be(2);

	[Test]
	public void System_enum_lists_only_its_members() => Stdout("help-text", "enums", "--help").Should().Contain("|saturday>\n");

	[Test]
	[Arguments("  -d, --preview, --dry-run ")]
	[Arguments("  -y, --yes, --[no-]confirm ")]
	public void Switch_lists_its_aliases(string expected) => Stdout("help-text", "switches", "--help").Should().Contain(expected);

	[Test]
	public void Range_with_a_negative_limit_is_unambiguous()
	{
		var help = Stdout("help-text", "ranges", "--help");
		help.Should().Contain("[range: -5..5]");
		help.Should().Contain("[range: 1-9]");
	}

	[Test]
	public void Notes_follow_one_blank_line() =>
		Stdout("help-text", "notes", "--help").Should().Contain("coverage). [default: ]\n\nNotes:\n  First line.\n  Second line.\n");

	[Test]
	public void Paragraph_with_only_code_has_one_line() =>
		Stdout("help-text", "notes", "--help").Should().Contain("\n  Second line.\n  only code\n  Last line.\n");

	[Test]
	[Arguments("--help")]
	[Arguments("help-text --help")]
	[Arguments("help-text undocumented --help")]
	[Arguments("help-text no-options --help")]
	public void No_line_ends_in_a_space(string args) => Stdout(args.Split(' ')).Split('\n').Should().NotContain(static l => l.EndsWith(' '));

	[Test]
	public void Name_longer_than_the_column_has_a_line_of_its_own() =>
		Stdout("--help")
			.Should()
			.Contain("  validate-existing-file-extensions-collection\n" + new string(' ', 40) + "Combine [Existing] and [FileExtensions]\n");

	[Test]
	public void Names_with_wide_characters_line_up()
	{
		// The names themselves depend on the encoding of the console.
		var help = Stdout("unicode", "--help");
		help.Should().MatchRegex(@"\n  unicode \S{4}    Accented command name\.\n");
		// Under code page 932 the host writes two bytes per character and this runner decodes UTF-8, so the count isn't 3.
		if (Environment.GetEnvironmentVariable("ARGH_TEST_CONSOLE_CODEPAGE") != "932")
			help.Should().MatchRegex(@"\n  unicode \S{3}  CJK command name\.\n");
	}

	[Test]
	public void Other_names_of_a_hidden_command_are_hidden()
	{
		Stdout("help-text", "--help").Should().NotContain("internal");
		Stdout("__complete", "bash", "--", "help-text", "").Should().NotContain("internal");
		CliHostRunner.Run(NoColor, "help-text", "internal-tools").ExitCode.Should().Be(0);
	}

	[Test]
	[Arguments("help-text internal")]
	[Arguments("help-text hidden-option --tokn x")]
	public void Suggestions_leave_out_what_is_hidden(string args) =>
		Stderr(args.Split(' ')).Should().StartWith("Error: unknown ").And.NotContain("Did you mean").And.NotContain("token");
}
