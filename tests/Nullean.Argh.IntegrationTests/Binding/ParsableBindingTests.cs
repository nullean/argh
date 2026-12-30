using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

/// <summary>
/// Types that implement <c>IParsable&lt;T&gt;</c> bind without an <c>[ArgumentParser]</c>. <c>parsable values</c> prints
/// order, code, token, id, small, letter, amount, maybe, more and fromEnv, separated by <c>|</c>.
/// </summary>
public class ParsableBindingTests
{
	private const string Id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
	private static readonly string[] Required = ["--order", "ORD-42", "--code", "abc", "--token", "t1", "--id", Id];

	private static string Run(IReadOnlyDictionary<string, string>? environment, params string[] args)
	{
		var result = CliHostRunner.Run(environment, args);
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		return CliHostRunner.StdoutText(result).Trim();
	}

	[Test]
	public void Implicit_explicit_and_span_parsable_types_bind_and_optional_ones_keep_their_defaults() =>
		Run(null, ["parsable", "values", .. Required]).Should().Be($"ORD-42|ABC|tok:t1|{Id}|7|x|none|none|none|none");

	[Test]
	public void Optional_nullable_repeatable_and_environment_values_bind()
	{
		var env = new Dictionary<string, string> { ["ARGH_TEST_ORDER"] = "ORD-9" };
		Run(
			env,
			["parsable", "values", .. Required, "--small", "3", "--letter", "q", "--amount", "1.5", "--maybe", "ORD-1", "--more", "ORD-2", "--more", "ORD-3"]
		).Should().Be($"ORD-42|ABC|tok:t1|{Id}|3|q|1.5|ORD-1|ORD-2,ORD-3|ORD-9");
	}

	[Test]
	public void The_configured_culture_reaches_TryParse()
	{
		var german = new Dictionary<string, string> { ["ARGH_TEST_CULTURE"] = "de-DE" };
		Run(german, ["parsable", "values", .. Required, "--amount", "1,5"]).Split('|')[6].Should().Be("1.5");
	}

	[Test]
	[Arguments("--order", "nope", "OrderId")]
	[Arguments("--code", "toolong", "ExplicitCode")]
	[Arguments("--id", "not-a-guid", "Guid")]
	[Arguments("--small", "70000", "short")]
	public void An_unparseable_value_exits_2_naming_the_type(string flag, string value, string typeName)
	{
		var args = Required.ToList();
		var i = args.IndexOf(flag);
		if (i >= 0)
			args[i + 1] = value;
		else
			args.AddRange([flag, value]);
		var result = CliHostRunner.Run(["parsable", "values", .. args]);
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain($"Error: invalid {typeName} for {flag}: '{value}'.");
	}

	[Test]
	public void AsParameters_members_and_separator_collections_bind() =>
		Run(null, "parsable", "dto", "--order", "ORD-5", "--id", Id, "--batch", "ORD-1,ORD-2").Should().Be($"ORD-5|{Id}|ORD-1,ORD-2");

	[Test]
	public void Arguments_bind() => Run(null, "parsable", "arguments", "ORD-1", "ORD-2", "ORD-3").Should().Be("ORD-1|ORD-2,ORD-3");

	[Test]
	public void An_ArgumentParser_wins_over_the_types_own_IParsable() => Run(null, "parsable", "with-parser", "--order", "5").Should().Be("ORD-1005");

	[Test]
	[Arguments("ORD-7|none", "parsable", "--owner", "ORD-7", "show")]
	[Arguments($"ORD-8|{Id}", "parsable", "show", "--owner", "ORD-8", "--key", Id)]
	public void Namespace_options_bind_before_and_after_the_command(string expected, params string[] args) => Run(null, args).Should().Be(expected);

	[Test]
	public void Help_shows_the_type_name_as_the_placeholder()
	{
		var help = ConsoleOutput.Normalize(CliHostRunner.StdoutText(CliHostRunner.Run("parsable", "values", "--help")));
		help
			.Should()
			.Contain("--order <orderId>")
			.And
			.Contain("--code <explicitCode>")
			.And
			.Contain("--token <spanToken>")
			.And
			.Contain("--id <guid>")
			.And
			.Contain("--small <short>")
			.And
			.Contain("--letter <char>");
	}

	[Test]
	[Arguments("--b=255", "b=255")]
	[Arguments("--sb=-128", "sb=-128")]
	[Arguments("--us=65535", "us=65535")]
	[Arguments("--ui=4294967295", "ui=4294967295")]
	[Arguments("--ul=18446744073709551615", "ul=18446744073709551615")]
	[Arguments("--h=1.5", "h=1.5")]
	[Arguments("--i128=170141183460469231731687303715884105727", "i128=170141183460469231731687303715884105727")]
	[Arguments("--big=123456789012345678901234567890", "big=123456789012345678901234567890")]
	public void Numeric_types_without_built_in_handling_bind_as_nullable_values(string arg, string expected) =>
		Run(null, "parsable", "numbers", arg).Should().Be(expected);

	[Test]
	public void Nullable_parsable_values_stay_null_when_absent() => Run(null, "parsable", "numbers").Should().Be("none");

	[Test]
	[Arguments("--b=256", "Error: invalid byte for --b: '256'.")]
	[Arguments("--us=-1", "Error: invalid ushort for --us: '-1'.")]
	public void An_out_of_range_number_exits_2(string arg, string message)
	{
		var result = CliHostRunner.Run("parsable", "numbers", arg);
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain(message);
	}

	[Test]
	public void NumberStyles_from_the_parser_options_reach_number_types()
	{
		var thousands = new Dictionary<string, string> { ["ARGH_TEST_NUMBER_STYLES"] = "Integer, AllowThousands" };
		Run(thousands, ["parsable", "values", .. Required, "--small", "1,000"]).Split('|')[4].Should().Be("1000");
		Run(thousands, "parsable", "numbers", "--us=1,000").Should().Be("us=1000");

		// The default Float styles reject the group separator.
		var result = CliHostRunner.Run(["parsable", "values", .. Required, "--small", "1,000"]);
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: invalid short for --small: '1,000'.");
	}

	[Test]
	[Arguments("--us=1e3", "us=1000")]
	[Arguments("--ui= 7 ", "ui=7")]
	[Arguments("--big=1e30", "big=1000000000000000000000000000000")]
	[Arguments("--h=1.5e2", "h=150")]
	public void Number_types_take_the_default_float_styles(string arg, string expected) => Run(null, "parsable", "numbers", arg).Should().Be(expected);

	[Test]
	public void An_integer_type_rejects_a_fraction()
	{
		var result = CliHostRunner.Run("parsable", "numbers", "--us=1.5");
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain("Error: invalid ushort for --us: '1.5'.");
	}

	[Test]
	public void Schema_types_follow_the_json_type_of_the_value()
	{
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(CliHostRunner.Run("__schema")));
		var parameters = doc
			.RootElement
			.GetProperty("namespaces")
			.EnumerateArray()
			.Single(n => n.GetProperty("segment").GetString() == "parsable")
			.GetProperty("commands")
			.EnumerateArray()
			.Single(c => c.GetProperty("name").GetString() == "values")
			.GetProperty("parameters")
			.EnumerateArray()
			.ToDictionary(p => p.GetProperty("name").GetString()!, p => p);
		parameters["order"].GetProperty("type").GetString().Should().Be("string");
		parameters["id"].GetProperty("type").GetString().Should().Be("string");
		parameters["small"].GetProperty("type").GetString().Should().Be("integer");
		parameters["more"].GetProperty("type").GetString().Should().Be("array");
		parameters["more"].GetProperty("elementType").GetString().Should().Be("string");
	}

	[Test]
	[Arguments("none|none|none")]
	[Arguments("3|2|1", "--level", "3", "--step", "2", "--skip", "1")]
	public void Validation_accepts_an_optional_number_or_its_absence(string expected, params string[] args) =>
		Run(null, ["parsable", "limits", .. args]).Should().Be(expected);

	[Test]
	[Arguments("--level", "11")]
	[Arguments("--step", "3")]
	[Arguments("--skip", "3")]
	public void Validation_rejects_an_invalid_number(string flag, string value)
	{
		var result = CliHostRunner.Run("parsable", "limits", flag, value);
		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().Contain($"Error: {flag}: value must");
	}
}
