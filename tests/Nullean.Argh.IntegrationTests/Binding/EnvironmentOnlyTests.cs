using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

/// <summary><c>[Env("NAME", Only = true)]</c>: an option without a flag, whose errors never show its value.</summary>
public class EnvironmentOnlyTests
{
	/// <summary>Runs the host with <paramref name="variables"/> as <c>NAME=value</c> pairs, prefixed with <c>ENVHOST_</c>.</summary>
	private static (int ExitCode, string Out, string Error) Run(string variables, params string[] args)
	{
		var environment = variables
			.Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Select(static v => v.Split('='))
			.ToDictionary(static v => "ENVHOST_" + v[0], static v => v[1]);
		var result = CliHostRunner.RunEnvironmentHost(environment, args);
		return (result.ExitCode ?? -1, CliHostRunner.StdoutText(result).Trim(), CliHostRunner.StderrText(result));
	}

	[Test]
	[Arguments("KEY=k PASSWORD=p", "migrate --server s", "server=s password=p")]
	[Arguments("KEY=k PASSWORD=p", "optional", "password=p")]
	[Arguments("KEY=k", "optional", "password=")]
	[Arguments("KEY=k PASSWORD=p", "lambda", "password=p")]
	[Arguments("KEY=k TOKEN=t", "dto --user u", "token=t user=u")]
	[Arguments("KEY=k TOKEN=t", "parse", "token=t user=u")]
	[Arguments("KEY=k", "parse", "not parsed")]
	[Arguments("KEY=k SECRET=s", "", "root=s")]
	[Arguments("KEY=k", "ns show", "key=k wait=5 verbose=False")]
	[Arguments("KEY=k WAIT=9", "--verbose ns show", "key=k wait=9 verbose=True")]
	[Arguments("KEY=k PORT=7 LEVEL=high ON=yes CODE=abc", "typed", "port=7 level=High on=True code=abc")]
	[Arguments("KEY=k PORT=7 ON=off", "typed", "port=7 level= on=False code=")]
	public void Binds_from_the_variable(string variables, string args, string expected)
	{
		var result = Run(variables, args.Split(' ', StringSplitOptions.RemoveEmptyEntries));

		result.Error.Should().Be(expected == "not parsed" ? "Error: missing required environment variable ENVHOST_TOKEN.\n" : "");
		result.Out.Should().Be(expected);
		result.ExitCode.Should().Be(0);
	}

	[Test]
	[Arguments("KEY=k", "migrate --server s", "missing required environment variable ENVHOST_PASSWORD.")]
	[Arguments("KEY=k PASSWORD=", "migrate --server s", "missing required environment variable ENVHOST_PASSWORD.")]
	[Arguments("KEY=k", "dto", "missing required environment variable ENVHOST_TOKEN.")]
	[Arguments("", "ns show", "missing required environment variable ENVHOST_KEY.")]
	[Arguments("KEY=k PORT=hunter2", "typed", "invalid int in environment variable ENVHOST_PORT.")]
	[Arguments("KEY=k PORT=7 LEVEL=hunter2", "typed", "invalid value in environment variable ENVHOST_LEVEL.")]
	[Arguments("KEY=k PORT=700", "typed", "ENVHOST_PORT: value must be between 1 and 100.")]
	[Arguments("KEY=k PORT=7 CODE=hunter2", "typed", "ENVHOST_CODE: value must be at most 4 characters.")]
	[Arguments("KEY=k WAIT=99", "ns show", "ENVHOST_WAIT: value must be between 1 and 60.")]
	[Arguments("KEY=k TOKEN=expired", "dto", "ENVHOST_TOKEN: must not be expired.")]
	public void Errors_name_the_variable_but_not_its_value(string variables, string args, string error)
	{
		var result = Run(variables, args.Split(' '));

		result.ExitCode.Should().Be(2);
		result.Error.Should().StartWith($"Error: {error}\n").And.Contain("--help' for usage.").And.NotContain("hunter2");
	}

	[Test]
	[Arguments("migrate --server s --db-password hunter2", "--db-password", "PASSWORD")]
	[Arguments("migrate --server s --db-password=hunter2", "--db-password", "PASSWORD")]
	[Arguments("dto --token hunter2", "--token", "TOKEN")]
	[Arguments("ns show --WAIT hunter2", "--wait", "WAIT")]
	[Arguments("ns show --key hunter2", "--key", "KEY")]
	[Arguments("ns --wait hunter2 show", "--wait", "WAIT")]
	[Arguments("--key hunter2 ns show", "--key", "KEY")]
	public void The_flag_is_unknown_and_the_error_names_the_variable(string args, string flag, string variable)
	{
		var result = Run("KEY=k PASSWORD=p TOKEN=t", args.Split(' '));

		result.ExitCode.Should().Be(2);
		result
			.Error
			.Should()
			.StartWith($"Error: unknown option '{flag}'. Set the environment variable ENVHOST_{variable} instead.\n")
			.And
			.NotContain("hunter2");
	}

	[Test]
	public void Help_lists_the_variables_apart_from_the_options()
	{
		var help = Run("", "migrate", "--help").Out;

		help
			.Should()
			.Contain("migrate --server <string>\n")
			.And
			.NotContainAny("--db-password", "--key")
			.And
			.EndWith(
				"""
			Options:
			  --server <string>  [required] The database server.

			Environment variables:
			  ENVHOST_KEY       [required] The API key.
			  ENVHOST_PASSWORD  [required] The database password.
			""".ReplaceLineEndings(
					"\n"
				)
			);
		Run("", "ns", "show", "--help").Out.Should().Contain("ENVHOST_WAIT  Seconds to wait. [range: 1-60]");
		Run("", "--help")
			.Out
			.Should()
			.Contain(
				"""
			Environment variables:
			  ENVHOST_KEY     [required] The API key.
			  ENVHOST_SECRET  The default command's secret.

			Namespaces:
			""".ReplaceLineEndings(
					"\n"
				)
			);
	}

	[Test]
	public void Completion_leaves_them_out()
	{
		var result = Run("", "__complete", "bash", "--", "migrate", "--");

		result.Out.Split('\n').Should().Contain("--server").And.NotContain("--db-password").And.NotContain("--key");
	}

	[Test]
	public void Schema_lists_each_variable_once_and_no_parameter()
	{
		var json = Run("", "__schema").Out;
		using var document = JsonDocument.Parse(json);
		var variables = document
			.RootElement
			.GetProperty("environment")
			.GetProperty("variables")
			.EnumerateArray()
			.ToDictionary(static v => v.GetProperty("name").GetString()!, static v => v.TryGetProperty("required", out var required) && required.GetBoolean());

		variables.Should().Contain("ENVHOST_KEY", true).And.Contain("ENVHOST_TOKEN", true).And.Contain("ENVHOST_WAIT", false);
		variables.Should().Contain("ENVHOST_PASSWORD", false, "one of the commands that read it doesn't require it");
		json.Should().NotContain("\"db-password\"").And.NotContain("\"token\"").And.NotContain("\"key\"");
		document
			.RootElement
			.GetProperty("environment")
			.GetProperty("variables")
			.EnumerateArray()
			.Single(static v => v.GetProperty("name").GetString() == "ENVHOST_WAIT")
			.TryGetProperty("defaultValue", out _)
			.Should()
			.BeFalse("a default may be a secret too");
	}

	[Test]
	public void Schema_has_the_documented_variables_and_files()
	{
		using var document = JsonDocument.Parse(Run("", "__schema").Out);
		var environment = document.RootElement.GetProperty("environment");
		var variables = environment.GetProperty("variables").EnumerateArray().ToLookup(static v => v.GetProperty("name").GetString()!);
		variables["ENVHOST_KEY"].Should().ContainSingle().Which.GetProperty("description").GetString().Should().Be("Signs requests");
		variables["ENVHOST_REGION"].Should().ContainSingle().Which.GetProperty("defaultValue").GetString().Should().Be("eu");

		var file = environment.GetProperty("configFiles").EnumerateArray().Should().ContainSingle().Subject;
		file.GetProperty("path").GetString().Should().Be("~/.envhost.json");
		file.GetProperty("required").GetBoolean().Should().BeTrue();
	}
}
