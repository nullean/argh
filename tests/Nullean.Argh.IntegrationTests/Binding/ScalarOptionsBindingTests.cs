using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

/// <summary>
/// TimeSpan, DateTime, DateTimeOffset, DateOnly, TimeOnly, Uri, FileInfo and DirectoryInfo members,
/// plain and nullable, on an [AsParameters] DTO (<c>as-params-scalars</c>) and on namespace options (<c>scalars-ns</c>).
/// </summary>
public class ScalarOptionsBindingTests
{
	private static readonly string[] PlainArgs =
	[
		"--span",
		"5m",
		"--stamp",
		"2024-06-15T14:30:00Z",
		"--offset",
		"2024-06-15T14:30:00+10:00",
		"--day",
		"2024-06-15",
		"--clock",
		"14:30",
		"--link",
		"https://example.com/a",
		"--doc",
		"notes.txt",
		"--folder",
		"out"
	];

	private static readonly string[] NullableArgs =
	[
		"--span-opt",
		"01:30:00",
		"--stamp-opt",
		"2024-01-02T03:04:05Z",
		"--offset-opt",
		"2024-01-02T03:04:05-05:00",
		"--day-opt",
		"2024-07-01",
		"--clock-opt",
		"17:45:05",
		"--link-opt",
		"https://example.org/b",
		"--doc-opt",
		"extra.json",
		"--folder-opt",
		"cache"
	];

	private static readonly string[] PlainOutput =
	[
		"span=300",
		"stamp=2024-06-15T14:30:00.0000000Z",
		"offset=2024-06-15T14:30:00.0000000+10:00",
		"day=2024-06-15",
		"clock=14:30:00",
		"link=https://example.com/a",
		"doc=notes.txt",
		"folder=out"
	];

	private static readonly string[] NullableOutput =
	[
		"span-opt=5400",
		"stamp-opt=2024-01-02T03:04:05.0000000Z",
		"offset-opt=2024-01-02T03:04:05.0000000-05:00",
		"day-opt=2024-07-01",
		"clock-opt=17:45:05",
		"link-opt=https://example.org/b",
		"doc-opt=extra.json",
		"folder-opt=cache"
	];

	private static readonly string[] NullableOmittedOutput =
	[
		"span-opt=none",
		"stamp-opt=none",
		"offset-opt=none",
		"day-opt=none",
		"clock-opt=none",
		"link-opt=none",
		"doc-opt=none",
		"folder-opt=none"
	];

	[Test]
	public void AsParams_plain_scalars_bind_and_omitted_nullables_are_null()
	{
		var result = CliHostRunner.Run(["as-params-scalars", .. PlainArgs]);
		result.ExitCode.Should().Be(0);
		Lines(result).Should().BeEquivalentTo([.. PlainOutput, .. NullableOmittedOutput]);
	}

	[Test]
	public void AsParams_nullable_scalars_bind_when_given()
	{
		var result = CliHostRunner.Run(["as-params-scalars", .. PlainArgs, .. NullableArgs]);
		result.ExitCode.Should().Be(0);
		Lines(result).Should().BeEquivalentTo([.. PlainOutput, .. NullableOutput]);
	}

	[Test]
	[MethodDataSource(nameof(InvalidValues))]
	public void AsParams_invalid_scalar_exits_2(string flag, string value, string typeName)
	{
		var result = CliHostRunner.Run(["as-params-scalars", .. PlainArgs, flag, value]);
		result.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(result)).Should().Contain($"Error: invalid {typeName} for {flag}: '{value}'.");
	}

	[Test]
	public void NamespaceOptions_plain_scalars_bind_and_omitted_nullables_are_null()
	{
		var result = CliHostRunner.Run(["scalars-ns", .. PlainArgs, "show"]);
		result.ExitCode.Should().Be(0);
		Lines(result).Should().BeEquivalentTo([.. PlainOutput, .. NullableOmittedOutput]);
	}

	[Test]
	public void NamespaceOptions_nullable_scalars_bind_before_the_command()
	{
		var result = CliHostRunner.Run(["scalars-ns", .. PlainArgs, .. NullableArgs, "show"]);
		result.ExitCode.Should().Be(0);
		Lines(result).Should().BeEquivalentTo([.. PlainOutput, .. NullableOutput]);
	}

	[Test]
	public void NamespaceOptions_nullable_scalars_bind_after_the_command()
	{
		var result = CliHostRunner.Run(["scalars-ns", .. PlainArgs, "show", .. NullableArgs]);
		result.ExitCode.Should().Be(0);
		Lines(result).Should().BeEquivalentTo([.. PlainOutput, .. NullableOutput]);
	}

	[Test]
	[MethodDataSource(nameof(InvalidValues))]
	public void NamespaceOptions_invalid_scalar_before_the_command_exits_2(string flag, string value, string typeName)
	{
		var result = CliHostRunner.Run(["scalars-ns", .. PlainArgs, flag, value, "show"]);
		result.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(result)).Should().Contain($"Error: invalid {typeName} for {flag}: '{value}'.");
	}

	public static IEnumerable<(string Flag, string Value, string TypeName)> InvalidValues() =>
		[
			("--span", "nope", "TimeSpan"),
			("--span-opt", "nope", "TimeSpan"),
			("--stamp", "nope", "DateTime"),
			("--stamp-opt", "nope", "DateTime"),
			("--offset", "nope", "DateTimeOffset"),
			("--offset-opt", "nope", "DateTimeOffset"),
			("--day", "nope", "DateOnly"),
			("--day-opt", "nope", "DateOnly"),
			("--clock", "25:00", "TimeOnly"),
			("--clock-opt", "25:00", "TimeOnly"),
			("--link", "http://[", "URI"),
			("--link-opt", "http://[", "URI"),
		];

	private static string[] Lines(ProcNet.ProcessCaptureResult result) => CliHostRunner.StdoutText(result).Split('\n', StringSplitOptions.RemoveEmptyEntries);
}
