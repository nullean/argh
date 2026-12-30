using AwesomeAssertions;

namespace Nullean.Argh.Tests.Unit.Runtime;

/// <summary>What <c>AddArgh</c> hides the host's startup logs for.</summary>
public class IntrinsicCommandTests
{
	[Test]
	[Arguments("--help", true)]
	[Arguments("--version", true)]
	[Arguments("--verbose --version", true)]
	[Arguments("hello --help", true)]
	[Arguments("hello --name --help", true)]
	[Arguments("storage -h", true)]
	[Arguments("__schema", true)]
	[Arguments("hello --name x", false)]
	[Arguments("hello --name --version", false)]
	[Arguments("storage list --version", false)]
	[Arguments("hello -- --version", false)]
	[Arguments("hello -- --help", false)]
	public void Help_and_version_count_only_as_flags(string args, bool expected) => ArghApp.IsIntrinsicCommand(args.Split(' ')).Should().Be(expected);

	[Test]
	[Arguments("nin-hello --name x")]
	[Arguments("old-nin-hello --name x")]
	public void An_alias_of_an_intrinsic_command_is_intrinsic(string args) => ArghApp.IsIntrinsicCommand(args.Split(' ')).Should().BeTrue();
}
