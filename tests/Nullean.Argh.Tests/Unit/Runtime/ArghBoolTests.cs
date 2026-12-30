using AwesomeAssertions;
using Nullean.Argh;
using Nullean.Argh.Runtime;

namespace Nullean.Argh.Tests.Unit.Runtime;

public class ArghBoolTests
{
	[Test]
	[Arguments("y")]
	[Arguments("Y")]
	[Arguments("yes")]
	[Arguments("YES")]
	[Arguments("Yes")]
	[Arguments("t")]
	[Arguments("T")]
	[Arguments("true")]
	[Arguments("TRUE")]
	[Arguments("True")]
	[Arguments("on")]
	[Arguments("ON")]
	[Arguments("oN")]
	[Arguments("1")]
	public void Boolish_reads_each_true_spelling_ignoring_case(string raw)
	{
		ArghBool.TryParseBoolish(raw, out var value).Should().BeTrue();
		value.Should().BeTrue();
	}

	[Test]
	[Arguments("n")]
	[Arguments("N")]
	[Arguments("no")]
	[Arguments("NO")]
	[Arguments("No")]
	[Arguments("f")]
	[Arguments("F")]
	[Arguments("false")]
	[Arguments("FALSE")]
	[Arguments("False")]
	[Arguments("off")]
	[Arguments("OFF")]
	[Arguments("oFF")]
	[Arguments("0")]
	public void Boolish_reads_each_false_spelling_ignoring_case(string raw)
	{
		ArghBool.TryParseBoolish(raw, out var value).Should().BeTrue();
		value.Should().BeFalse();
	}

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments(" ")]
	[Arguments(" true")]
	[Arguments("true ")]
	[Arguments("2")]
	[Arguments("-1")]
	[Arguments("01")]
	[Arguments("ye")]
	[Arguments("yeah")]
	[Arguments("tru")]
	[Arguments("nope")]
	[Arguments("o")]
	[Arguments("offf")]
	[Arguments("random")]
	// U+017F LATIN SMALL LETTER LONG S upper-cases to 'S' but isn't 's': clap doesn't read "yeſ" as "yes".
	[Arguments("yeſ")]
	public void Boolish_rejects_anything_else(string? raw)
	{
		ArghBool.TryParseBoolish(raw, out var value).Should().BeFalse();
		value.Should().BeFalse();
	}

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("n")]
	[Arguments("No")]
	[Arguments("f")]
	[Arguments("FALSE")]
	[Arguments("Off")]
	[Arguments("0")]
	public void Falsey_is_false_for_empty_and_each_false_spelling(string? raw) => ArghBool.ParseFalsey(raw).Should().BeFalse();

	[Test]
	[Arguments("true")]
	[Arguments("YES")]
	[Arguments("1")]
	[Arguments("2")]
	[Arguments("100")]
	[Arguments("random")]
	[Arguments(" ")]
	[Arguments(" no")]
	public void Falsey_is_true_for_anything_else(string raw) => ArghBool.ParseFalsey(raw).Should().BeTrue();

	[Test]
	[Arguments("true", true)]
	[Arguments("Off", false)]
	public void TryGetFlag_reads_the_value(string raw, bool expected)
	{
		var flags = new Dictionary<string, string?> { ["verbose"] = raw };
		ArghBoolBinding.TryGetFlag(flags, "verbose", false, out var value, out var error).Should().BeTrue();
		value.Should().Be(expected);
		error.Should().BeNull();
	}

	[Test]
	public void TryGetFlag_is_null_when_the_flag_is_absent()
	{
		ArghBoolBinding.TryGetFlag(new Dictionary<string, string?>(), "verbose", true, out var value, out _).Should().BeTrue();
		value.Should().BeNull();
	}

	[Test]
	public void TryGetFlag_reads_a_bare_switch_as_true()
	{
		var flags = new Dictionary<string, string?> { ["verbose"] = null };
		ArghBoolBinding.TryGetFlag(flags, "verbose", false, out var value, out var error).Should().BeTrue();
		value.Should().BeTrue();
		error.Should().BeNull();
	}

	[Test]
	public void TryGetFlag_reads_the_no_form_as_false_which_wins()
	{
		var flags = new Dictionary<string, string?> { ["dry-run"] = "true", ["no-dry-run"] = null };
		ArghBoolBinding.TryGetFlag(flags, "dry-run", true, out var value, out _).Should().BeTrue();
		value.Should().BeFalse();
	}

	[Test]
	[Arguments("true")]
	[Arguments("false")]
	[Arguments("")]
	[Arguments("bogus")]
	public void TryGetFlag_rejects_a_value_on_the_no_form(string raw)
	{
		var flags = new Dictionary<string, string?> { ["no-dry-run"] = raw };
		ArghBoolBinding.TryGetFlag(flags, "dry-run", true, out var value, out var error).Should().BeFalse();
		value.Should().BeNull();
		error.Should().Be("Error: --no-dry-run doesn't take a value.");
	}

	[Test]
	public void TryGetFlag_ignores_the_no_form_of_a_flag_that_isnt_negatable()
	{
		var flags = new Dictionary<string, string?> { ["no-verbose"] = "true" };
		ArghBoolBinding.TryGetFlag(flags, "verbose", false, out var value, out _).Should().BeTrue();
		value.Should().BeNull();
	}

	[Test]
	[Arguments("bogus")]
	[Arguments("")]
	public void TryGetFlag_rejects_a_value_that_isnt_a_boolean(string raw)
	{
		var flags = new Dictionary<string, string?> { ["verbose"] = raw };
		ArghBoolBinding.TryGetFlag(flags, "verbose", true, out _, out var error).Should().BeFalse();
		error.Should().Be($"Error: invalid bool for --verbose: '{raw}'. Expected true/false, yes/no, y/n, t/f, on/off or 1/0.");
	}
}
