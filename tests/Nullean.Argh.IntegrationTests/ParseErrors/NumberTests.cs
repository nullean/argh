using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.ParseErrors;

/// <summary>Numeric defaults with their exact type, and <c>[Range]</c> bounds at a type's own limits, which mean "no limit".</summary>
public class NumberTests
{
	private static readonly Dictionary<string, string> NoColor = new(StringComparer.Ordinal) { ["NO_COLOR"] = "1" };

	[Test]
	public void Defaults_bind_exactly_and_a_null_enum_stays_null()
	{
		var r = CliHostRunner.Run(NoColor, "numbers", "defaults");

		r.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(r).Should().Contain("numbers:1.50|0.5|5|NaN|||3|3|-1.5|0.25|");
	}

	[Test]
	[Arguments("--money <decimal>", "[default: 1.50]")]
	[Arguments("--factor <float>", "[default: 0.5]")]
	[Arguments("--count <long>", "[default: 5]")]
	[Arguments("--missing <double>", "[default: NaN]")]
	[Arguments("--access <enum>", "[default: 3]")]
	[Arguments("--offset <double>", "[default: -1.5]")]
	[Arguments("--fee <decimal>", "[default: 0.25]")]
	public void Help_shows_the_plain_number(string flag, string expected) => HelpLine("defaults", flag).Should().Contain(expected);

	[Test]
	[Arguments("--unset")]
	[Arguments("--level")]
	public void Help_leaves_out_a_null_default(string flag) => HelpLine("defaults", flag).Should().NotContain("[default");

	[Test]
	[Arguments("--at-least", "[min: 1]")]
	[Arguments("--at-most", "[max: 100]")]
	public void Help_shows_only_the_bound_that_limits(string flag, string expected)
	{
		var line = HelpLine("limits", flag);
		line.Should().Contain(expected);
		line.Should().NotContain("[range:");
	}

	[Test]
	public void Help_shows_nothing_for_an_unbounded_range() => HelpLine("limits", "--any").Should().NotContain("[");

	[Test]
	[Arguments("limits", "--at-least", "0", "value must be at least 1.")]
	[Arguments("limits", "--at-most", "100.5", "value must be at most 100.")]
	[Arguments("limits", "--exact", "0.31", "value must be between 0.1 and 0.3.")]
	[Arguments("limits", "--text", "0.99", "value must be between 1 and 2.5.")]
	[Arguments("limits", "--allowed", "2", "value must be one of: NaN, 1.5.")]
	[Arguments("limits", "--level", "low", "value must be one of: ")]
	[Arguments("limits", "--shards", "11", "value must be between 1 and 10.")]
	[Arguments("defaults", "--lucky", "13", "value must not be: 13.")]
	public void Values_out_of_range_are_rejected(string command, string flag, string value, string message)
	{
		var r = CliHostRunner.Run(NoColor, "numbers", command, flag, value);

		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain($"Error: {flag}: {message}");
	}

	[Test]
	[Arguments("--at-least", "9223372036854775807")]
	[Arguments("--at-most", "-1e300")]
	[Arguments("--any", "-2147483648")]
	[Arguments("--exact", "0.1")]
	[Arguments("--exact", "0.3")]
	[Arguments("--text", "2.5")]
	[Arguments("--allowed", "NaN")]
	[Arguments("--level", "high")]
	public void Values_in_range_are_accepted(string flag, string value)
	{
		var r = CliHostRunner.Run(NoColor, "numbers", "limits", flag, value);

		r.ExitCode.Should().Be(0, CliHostRunner.StderrText(r));
		CliHostRunner.StdoutText(r).Should().Contain("limits:ok");
	}

	[Test]
	public void Options_members_are_checked_when_given_before_the_command()
	{
		var r = CliHostRunner.Run(NoColor, "numbers", "--shards", "0", "limits");

		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --shards: value must be between 1 and 10.");
	}

	[Test]
	public void Schema_carries_only_the_bounds_and_defaults_that_apply()
	{
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(CliHostRunner.Run("__schema")));
		var commands = doc
			.RootElement
			.GetProperty("namespaces")
			.EnumerateArray()
			.Single(n => n.GetProperty("segment").GetString() == "numbers")
			.GetProperty("commands");

		JsonElement parameter(string command, string name) =>
			commands
				.EnumerateArray()
				.Single(c => c.GetProperty("name").GetString() == command)
				.GetProperty("parameters")
				.EnumerateArray()
				.Single(p => p.GetProperty("name").GetString() == name);

		var atLeast = parameter("limits", "at-least").GetProperty("validations")[0];
		atLeast.GetProperty("min").GetString().Should().Be("1");
		atLeast.TryGetProperty("max", out _).Should().BeFalse();
		parameter("limits", "any").TryGetProperty("validations", out _).Should().BeFalse();
		parameter("defaults", "money").GetProperty("defaultValue").GetString().Should().Be("1.50");
		parameter("defaults", "unset").TryGetProperty("defaultValue", out _).Should().BeFalse();
	}

	private static string HelpLine(string command, string flag) =>
		ConsoleOutput
			.Normalize(CliHostRunner.StdoutText(CliHostRunner.Run(NoColor, "numbers", command, "--help")))
			.Split('\n')
			.Single(l => l.TrimStart().StartsWith(flag + " ", StringComparison.Ordinal));
}
