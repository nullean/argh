using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

/// <summary>
/// Booleans read like clap's <c>BoolishValueParser</c> on the command line and <c>FalseyValueParser</c> from environment
/// variables; the command line wins over the environment variable, which wins over the default.
/// </summary>
public class BoolBindingTests
{
	private static string Run(params string[] args) => Run(null, args);

	private static string Run(IReadOnlyDictionary<string, string>? env, params string[] args)
	{
		var result = CliHostRunner.RunBoolHost(env, args);
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		return CliHostRunner.StdoutText(result).Trim();
	}

	private static string RunFails(params string[] args)
	{
		var result = CliHostRunner.RunBoolHost(null, args);
		result.ExitCode.Should().Be(2);
		return ConsoleOutput.Normalize(CliHostRunner.StderrText(result));
	}

	private static Dictionary<string, string> Env(string name, string value) => new() { [name] = value };

	private const string Defaults = "force:False color:True dry-run:null from-env:False maybe:null";

	[Test]
	public void Defaults_apply_when_nothing_is_given() => Run("bool-flags").Should().Be(Defaults);

	[Test]
	[Arguments("--force")]
	[Arguments("-f")]
	[Arguments("--force=y")]
	[Arguments("--force=Yes")]
	[Arguments("--force=T")]
	[Arguments("--force=TRUE")]
	[Arguments("--force=on")]
	[Arguments("--force=1")]
	[Arguments("-f=YES")]
	public void A_true_value_sets_a_plain_bool(string arg) => Run("bool-flags", arg).Should().StartWith("force:True ");

	[Test]
	[Arguments("--color=n")]
	[Arguments("--color=NO")]
	[Arguments("--color=f")]
	[Arguments("--color=False")]
	[Arguments("--color=OFF")]
	[Arguments("--color=0")]
	public void A_false_value_clears_a_plain_bool_that_starts_on(string arg) => Run("bool-flags", arg).Should().Contain(" color:False ");

	[Test]
	[Arguments("--force=false")]
	[Arguments("-f=false")]
	[Arguments("-f=No")]
	public void A_false_value_leaves_a_plain_bool_off(string arg) => Run("bool-flags", arg).Should().StartWith("force:False ");

	[Test]
	[Arguments("--dry-run", "True")]
	[Arguments("-d", "True")]
	[Arguments("--dry-run=on", "True")]
	[Arguments("--dry-run=No", "False")]
	[Arguments("--no-dry-run", "False")]
	public void A_nullable_bool_reads_its_value_and_negation(string arg, string expected) => Run("bool-flags", arg).Should().Contain($" dry-run:{expected} ");

	[Test]
	[Arguments("--force=bogus", "force", "bogus")]
	[Arguments("--force=", "force", "")]
	[Arguments("--force=2", "force", "2")]
	[Arguments("--force=yeah", "force", "yeah")]
	[Arguments("-f=nope", "force", "nope")]
	[Arguments("--dry-run=bogus", "dry-run", "bogus")]
	[Arguments("--dry-run=no-way", "dry-run", "no-way")]
	public void A_value_that_isnt_a_boolean_fails(string arg, string flag, string value) =>
		RunFails("bool-flags", arg).Should().StartWith($"Error: invalid bool for --{flag}: '{value}'. Expected true/false, yes/no, y/n, t/f, on/off or 1/0.");

	[Test]
	[Arguments("--no-dry-run=true")]
	[Arguments("--no-dry-run=false")]
	[Arguments("--no-dry-run=")]
	[Arguments("--no-dry-run=maybe")]
	public void A_negated_flag_doesnt_take_a_value(string arg) =>
		RunFails("bool-flags", arg)
			.TrimEnd()
			.Should()
			.Be(
				"Error: --no-dry-run doesn't take a value.\n\n" + "  -d, --[no-]dry-run  Nullable bool.\n\n" +
					$"Run '{CliHostPaths.BoolHostAssemblyName} bool-flags --help' for usage."
			);

	[Test]
	[Arguments("no-maybe", "bool-dto", "--no-maybe=yes")]
	[Arguments("no-tri", "bool-ns", "--no-tri=false", "show")]
	[Arguments("no-tri", "bool-ns", "show", "--no-tri=")]
	public void A_negated_member_or_option_doesnt_take_a_value(string flag, params string[] args) =>
		RunFails(args).Should().StartWith($"Error: --{flag} doesn't take a value.");

	[Test]
	[Arguments("false", "False")]
	[Arguments("FALSE", "False")]
	[Arguments("False", "False")]
	[Arguments("no", "False")]
	[Arguments("Off", "False")]
	[Arguments("n", "False")]
	[Arguments("F", "False")]
	[Arguments("0", "False")]
	[Arguments("true", "True")]
	[Arguments("YES", "True")]
	[Arguments("1", "True")]
	[Arguments("2", "True")]
	[Arguments("anything", "True")]
	public void An_environment_variable_is_false_only_for_a_false_spelling(string value, string expected)
	{
		Run(Env("ARGH_TEST_BOOL", value), "bool-flags").Should().Contain($" from-env:{expected} ");
		Run(Env("ARGH_TEST_NBOOL", value), "bool-flags").Should().EndWith($" maybe:{expected}");
	}

	[Test]
	[Arguments("ARGH_TEST_BOOL", "true", "--from-env=false", " from-env:False ")]
	[Arguments("ARGH_TEST_BOOL", "false", "--from-env", " from-env:True ")]
	[Arguments("ARGH_TEST_NBOOL", "true", "--no-maybe", " maybe:False")]
	[Arguments("ARGH_TEST_NBOOL", "no", "--maybe", " maybe:True")]
	public void The_command_line_wins_over_the_environment_variable(string name, string value, string arg, string expected) =>
		Run(Env(name, value), "bool-flags", arg).Should().Contain(expected);

	[Test]
	[Arguments("first:False second:null")]
	[Arguments("first:True second:null", "yes")]
	[Arguments("first:False second:False", "Off", "0")]
	[Arguments("first:True second:True", "T", "on")]
	public void Bool_arguments_read_the_same_spellings(string expected, params string[] args) => Run(["bool-args", .. args]).Should().Be(expected);

	[Test]
	public void A_bool_argument_that_isnt_a_boolean_fails() =>
		RunFails("bool-args", "bogus").Should().StartWith("Error: invalid bool for <first>: 'bogus'. Expected true/false, yes/no, y/n, t/f, on/off or 1/0.");

	[Test]
	public void A_bool_collection_reads_each_element() => Run("bool-list", "--bits", "ON", "--bits", "f", "--bits", "1").Should().Be("bits:True,False,True");

	[Test]
	public void A_bool_collection_element_that_isnt_a_boolean_fails() =>
		RunFails("bool-list", "--bits", "true", "--bits", "maybe")
			.Should()
			.StartWith("Error: invalid bool for --bits: 'maybe'. Expected true/false, yes/no, y/n, t/f, on/off or 1/0.");

	[Test]
	[Arguments("pretty:True wide:False", "bool-union", "--format=json")]
	[Arguments("pretty:False wide:False", "bool-union", "--format=json", "--no-json-pretty")]
	[Arguments("pretty:False wide:True", "bool-union", "--format=json", "--json-pretty=false", "--json-wide=yes")]
	[Arguments("pretty:True wide:False", "bool-union", "--format=json", "--json-pretty=1", "--json-wide=0")]
	public void Union_case_flags_read_their_values(string expected, params string[] args) => Run(args).Should().Be(expected);

	[Test]
	[Arguments("fast:False maybe:null lit:True")]
	[Arguments("fast:True maybe:True lit:True", "--fast", "--maybe")]
	[Arguments("fast:False maybe:False lit:False", "--fast=false", "--maybe=no", "--lit=0")]
	[Arguments("fast:False maybe:False lit:True", "--no-maybe")]
	public void AsParameters_bool_members_read_their_values(string expected, params string[] args) => Run(["bool-dto", .. args]).Should().Be(expected);

	[Test]
	public void AsParameters_bool_member_reads_its_environment_variable_after_the_command_line()
	{
		Run(Env("ARGH_TEST_DTO_LIT", "false"), "bool-dto").Should().EndWith(" lit:False");
		Run(Env("ARGH_TEST_DTO_LIT", "false"), "bool-dto", "--lit").Should().EndWith(" lit:True");
	}

	[Test]
	public void AsParameters_bool_member_that_isnt_a_boolean_fails() =>
		RunFails("bool-dto", "--fast=bogus")
			.Should()
			.StartWith("Error: invalid bool for --fast: 'bogus'. Expected true/false, yes/no, y/n, t/f, on/off or 1/0.");

	[Test]
	[Arguments("verbose:False progress:True", "bool-global")]
	[Arguments("verbose:True progress:True", "--verbose", "bool-global")]
	[Arguments("verbose:False progress:True", "--verbose=false", "bool-global")]
	[Arguments("verbose:False progress:True", "bool-global", "-v=no")]
	[Arguments("verbose:False progress:False", "--progress=off", "bool-global")]
	[Arguments("verbose:False progress:False", "bool-global", "--progress=0")]
	public void A_bool_global_option_reads_its_value_before_or_after_the_command(string expected, params string[] args) => Run(args).Should().Be(expected);

	[Test]
	[Arguments("0", "progress:False", "bool-global")]
	[Arguments("0", "progress:True", "bool-global", "--progress")]
	[Arguments("yes", "progress:False", "bool-global", "--progress=no")]
	public void A_bool_global_option_wins_over_its_environment_variable(string env, string expected, params string[] args) =>
		Run(Env("ARGH_TEST_PROGRESS", env), args).Should().EndWith(expected);

	[Test]
	public void A_bool_global_option_that_isnt_a_boolean_fails_before_the_command() =>
		RunFails("--progress=bogus", "bool-global")
			.Should()
			.StartWith("Error: invalid bool for --progress: 'bogus'. Expected true/false, yes/no, y/n, t/f, on/off or 1/0.");

	[Test]
	[Arguments("1", "loud:True", "bool-ns", "show")]
	[Arguments("1", "loud:False", "bool-ns", "show", "--loud=false")]
	[Arguments("no", "loud:True", "bool-ns", "show", "--loud")]
	public void A_namespace_bool_wins_over_its_environment_variable(string env, string expected, params string[] args) =>
		Run(Env("ARGH_TEST_NS_LOUD", env), args).Should().Contain($" {expected} ");

	[Test]
	[Arguments("yes", "tri:True", "bool-ns", "show")]
	[Arguments("yes", "tri:False", "bool-ns", "show", "--no-tri")]
	[Arguments("off", "tri:False", "bool-ns", "show")]
	public void A_namespace_nullable_bool_wins_over_its_environment_variable(string env, string expected, params string[] args) =>
		Run(Env("ARGH_TEST_NS_TRI", env), args).Should().EndWith($" {expected}");
}
