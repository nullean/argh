using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Commands;

/// <summary>Subprocess tests against <c>Nullean.Argh.Tests.HostedHost</c>: options injected by the generic host.</summary>
public class HostedOptionsTests
{
	[Test]
	[Arguments("--config x show", "audit:x", "constructor:x parameter:x service:x")]
	[Arguments("show --config x", "audit:x", "constructor:x parameter:x service:x")]
	[Arguments("show", "audit:default", "constructor:default parameter:default service:default")]
	[Arguments("--config x storage --zone z list", "audit:x", "constructor:x/z service:x")]
	[Arguments("storage list --config x --zone z", "audit:x", "constructor:x/z service:x")]
	public void Constructors_get_the_options_from_the_command_line(string args, string middleware, string handler)
	{
		var result = CliHostRunner.RunHostedHost(args.Split(' '));
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		CliHostRunner
			.StdoutText(result)
			.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
			.Should()
			.Equal(middleware, handler);
	}
}
