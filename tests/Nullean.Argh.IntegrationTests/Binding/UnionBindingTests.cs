using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

public class UnionBindingTests
{
	// ── Flag mode ──────────────────────────────────────────────────────────────

	[Test]
	public void Flag_mode_json_with_pretty()
	{
		var result = CliHostRunner.Run("union-format-flag", "--format", "json", "--json-pretty");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("json:pretty=True:indent=2");
	}

	[Test]
	public void Flag_mode_json_with_indent()
	{
		var result = CliHostRunner.Run("union-format-flag", "--format", "json", "--json-indent", "4");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("json:pretty=False:indent=4");
	}

	[Test]
	public void Flag_mode_table_with_pretty()
	{
		var result = CliHostRunner.Run("union-format-flag", "--format", "table", "--table-pretty");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("table:pretty=True");
	}

	[Test]
	public void Flag_mode_csv_no_props()
	{
		var result = CliHostRunner.Run("union-format-flag", "--format", "csv");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("csv");
	}

	[Test]
	public void Flag_mode_silently_ignores_unused_case_prop_flags()
	{
		// --json-pretty is for json; when --format is table it's silently unused (not an error)
		var result = CliHostRunner.Run("union-format-flag", "--format", "table", "--json-pretty");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("table:pretty=False");
	}

	[Test]
	public void Flag_mode_both_table_and_json_have_pretty_flag_no_collision()
	{
		// table has --table-pretty; json has --json-pretty; no collision
		var tableResult = CliHostRunner.Run("union-format-flag", "--format", "table", "--table-pretty");
		tableResult.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(tableResult).Trim().Should().Be("table:pretty=True");

		var jsonResult = CliHostRunner.Run("union-format-flag", "--format", "json", "--json-pretty");
		jsonResult.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(jsonResult).Trim().Should().Be("json:pretty=True:indent=2");
	}

	[Test]
	public void Flag_mode_invalid_format_exits_nonzero()
	{
		var result = CliHostRunner.Run("union-format-flag", "--format", "xml");
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: invalid value for --format: 'xml'. Expected one of: table, json, csv.");
	}

	[Test]
	public void Flag_mode_missing_selector_reports_missing_flag()
	{
		var result = CliHostRunner.Run("union-format-flag", "--json-pretty");
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: missing required flag --format.");
	}

	[Test]
	public void Flag_mode_unparseable_case_flag_value_exits_nonzero()
	{
		var result = CliHostRunner.Run("union-format-flag", "--format", "json", "--json-indent", "abc");
		result.ExitCode.Should().Be(2);
		var stderr = CliHostRunner.StderrText(result);
		stderr.Should().Contain("Error: invalid value for --json-indent: 'abc'.");
		stderr.Should().Contain("--json-indent <int>");
	}

	// ── Argument mode ──────────────────────────────────────────────────────────

	[Test]
	public void Argument_mode_json_with_pretty()
	{
		var result = CliHostRunner.Run("union-format-arg", "json", "--pretty");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("json:pretty=True:indent=2");
	}

	[Test]
	public void Argument_mode_json_with_indent()
	{
		var result = CliHostRunner.Run("union-format-arg", "json", "--indent", "4");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("json:pretty=False:indent=4");
	}

	[Test]
	public void Argument_mode_table_with_pretty()
	{
		var result = CliHostRunner.Run("union-format-arg", "table", "--pretty");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("table:pretty=True");
	}

	[Test]
	public void Argument_mode_csv_no_props()
	{
		var result = CliHostRunner.Run("union-format-arg", "csv");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("csv");
	}

	[Test]
	public void Argument_mode_invalid_case_exits_nonzero()
	{
		var result = CliHostRunner.Run("union-format-arg", "xml");
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: invalid value for <format>: 'xml'. Expected one of: table, json, csv.");
	}

	[Test]
	public void Argument_mode_unparseable_case_flag_value_exits_nonzero()
	{
		var result = CliHostRunner.Run("union-format-arg", "json", "--indent", "x");
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: invalid value for --indent: 'x'.");
	}
}

public class UnionCasePropertyTypeTests
{
	private static string Out(params string[] args)
	{
		var result = CliHostRunner.Run(args);
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		return CliHostRunner.StdoutText(result).Trim();
	}

	[Test]
	public void Defaults_bind_when_no_case_flags_are_given() =>
		// Fill.None = 5: a non-zero enum default must bind by name, not by its underlying value.
		Out("union-shape", "--shape", "circle").Should().Be("circle:radius=1.5:fill=None");

	[Test]
	public void Float_and_enum_case_flags_bind() =>
		Out("union-shape", "--shape", "circle", "--circle-radius", "2.25", "--circle-fill", "dash").Should().Be("circle:radius=2.25:fill=Dashed");

	[Test]
	public void Decimal_case_flag_binds() => Out("union-shape", "--shape", "rect", "--rect-width", "3.75").Should().Be("rect:width=3.75:rounded=True");

	[Test]
	public void Bool_that_defaults_to_true_switches_off_with_no_prefix() =>
		Out("union-shape", "--shape", "rect", "--no-rect-rounded").Should().Be("rect:width=2.5:rounded=False");

	[Test]
	public void Unknown_enum_value_exits_2()
	{
		var result = CliHostRunner.Run("union-shape", "--shape", "circle", "--circle-fill", "bogus");
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: invalid value for --circle-fill: 'bogus'.");
	}

	[Test]
	public void Unparseable_decimal_exits_2()
	{
		var result = CliHostRunner.Run("union-shape", "--shape", "rect", "--rect-width", "x");
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: invalid value for --rect-width: 'x'.");
	}
}

public class UnionRequiredCasePropertyTests
{
	[Test]
	[Arguments("union-target --target folder --folder-depth 1 --folder-fill solid", "--folder-path")]
	[Arguments("union-target --target folder --folder-path p --folder-fill solid", "--folder-depth")]
	[Arguments("union-target --target folder --folder-path p --folder-depth 1", "--folder-fill")]
	[Arguments("union-target --target bucket", "--bucket-name")]
	[Arguments("union-target-arg folder --depth 1 --fill solid", "--path")]
	[Arguments("union-target-arg bucket", "--name")]
	public void A_missing_property_of_the_selected_case_exits_2(string args, string flag)
	{
		var result = CliHostRunner.Run(args.Split(' '));
		result.ExitCode.Should().Be(2);
		var error = CliHostRunner.StderrText(result);
		error.Should().StartWith($"Error: missing required flag {flag}.").And.Contain($"  {flag} <").And.Contain("--help' for usage.");
	}

	[Test]
	[Arguments("union-target --target folder --folder-path p --folder-depth 0 --folder-fill solid", "folder:path=p:depth=0:fill=Solid:label=null")]
	[Arguments("union-target --target bucket --bucket-name n", "bucket:name=n:label=null:path=/")]
	[Arguments("union-target --target bucket --bucket-name= --bucket-label l", "bucket:name=:label=l:path=/")]
	[Arguments("union-target-arg bucket --name n", "bucket:name=n:label=null:path=/")]
	public void Nullable_and_defaulted_properties_and_other_cases_are_optional(string args, string expected)
	{
		var result = CliHostRunner.Run(args.Split(' '));
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		CliHostRunner.StdoutText(result).Trim().Should().Be(expected);
	}
}
