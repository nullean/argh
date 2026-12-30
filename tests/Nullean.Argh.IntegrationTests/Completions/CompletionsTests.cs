using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Completions;

public class CompletionsTests
{
	[Test]
	public void Zsh_nonempty()
	{
		var result = CliHostRunner.Run("__completion", "zsh");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Should().NotBeNullOrWhiteSpace();
	}

	[Test]
	public void Fish_nonempty()
	{
		var result = CliHostRunner.Run("__completion", "fish");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Should().NotBeNullOrWhiteSpace();
	}

	[Test]
	public void Zsh_contains_complete_keyword()
	{
		var result = CliHostRunner.Run("__completion", "zsh");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Should().Contain("complete");
	}

	[Test]
	public void Fish_contains_complete_keyword()
	{
		var result = CliHostRunner.Run("__completion", "fish");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Should().Contain("complete");
	}

	// The scripts are tested in each real shell by the completion-test CI job (tests/completion); these pin the
	// fixes it found, so a template change that reintroduces one fails here too.

	[Test]
	public void Bash_script_runs_in_bash_3_2_and_sends_words_up_to_the_cursor()
	{
		var stdout = CliHostRunner.StdoutText(CliHostRunner.Run("__completion", "bash"));
		stdout
			.Split('\n')
			.Where(l => !l.TrimStart().StartsWith('#'))
			.Should()
			.NotContain(l => l.Contains("mapfile"), "bash 3.2, the macOS default, has no mapfile");
		stdout.Should().Contain("while IFS= read -r line");
		stdout.Should().Contain("\"${COMP_WORDS[@]:1:COMP_CWORD}\"").And.Contain("{0}.exe".Replace("{0}", CliHostPaths.CliHostAssemblyName));
	}

	[Test]
	public void Zsh_script_sends_every_word_after_the_command_name()
	{
		var stdout = CliHostRunner.StdoutText(CliHostRunner.Run("__completion", "zsh"));
		stdout.Should().Contain("\"${(@)words[2,CURRENT]}\"");
		stdout.Should().NotContain("${words[@]:2}", "the zero-based form drops the first CLI word");
	}

	[Test]
	public void Fish_script_sends_the_token_being_completed()
	{
		var stdout = CliHostRunner.StdoutText(CliHostRunner.Run("__completion", "fish"));
		stdout.Should().Contain("(commandline -opc)[2..-1] (commandline -ct)");
	}

	[Test]
	[Arguments("powershell")]
	[Arguments("pwsh")]
	public void PowerShell_registers_a_native_completer(string shell)
	{
		var result = CliHostRunner.Run("__completion", shell);
		result.ExitCode.Should().Be(0);
		var stdout = CliHostRunner.StdoutText(result);
		stdout.Should().Contain("Register-ArgumentCompleter -Native -CommandName 'Nullean.Argh.Tests.CliHost'");
		stdout.Should().Contain("__complete powershell");
		stdout.Should().NotContain("{0}");
		stdout.Where(c => c > 0x7E).Should().BeEmpty("Windows PowerShell 5.1 reads profiles in the ANSI code page");
	}

	[Test]
	public void Complete_bash_root_emits_command_names()
	{
		var result = CliHostRunner.Run("__complete", "bash", "--");
		result.ExitCode.Should().Be(0);
		var stdout = CliHostRunner.StdoutText(result);
		stdout.Should().Contain("hello");
		stdout.Should().Contain("storage");
	}

	[Test]
	public void Complete_bash_after_storage_namespace_emits_subcommands()
	{
		var result = CliHostRunner.Run("__complete", "bash", "--", "storage", "");
		result.ExitCode.Should().Be(0);
		var stdout = CliHostRunner.StdoutText(result);
		stdout.Should().Contain("blob");
		stdout.Should().Contain("list");
	}

	[Test]
	[Arguments("powershell")]
	[Arguments("pwsh")]
	public void Complete_accepts_both_powershell_names(string shell)
	{
		var result = CliHostRunner.Run("__complete", shell, "--", "storage", "");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Should().Be("blob\nlist\n");
	}

	[Test]
	public void Partial_word_matches_ignoring_case()
	{
		Suggestions("STO").Should().Equal("storage");
		Suggestions("hello", "--NA").Should().Equal("--name");
		Suggestions("union-shape", "--CIRCLE-R").Should().Equal("--circle-radius");
	}

	[Test]
	public void Complete_unknown_shell_exits_nonzero()
	{
		var result = CliHostRunner.Run("__complete", "tcsh", "--");
		result.ExitCode.Should().Be(2);
	}

	private static string[] Suggestions(params string[] words) =>
		CliHostRunner.StdoutText(CliHostRunner.Run(["__complete", "bash", "--", .. words])).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();

	[Test]
	public void Hidden_commands_and_namespaces_are_not_suggested_but_visible_ones_are()
	{
		var root = Suggestions("");
		root.Should().Contain("visible-cmd").And.Contain("storage").And.Contain("schema-hidden-param");
		root.Should().NotContain("hidden-cmd").And.NotContain("schema-hidden-ns").And.NotContain("schema-hidden-schema-ns");
	}

	[Test]
	public void Hidden_flag_is_not_suggested_but_visible_ones_are()
	{
		var flags = Suggestions("schema-hidden-param", "--");
		flags.Should().Contain("--name").And.NotContain("--internal-id");
	}

	[Test]
	public void Hidden_flag_value_completes_once_the_flag_is_typed() => Suggestions("schema-hidden-param", "--tint", "").Should().Equal("blue", "red");

	[Test]
	public void Enum_flag_value_uses_cli_names() => Suggestions("enum-value-cmd", "--palette", "").Should().Equal("fire-red", "green", "ocean-blue");

	[Test]
	public void Enum_flag_value_is_filtered_by_the_typed_text() => Suggestions("enum-value-cmd", "--palette", "f").Should().Equal("fire-red");

	[Test]
	public void Enum_flag_value_completes_after_a_short_option() => Suggestions("enum-cmd", "-c", "").Should().Equal("blue", "red");

	[Test]
	public void Long_flag_matches_ignoring_case_and_short_option_does_not()
	{
		Suggestions("enum-value-cmd", "--PALETTE", "g").Should().Equal("green");
		Suggestions("enum-cmd", "-C", "").Should().BeEmpty();
	}

	[Test]
	public void Inline_flag_value_keeps_the_flag()
	{
		Suggestions("enum-value-cmd", "--palette=o").Should().Equal("--palette=ocean-blue");
		Suggestions("enum-cmd", "-c=").Should().Equal("-c=blue", "-c=red");
	}

	[Test]
	public void Inline_flag_value_split_at_the_equals_sign_by_bash_completes()
	{
		Suggestions("enum-value-cmd", "--palette", "=").Should().Equal("fire-red", "green", "ocean-blue");
		Suggestions("enum-value-cmd", "--palette", "=", "g").Should().Equal("green");
	}

	[Test]
	[Arguments("--severity")]
	[Arguments("hello --severity")]
	[Arguments("storage --severity")]
	[Arguments("storage blob upload --severity")]
	public void Global_enum_flag_value_completes_in_any_scope(string words) =>
		Suggestions([.. words.Split(' '), ""]).Should().Equal("information", "trace", "warning");

	[Test]
	public void Enum_collection_flag_value_completes_each_time() => Suggestions("color-set", "--colors", "red", "--colors", "").Should().Equal("blue", "red");

	[Test]
	public void Allowed_values_complete_as_typed()
	{
		Suggestions("validate-allowed", "--env", "").Should().Equal("dev", "prod", "staging");
		Suggestions("schema-quoted-values", "--quote", "").Should().Equal(@"C:\temp\", "it's", "plain", "say \"hi\"");
	}

	[Test]
	public void Allowed_values_on_an_enum_narrow_its_members() => Suggestions("schema-quoted-values", "--tone", "").Should().Equal("fire-red", "green");

	[Test]
	public void Open_ended_flag_value_suggests_nothing() => Suggestions("hello", "--name", "").Should().BeEmpty();

	[Test]
	public void Flag_after_an_enum_flag_suggests_flags() => Suggestions("hello", "--severity", "--n").Should().Equal("--name");

	[Test]
	[Arguments("hello")]
	[Arguments("storage")]
	public void Command_and_namespace_flags_include_help(string word) => Suggestions(word, "-").Should().Contain("--help").And.Contain("-h");

	[Test]
	public void Hidden_command_still_runs()
	{
		var result = CliHostRunner.Run("hidden-cmd");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("hidden");
	}

	[Test]
	public void Hidden_flag_is_absent_from_help_but_still_parses()
	{
		var help = CliHostRunner.Run(new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, "schema-hidden-param", "--help");
		help.ExitCode.Should().Be(0);
		var text = CliHostRunner.StdoutText(help);
		text.Should().Contain("--name").And.NotContain("internal-id");

		var run = CliHostRunner.Run("schema-hidden-param", "--name", "x", "--internal-id", "y");
		run.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(run).Trim().Should().Be("name:x");
	}
}
