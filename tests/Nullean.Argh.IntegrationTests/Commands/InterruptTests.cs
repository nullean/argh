using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;
using ProcNet;

namespace Nullean.Argh.IntegrationTests.Commands;

/// <summary>Subprocess tests against hosts that press Ctrl+C on themselves.</summary>
public class InterruptTests
{
	[Test]
	public void Ctrl_C_ends_a_command_with_130_and_no_stack_trace() => ShouldEnd(CliHostRunner.RunInterruptHost("wait"), 130, "");

	[Test]
	public void Ctrl_C_ends_a_hosted_command_with_130_and_no_stack_trace() => ShouldEnd(CliHostRunner.RunHostedHost("wait"), 130, "");

	[Test]
	public void Ctrl_C_works_in_a_second_run() => ShouldEnd(CliHostRunner.RunInterruptHost("done", "wait"), 130, "");

	[Test]
	public void A_command_that_finishes_after_Ctrl_C_keeps_its_exit_code() => ShouldEnd(CliHostRunner.RunInterruptHost("ignore"), 3, "");

	[Test]
	public void A_cancellation_without_Ctrl_C_is_an_error() =>
		ShouldEnd(CliHostRunner.RunInterruptHost("timeout"), 1, "System.Threading.Tasks.TaskCanceledException: timed out");

	private static void ShouldEnd(ProcessCaptureResult result, int exitCode, string stderr)
	{
		var text = CliHostRunner.StderrText(result);
		result.ExitCode.Should().Be(exitCode, text);
		if (stderr.Length == 0)
			text.Should().BeEmpty();
		else
			text.Should().StartWith(stderr);
	}
}
