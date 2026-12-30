using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Help;

public class EnumHelpTests
{
	private static string TrimLines(string s) => string.Join("\n", s.Split('\n').Select(l => l.TrimEnd()));

	[Test]
	public void Enum_cmd_help_matches_expected_text()
	{
		var result = CliHostRunner.Run(new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, "enum-cmd", "--help");
		result.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(result));
		var expected = ($"""
			Usage: {CliHostPaths.CliHostAssemblyName} enum-cmd --colour <enum> --name <string>

			   Enum and short options.

			Global options:
			  -h, --help           Show help.
			  -v, --verbose
			  --severity <enum>    Enum default for global-flag parsing regression. [default: information]
			                       One of: <trace|information|warning>
			  -m, --mode <string>  Test-only global mode label (non-bool global short-option coverage). [default: ]

			Options:
			  -c, --colour <enum>  [required] Pick a color.
			                       One of: <red|blue> (red: The color red.; blue: The color blue.)
			  -n, --name <string>  [required] Display name
			""").ReplaceLineEndings("\n").TrimEnd('\r', '\n') + "\n";
		TrimLines(text).Should().Be(TrimLines(expected));
	}

	[Test]
	public void ReadOnlySet_of_enum_lists_allowed_members_in_help()
	{
		var result = CliHostRunner.Run(new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, "color-set", "--help");
		result.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(result));
		text.Should().Contain("Combination of: <red|blue>");
	}
}
