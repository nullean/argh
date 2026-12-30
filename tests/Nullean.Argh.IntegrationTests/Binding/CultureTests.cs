using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

/// <summary>
/// Values parse with <c>ArghRuntime.ParserOptions</c>, which the CLI host sets from <c>ARGH_TEST_*</c> variables. <c>culture values</c> and
/// <c>culture options</c> echo what they got in the invariant culture. .NET uses ICU culture data on every OS, so these pin ICU's.
/// </summary>
public class CultureTests
{
	private const char NarrowNoBreakSpace = '\u202F';
	private const char MinusSign = '\u2212';

	private static string Output(Dictionary<string, string> environment, params string[] args)
	{
		environment["NO_COLOR"] = "1";
		var result = CliHostRunner.Run(environment, args);
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		return CliHostRunner.StdoutText(result).Trim();
	}

	private static string Error(Dictionary<string, string> environment, params string[] args)
	{
		environment["NO_COLOR"] = "1";
		var result = CliHostRunner.Run(environment, args);
		result.ExitCode.Should().Be(2);
		return CliHostRunner.StderrText(result);
	}

	private static Dictionary<string, string> Culture(string name) => new(StringComparer.Ordinal) { ["ARGH_TEST_CULTURE"] = name };

	private static Dictionary<string, string> With(string variable, string value, string culture = "") =>
		new(StringComparer.Ordinal) { ["ARGH_TEST_CULTURE"] = culture, [variable] = value };

	private static string Values(Dictionary<string, string> environment, params string[] args) => Output(environment, ["culture", "values", .. args]);

	[Test]
	public void The_default_is_the_invariant_culture() =>
		Values(
			[],
			"--amount",
			"1.5",
			"--big",
			"-9000000000",
			"--single",
			"0.5",
			"--when",
			"2024-06-15 14:30",
			"--day",
			"06/15/2024",
			"--wait",
			"00:00:01.5",
			"--tag",
			"x"
		).Should().Be("amount=1.5|big=-9000000000|single=0.5|when=2024-06-15T14:30:00.0000000|day=2024-06-15|wait=00:00:01.5000000|tag=x@invariant/Float");

	[Test]
	public void A_configured_culture_parses_every_type_its_way() =>
		Values(
			With("ARGH_TEST_AMOUNT", "2,5", "de-DE"),
			"--amount",
			"1,5",
			"--single",
			"0,5",
			"--scale",
			"2,25",
			"--when",
			"15.06.2024 14:30",
			"--at",
			"15.06.2024 14:30:00 +02:00",
			"--day",
			"15.06.2024",
			"--wait",
			"00:00:01,5",
			"--amounts",
			"1,5",
			"--amounts",
			"2,25",
			"--tag",
			"x"
		)
			.Should()
			.Be(
				"amount=1.5|single=0.5|scale=2.25|when=2024-06-15T14:30:00.0000000|at=2024-06-15T14:30:00.0000000+02:00|day=2024-06-15|" +
					"wait=00:00:01.5000000|amounts=1.5;2.25|tag=x@de-DE/Float|env=2.5"
			);

	[Test]
	public void Iso_dates_and_compact_time_spans_parse_in_any_gregorian_culture() =>
		Values(Culture("de-DE"), "--amount", "1", "--day", "2024-06-15", "--wait", "5m").Should().Be("amount=1|day=2024-06-15|wait=00:05:00");

	[Test]
	[Arguments("en-US", "2024-06-07")]
	[Arguments("en-GB", "2024-07-06")]
	public void Day_and_month_follow_the_culture(string culture, string expected) =>
		Values(Culture(culture), "--amount", "1", "--when", "06/07/2024", "--day", "06/07/2024")
			.Should()
			.Be($"amount=1|when={expected}T00:00:00.0000000|day={expected}");

	[Test]
	[Arguments('-', "")]
	[Arguments('-', "sv-SE")]
	[Arguments(MinusSign, "sv-SE")]
	public void Minus_sign_of_the_culture(char minus, string culture) =>
		Values(Culture(culture), $"--amount={minus}5", $"--count={minus}5").Should().Be("amount=-5|count=-5");

	[Test]
	[Arguments("--amount", "1,000.5", "decimal")]
	[Arguments("--count", "1,000", "int")]
	[Arguments("--big", "1,000", "long")]
	[Arguments("--single", "1,000.5", "float")]
	[Arguments("--scale", "1,000.5", "double")]
	public void Group_separators_are_rejected_by_default(string flag, string value, string type) =>
		Error([], ["culture", "values", flag, value, .. flag == "--amount" ? Array.Empty<string>() : ["--amount", "1"]])
			.Should()
			.Contain($"Error: invalid {type} for {flag}: '{value}'.");

	[Test]
	public void Number_styles_apply_to_every_number()
	{
		Values(With("ARGH_TEST_NUMBER_STYLES", "Float, AllowThousands"), "--amount", "1,000.5", "--count", "1,000", "--scale", "1,000.5", "--tag", "x")
			.Should()
			.Be("amount=1000.5|count=1000|scale=1000.5|tag=x@invariant/AllowThousands, Float");
		Values(With("ARGH_TEST_NUMBER_STYLES", "Float, AllowThousands", "fr-FR"), "--amount", $"1{NarrowNoBreakSpace}234,5").Should().Be("amount=1234.5");
		Error(With("ARGH_TEST_NUMBER_STYLES", "Integer"), "culture", "values", "--amount", "1.5").Should().Contain("invalid decimal for --amount: '1.5'");
	}

	[Test]
	[Arguments("1.0", "1")]
	[Arguments("1e3", "1000")]
	[Arguments(" 7 ", "7")]
	[Arguments("+7", "7")]
	public void An_integer_can_be_any_whole_number(string value, string expected) =>
		Values([], "--amount", "1", $"--count={value}").Should().Be($"amount=1|count={expected}");

	[Test]
	[Arguments("1.5")]
	[Arguments("1e10")]
	public void An_integer_rejects_a_fraction_and_an_overflow(string value) =>
		Error([], "culture", "values", "--amount", "1", $"--count={value}").Should().Contain($"Error: invalid int for --count: '{value}'.");

	[Test]
	public void Date_styles_apply_to_dates_and_times() =>
		Values(
			With("ARGH_TEST_DATE_STYLES", "AdjustToUniversal"),
			"--amount",
			"1",
			"--when",
			"2024-06-15T14:30:00+02:00",
			"--at",
			"2024-06-15T14:30:00+02:00",
			"--day",
			"2024-06-15"
		).Should().Be("amount=1|when=2024-06-15T12:30:00.0000000Z|at=2024-06-15T12:30:00.0000000+00:00|day=2024-06-15");

	[Test]
	public void Namespace_options_parse_the_same_before_and_after_the_command()
	{
		string[] options = ["--limit", "1e3", "--factor", "2,5", "--ratio", "0,5", "--since", "15.06.2024", "--mark", "x"];
		const string expected = "limit=1000|factor=2.5|ratio=0.5|since=2024-06-15|mark=x@de-DE/Float";
		Output(Culture("de-DE"), ["culture", .. options, "options"]).Should().Be(expected);
		Output(Culture("de-DE"), ["culture", "options", .. options]).Should().Be(expected);
	}

	/// <summary>Regression: <c>int</c> and <c>long</c> options after the command used <c>CultureInfo.CurrentCulture</c>.</summary>
	[Test]
	public void The_culture_of_the_machine_does_not_matter() =>
		Error(With("ARGH_TEST_CURRENT_CULTURE", "sv-SE"), "culture", "options", $"--limit={MinusSign}5").Should().Contain("invalid int for --limit");

	[Test]
	public void Union_case_properties_parse_with_the_options()
	{
		Output(Culture("de-DE"), "union-shape", "--shape", "circle", "--circle-radius", "2,5").Should().Be("circle:radius=2.5:fill=None");
		Error([], "union-shape", "--shape", "circle", "--circle-radius", "2,5").Should().Contain("invalid value for --circle-radius: '2,5'");
	}

	[Test]
	[Arguments("", "1.5", "2.5", "0.5", "9.5")]
	[Arguments("de-DE", "1,5", "2,5", "0,5", "9,5")]
	public void Help_and_errors_show_numbers_in_the_culture(string culture, string low, string high, string min, string max)
	{
		var help = Output(Culture(culture), "culture", "limits", "--help");
		help.Should().Contain($"[default: {low}]").And.Contain($"[allowed: {low}|{high}]").And.Contain($"[denied: {min}]");
		Error(Culture(culture), "culture", "limits", "1", "--rate", "3").Should().Contain($"Error: --rate: value must be one of: {low}, {high}.");
		Error(Culture(culture), "culture", "limits", "1", "--step", min).Should().Contain($"Error: --step: value must not be: {min}.");
		Error(Culture(culture), "culture", "limits", "10").Should().Contain($"value must be between {min} and {max}.");
		Output(Culture(culture), "culture", "limits", "1", "--rate", high).Should().Be("ok");
	}

	[Test]
	public void Schema_stays_invariant() =>
		CliHostRunner.StdoutText(CliHostRunner.Run(Culture("de-DE"), "__schema")).Should().Be(CliHostRunner.StdoutText(CliHostRunner.Run("__schema")));

	[Test]
	[Arguments("SEVERITY-CMD", "--severity", "INFORMATION")]
	[Arguments("severity-cmd", "--severity", "information")]
	public void Names_match_without_the_culture(string command, string flag, string value) =>
		Output(Culture("tr-TR"), command, flag, value).Should().Be("severity:Information");

	[Test]
	[Arguments(new string[0], "")]
	[Arguments(new[] { "--at", "1,2", "--near", "3,4" }, "at=1,2|near=3,4")]
	[Arguments(new[] { "--either", "5,6" }, "either=5,6")]
	[Arguments(new[] { "--either", "none" }, "")]
	public void Custom_parser_binds_a_nullable_struct(string[] args, string expected) => Output([], ["culture", "points", .. args]).Should().Be(expected);

	[Test]
	public void Custom_parser_rejects_an_invalid_nullable_struct() =>
		Error([], "culture", "points", "--at", "x").Should().Contain("Error: invalid value for --at.");
}
