using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;
using ProcNet;

namespace Nullean.Argh.IntegrationTests.Commands;

/// <summary>Subprocess tests against <c>Nullean.Argh.Tests.AliasHost</c> (#164): hidden aliases and visible shortcuts.</summary>
public class AliasTests
{
	private const string App = "Nullean.Argh.Tests.AliasHost";

	private static void ShouldRun(ProcessCaptureResult result, string stdout, string? stderrContains = null)
	{
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be(stdout);
		if (stderrContains is null)
			CliHostRunner.StderrText(result).Should().BeEmpty();
		else
			CliHostRunner.StderrText(result).Should().Contain(stderrContains);
	}

	[Test]
	public void Alias_in_another_namespace_runs_the_command_and_names_the_new_one_on_stderr() =>
		ShouldRun(
			CliHostRunner.RunAliasHost("changelog", "gh-release", "--tag", "v1"),
			"marker:adhoc tag=v1",
			$"warning: '{App} changelog gh-release' is deprecated; use '{App} release adhoc' instead."
		);

	[Test]
	public void Alias_with_a_sibling_name_resolves_without_notice_when_notice_is_off() =>
		ShouldRun(CliHostRunner.RunAliasHost("release", "legacy-adhoc"), "marker:adhoc tag=null");

	[Test]
	public void Single_segment_alias_is_a_sibling_in_the_command_namespace() =>
		ShouldRun(CliHostRunner.RunAliasHost("state"), "marker:status", $"'{App} state' is deprecated; use '{App} status'");

	[Test]
	public void Namespace_alias_keeps_the_rest_of_the_path() =>
		ShouldRun(
			CliHostRunner.RunAliasHost("old-release", "adhoc", "--tag", "x"),
			"marker:adhoc tag=x",
			$"'{App} old-release' is deprecated; use '{App} release'"
		);

	[Test]
	public void MapAlias_can_point_at_a_renamed_command() => ShouldRun(CliHostRunner.RunAliasHost("changelog", "upload", "docs"), "marker:upload type=docs");

	[Test]
	public void Rewrite_receives_the_old_arguments_and_returns_the_new_ones() =>
		ShouldRun(CliHostRunner.RunAliasHost("changelog", "push", "--kind", "docs"), "marker:upload type=docs");

	[Test]
	public void Alias_help_is_the_help_of_the_target()
	{
		var result = CliHostRunner.RunAliasHost("changelog", "gh-release", "--help");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Should().Contain("Releases outside the normal flow.");
	}

	[Test]
	public void Shortcut_runs_the_command_silently() => ShouldRun(CliHostRunner.RunAliasHost("release", "ls"), "marker:release-list");

	[Test]
	public void Shortcut_with_a_path_from_the_root_runs_the_command() => ShouldRun(CliHostRunner.RunAliasHost("releases", "all"), "marker:release-list");

	[Test]
	public void Command_name_aliases_are_shortcuts() => ShouldRun(CliHostRunner.RunAliasHost("st"), "marker:status");

	[Test]
	public void Namespace_shortcut_runs_a_command_in_the_namespace() => ShouldRun(CliHostRunner.RunAliasHost("rel", "list"), "marker:release-list");

	[Test]
	public void Command_shortcut_from_MapShortcut_runs_the_command() => ShouldRun(CliHostRunner.RunAliasHost("ship", "--tag", "v2"), "marker:adhoc tag=v2");

	[Test]
	public void Shortcuts_are_listed_in_root_help_and_aliases_are_not()
	{
		var help = CliHostRunner.StdoutText(CliHostRunner.RunAliasHost("--help"));
		help.Should().Contain("rel").And.Contain("Shortcut for 'release'.");
		help.Should().Contain("ship").And.Contain("Shortcut for 'release adhoc'.");
		help.Should().Contain("st ").And.Contain("Shortcut for 'status'.");
		help.Should().NotContain("old-release").And.NotContain("state").And.NotContain("gh-release").And.NotContain("legacy-adhoc");
	}

	[Test]
	public void Shortcuts_are_listed_in_namespace_help()
	{
		var help = CliHostRunner.StdoutText(CliHostRunner.RunAliasHost("release", "--help"));
		help.Should().Contain("release ls").And.Contain("Shortcut for 'release list'.");
		help.Should().NotContain("legacy-adhoc").And.NotContain("gh-release");
	}

	[Test]
	public void Completions_offer_shortcuts_but_not_aliases()
	{
		var root = CliHostRunner.StdoutText(CliHostRunner.RunAliasHost("__complete", "bash", "--", ""));
		root.Should().Contain("rel").And.Contain("ship").And.Contain("st");
		root.Should().NotContain("old-release").And.NotContain("state");

		var inNamespace = CliHostRunner.StdoutText(CliHostRunner.RunAliasHost("__complete", "bash", "--", "rel", ""));
		inNamespace.Should().Contain("adhoc").And.Contain("list");
	}

	[Test]
	public void Completions_offer_flag_values_behind_a_shortcut() =>
		CliHostRunner.StdoutText(CliHostRunner.RunAliasHost("__complete", "bash", "--", "ship", "--channel", "")).Should().Be("preview\nstable\n");

	[Test]
	public void Aliases_do_not_appear_in_the_schema()
	{
		var schema = CliHostRunner.StdoutText(CliHostRunner.RunAliasHost("__schema"));
		schema.Should().NotContain("gh-release").And.NotContain("old-release").And.NotContain("legacy-adhoc");
	}

	[Test]
	public void Unknown_command_still_errors()
	{
		var result = CliHostRunner.RunAliasHost("changelog", "nope");
		result.ExitCode.Should().Be(2);
	}
}
