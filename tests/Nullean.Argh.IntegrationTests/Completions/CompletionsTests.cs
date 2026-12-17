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
	public void Complete_unknown_shell_exits_nonzero()
	{
		var result = CliHostRunner.Run("__complete", "pwsh", "--");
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
