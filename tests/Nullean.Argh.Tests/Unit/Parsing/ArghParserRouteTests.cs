using AwesomeAssertions;
using Nullean.Argh.Runtime;

namespace Nullean.Argh.Tests.Unit.Parsing;

[NotInParallel]
public class ArghParserRouteTests
{
	[Test]
	public void Route_resolves_flat_command_and_remaining_arguments()
	{
		var r = ArghParser.Route(["hello", "--name", "x"]);
		r.Should().NotBeNull();
		r.Value.CommandPath.Should().Be("hello");
		r.Value.RemainingArgs.Should().Equal("--name", "x");
	}

	[Test]
	public void Route_resolves_group_command_and_remaining_arguments()
	{
		var r = ArghParser.Route(["storage", "list", "--verbose"]);
		r.Should().NotBeNull();
		r.Value.CommandPath.Should().Be("storage/list");
		r.Value.RemainingArgs.Should().Equal("--verbose");
	}

	[Test]
	public void Route_resolves_nested_group_command_path()
	{
		var r = ArghParser.Route(["storage", "blob", "upload"]);
		r.Should().NotBeNull();
		r.Value.CommandPath.Should().Be("storage/blob/upload");
		r.Value.RemainingArgs.Should().BeEmpty();
	}

	[Test]
	[Arguments("old-nin-hello --name x", "nin-hello", "--name x")]
	[Arguments("blobs upload --verbose", "storage/blob/upload", "--verbose")]
	public void Route_follows_aliases_without_their_notice(string args, string path, string remaining)
	{
		var err = new StringWriter();
		var previous = Console.Error;
		Console.SetError(err);
		RouteMatch? r;
		try
		{
			r = ArghParser.Route(args.Split(' '));
		}
		finally
		{
			Console.SetError(previous);
		}

		r.Should().NotBeNull();
		r.Value.CommandPath.Should().Be(path);
		r.Value.RemainingArgs.Should().Equal(remaining.Split(' '));
		err.ToString().Should().BeEmpty();
	}

	[Test]
	public void Route_returns_null_for_root_help() => ArghParser.Route(["--help"]).Should().BeNull();
}
