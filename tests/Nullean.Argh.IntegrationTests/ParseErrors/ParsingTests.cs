using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.ParseErrors;

/// <summary>How positionals, flags and environment variables bind, and what the errors say.</summary>
public class ParsingTests
{
	private const string Host = "Nullean.Argh.Tests.ParsingHost";

	/// <summary>Runs the host with <paramref name="variables"/> as <c>NAME=value</c> pairs, prefixed with <c>PARSING_</c>. An argument <c>''</c> is empty.</summary>
	private static (int ExitCode, string Out, string Error) Run(string variables, string args)
	{
		var environment = variables
			.Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Select(static v => v.Split('='))
			.ToDictionary(static v => "PARSING_" + v[0], static v => v[1]);
		var result = CliHostRunner.RunParsingHost(environment, args.Split(' ').Select(static a => a == "''" ? "" : a).ToArray());
		return (result.ExitCode ?? -1, CliHostRunner.StdoutText(result).Trim(), CliHostRunner.StderrText(result));
	}

	private static void ShouldPrint(string variables, string args, string expected)
	{
		var result = Run(variables, args);

		result.Error.Should().BeEmpty();
		result.Out.Should().Be(expected);
		result.ExitCode.Should().Be(0);
	}

	private static void ShouldFail(string variables, string args, string error, string helpFor)
	{
		var result = Run(variables, args);

		result.ExitCode.Should().Be(2);
		result.Error.Should().StartWith($"Error: {error}\n");
		if (helpFor != "*")
			result.Error.TrimEnd().Should().EndWith($"\nRun '{Host} {helpFor}--help' for usage.");
	}

	[Test]
	[Arguments("COUNT=3", "count", "[3] [none] null")]
	[Arguments("COUNT=3 NAME=n", "count", "[3] [n] null")]
	[Arguments("COUNT=3 NAME=n", "count 4", "[4] [n] null")]
	[Arguments("COUNT=3 NAME=n", "count 4 m --dry", "[4] [m] [True]")]
	[Arguments("COUNT=3 NAME=", "count", "[3] [none] null")]
	[Arguments("REST=1;2", "rest", "[1|2] [False]")]
	[Arguments("REST=1;2", "rest 3 --verbose", "[3] [True]")]
	[Arguments("", "rest", "[] [False]")]
	[Arguments("TAGS=a,b ID=7", "tags", "[a|b] [7]")]
	[Arguments("TAGS=a,b ID=7", "tags --tags c --ids 8 --ids 9", "[c] [8|9]")]
	[Arguments("TAGS= ID=", "tags", "null null")]
	[Arguments("", "tags", "null null")]
	[Arguments("TAGS=a,b ID=7", "need-tags", "[a|b] [7]")]
	public void Positionals_and_collections_fall_back_to_their_variable(string variables, string args, string expected) =>
		ShouldPrint(variables, args, expected);

	[Test]
	[Arguments("", "count", "missing required argument <count>.")]
	[Arguments("COUNT=x", "count", "invalid int for <count>: 'x'.")]
	[Arguments("COUNT=9", "count", "<count>: value must be between 1 and 5.")]
	[Arguments("REST=1;x", "rest", "invalid int for <numbers>: 'x'.")]
	[Arguments("TAGS=a", "need-tags", "missing required flag --ids.")]
	[Arguments("ID=1", "need-tags", "missing required flag --tags.")]
	[Arguments("ID=x", "tags", "invalid int for --ids: 'x'.")]
	public void Missing_and_invalid_variables_fail(string variables, string args, string error) => ShouldFail(variables, args, error, "*");

	[Test]
	[Arguments("count x", "invalid int for <count>: 'x'.")]
	[Arguments("count 9", "<count>: value must be between 1 and 5.")]
	[Arguments("rest 1 x", "invalid int for <numbers>: 'x'.")]
	[Arguments("any-path ''", "invalid path for <path>: ''.")]
	[Arguments("target bad", "<name>: must not be bad.")]
	public void Errors_for_a_positional_do_not_call_it_a_flag(string args, string error) => ShouldFail("", args, error, "*");

	[Test]
	[Arguments("file --path ''", "invalid path for --path: ''.", "file ")]
	[Arguments("file --path=", "invalid path for --path: ''.", "file ")]
	[Arguments("folder --path ''", "invalid path for --path: ''.", "folder ")]
	[Arguments("files --path a --path ''", "invalid path for --path: ''.", "files ")]
	public void An_empty_path_is_an_error(string args, string error, string helpFor) => ShouldFail("", args, error, helpFor);

	[Test]
	[Arguments("items", "[0] []")]
	[Arguments("items --items a --items b", "[2] [a|b]")]
	public void A_params_flag_may_be_left_out(string args, string expected) => ShouldPrint("", args, expected);

	[Test]
	[Arguments("flags -- --name", "[none] [False] [--name]")]
	[Arguments("flags -n x -- -v", "[x] [False] [-v]")]
	[Arguments("flags -- --help", "[none] [False] [--help]")]
	[Arguments("flags -v --", "[none] [True] null")]
	[Arguments("rest -- -1 -2", "[-1|-2] [False]")]
	[Arguments("count -- 2 --", "[2] [--] null")]
	public void Everything_after_a_double_dash_is_positional(string args, string expected) => ShouldPrint("", args, expected);

	[Test]
	[Arguments("flags -- a b", "unexpected argument 'b'.")]
	[Arguments("plain run -- a", "unexpected argument 'a'.")]
	public void Too_many_arguments_after_a_double_dash_fail(string args, string error) => ShouldFail("", args, error, "*");

	[Test]
	[Arguments("flags -V", "unknown short option '-V'.", "flags ")]
	[Arguments("flags -V x", "unknown short option '-V'.", "flags ")]
	[Arguments("plain run -V", "unknown short option '-V'.", "plain run ")]
	[Arguments("own -V", "unknown short option '-V'.", "own ")]
	[Arguments("own -z", "missing value for short flag '-z'.", "own ")]
	public void A_short_flag_at_the_end_is_unknown_or_lacks_a_value(string args, string error, string helpFor) => ShouldFail("", args, error, helpFor);

	[Test]
	[Arguments("--bogus run", "unknown option '--bogus'.", "")]
	[Arguments("--bogus=1", "unknown option '--bogus'.", "")]
	[Arguments("-b", "unknown short option '-b'.", "")]
	[Arguments("plain --bogus run", "unknown option '--bogus'.", "plain ")]
	[Arguments("own --bogus run", "unknown option '--bogus'.", "own ")]
	[Arguments("own --zone", "missing value for flag --zone.", "own ")]
	[Arguments("own -zx run", "combined short flags (e.g. -abc) are not supported.", "own ")]
	[Arguments("own inner --bogus run", "unknown option '--bogus'.", "own inner ")]
	public void Errors_before_the_command_point_at_the_help_of_the_namespace(string args, string error, string helpFor) => ShouldFail("", args, error, helpFor);

	[Test]
	[Arguments("own --zone z inner run", "[z]")]
	[Arguments("own inner --zone z run", "[z]")]
	[Arguments("own inner -z z run", "[z]")]
	public void A_nested_namespace_takes_the_options_of_its_parent(string args, string expected) => ShouldPrint("", args, expected);

	[Test]
	[Arguments("plain --quiet ''", "run")]
	[Arguments("own inner --zone z ''", "run")]
	[Arguments("own inner --z", "--zone")]
	public void Completion_knows_the_options_of_the_enclosing_scope(string args, string expected) => ShouldPrint("", $"__complete bash -- {args}", expected);

	[Test]
	[Arguments("flags --text a", "--text")]
	[Arguments("count 1 --name a", "--name")]
	[Arguments("rest --numbers 1 2", "--numbers")]
	[Arguments("switch --on", "--on")]
	[Arguments("switch --no-off", "--no-off")]
	public void A_positional_is_not_a_flag(string args, string option) => ShouldFail("", args, $"unknown option '{option}'.", args[..args.IndexOf(' ')] + " ");

	[Test]
	[Arguments("convert --output html --html-indent 6", "--html-indent: value must be between 1 and 5.")]
	[Arguments("convert --output html --html-title long", "--html-title: value must be at most 3 characters.")]
	[Arguments("convert --output csv --csv-columns 0", "--csv-columns: value must be between 1 and 9.")]
	[Arguments("convert --output csv --csv-columns 1 --csv-separator .", "--csv-separator: ")]
	[Arguments("convert-arg html --indent 6", "--indent: value must be between 1 and 5.")]
	public void A_union_case_checks_its_validation_attributes(string args, string error)
	{
		var result = Run("", args);

		result.ExitCode.Should().Be(2);
		result.Error.Should().StartWith($"Error: {error}");
	}

	[Test]
	[Arguments("convert --output html", "[Html { Indent = 2, Title =  }]")]
	[Arguments("convert --output csv --csv-columns 1 --html-indent 6", "[Csv { Columns = 1, Separator = , }]")]
	public void Another_union_case_is_not_checked(string args, string expected) => ShouldPrint("", args, expected);

	[Test]
	public void A_record_parameter_takes_the_attributes_of_its_property()
	{
		ShouldFail("", "size --width 9", "--width: value must be between 1 and 5.", "size ");
		ShouldPrint("HEIGHT=7", "size", "[2] [7]");
	}

	[Test]
	public void Hidden_members_and_unions_are_not_shown()
	{
		ShouldPrint("", "secrets --code a --pin b --output html --html-indent 1", "[a] [1] [b] [Html { Indent = 1, Title =  }]");
		foreach (var args in new[] { "secrets --help", "__complete bash -- secrets --" })
			Run("", args).Out.Should().Contain("--shown").And.NotContainAny("--code", "--pin", "--output", "--html", "--csv");

		using var schema = JsonDocument.Parse(Run("", "__schema").Out);
		schema
			.RootElement
			.GetProperty("commands")
			.EnumerateArray()
			.Single(static c => c.GetProperty("name").GetString() == "secrets")
			.GetProperty("parameters")
			.EnumerateArray()
			.Where(static p => !p.TryGetProperty("hidden", out var hidden) || !hidden.GetBoolean())
			.Select(static p => p.GetProperty("name").GetString())
			.Should()
			.Contain("shown")
			.And
			.BeSubsetOf(["shown", "quiet"]);
	}

	[Test]
	public void Help_shows_the_constraints_of_a_union_case() =>
		Run("", "convert --help").Out.Should().Contain("Applies when --output is html. [default: 2] [range: 1-5]");
}
