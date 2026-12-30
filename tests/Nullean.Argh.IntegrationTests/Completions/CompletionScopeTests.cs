using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Completions;

/// <summary>Which flags and names completion offers at each point of a command line. The last word of <c>line</c> is the one being typed.</summary>
public class CompletionScopeTests
{
	private static string[] Suggestions(Func<string[], ProcNet.ProcessCaptureResult> host, string line)
	{
		var result = host(["__complete", "bash", "--", .. line.Split(' ')]);

		result.ExitCode.Should().Be(0);
		CliHostRunner.StderrText(result).Should().BeEmpty();
		return CliHostRunner.StdoutText(result).Split('\n', StringSplitOptions.RemoveEmptyEntries);
	}

	private static string[] InParsingHost(string line) => Suggestions(static args => CliHostRunner.RunParsingHost(null, args), line);

	private static string[] InRootArgumentHost(string line) => Suggestions(CliHostRunner.RunRootArgumentHost, line);

	[Test]
	[Arguments("-")]
	[Arguments("some/path -")]
	[Arguments("--skip-release-mode -")]
	[Arguments("--expected-version 1.0 some/path -")]
	public void The_flags_of_the_root_default_command_are_offered(string line) =>
		InRootArgumentHost(line).Should().Contain(["--expected-version", "-v", "--skip-release-mode", "-r", "--help"]);

	[Test]
	public void The_flags_of_a_namespace_default_command_are_offered() =>
		Suggestions(static args => CliHostRunner.Run(args), "alias-scope --").Should().Contain(["--output", "--force", "--severity", "--help"]);

	[Test]
	[Arguments("some/path ")]
	[Arguments("--skip-release-mode ")]
	public void No_command_is_offered_once_the_default_command_has_started(string line) => InRootArgumentHost(line).Should().BeEmpty();

	[Test]
	[Arguments("-- -")]
	[Arguments("flags -- -")]
	[Arguments("flags -- --output ")]
	[Arguments("flags --verbose -- text -")]
	[Arguments("own run -- -")]
	public void Nothing_is_offered_after_a_double_dash(string line) => InParsingHost(line).Should().BeEmpty();

	[Test]
	[Arguments("--bogus -", "--quiet")]
	[Arguments("--bogus fl", "flags")]
	[Arguments("--bogus flags --v", "--verbose")]
	[Arguments("own --bogus -", "--zone")]
	[Arguments("own --bogus ru", "run")]
	[Arguments("own inner --bogus run --z", "--zone")]
	[Arguments("flags --bogus --v", "--verbose")]
	public void An_unknown_flag_does_not_stop_completion(string line, string expected) => InParsingHost(line).Should().Contain(expected);

	[Test]
	[Arguments("own --zone -", "--zone")]
	[Arguments("--quiet=true fl", "flags")]
	[Arguments("own --zone = utc ru", "run")]
	public void A_flag_and_its_value_are_skipped(string line, string expected) => InParsingHost(line).Should().Contain(expected);

	[Test]
	public void Short_options_that_differ_in_case_are_both_offered() => InParsingHost("letters -").Should().Contain(["-v", "-V"]);
}
