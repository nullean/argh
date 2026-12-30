using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Commands;

public class GroupedCommandOutputTests
{
	[Test]
	public void Storage_list_prints_marker()
	{
		var result = CliHostRunner.Run("storage", "list");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("storage-list");
	}

	[Test]
	public void Storage_blob_upload_prints_marker()
	{
		var result = CliHostRunner.Run("storage", "blob", "upload");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("blob-upload");
	}

	// Arguments reach the process as UTF-16 on Windows, so routing does not depend on the console code page.
	[Test]
	[Arguments("café", "marker:unicode-cafe")]
	[Arguments("CAFÉ", "marker:unicode-cafe")]
	[Arguments("kafé", "marker:unicode-cafe")]
	[Arguments("日本語", "marker:unicode-nihongo")]
	public void Non_ascii_command_name_routes(string command, string marker)
	{
		var result = CliHostRunner.Run("unicode", command);
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be(marker);
	}
}
