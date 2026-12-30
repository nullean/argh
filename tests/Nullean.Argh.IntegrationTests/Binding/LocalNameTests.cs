using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

/// <summary>
/// Generated locals can't collide: parameters named like the generator's own locals, parameters whose kebab-case
/// names match (<c>fooBar</c>, <c>foo_bar</c>), two parameters that need the same parse temporaries, and parameters named like
/// another parameter plus a temporary's name (<c>name</c>, <c>nameText</c>).
/// </summary>
public class LocalNameTests
{
	[Test]
	public void Parameters_named_like_generated_locals_bind_to_the_right_values()
	{
		var result = CliHostRunner.Run(
			"local-names",
			"--start",
			"1,2",
			"--end",
			"3,4",
			"--args",
			"A",
			"--flags",
			"F",
			"--positionals",
			"P",
			"--i",
			"I",
			"--a",
			"X",
			"--eq",
			"E",
			"--ct",
			"C",
			"--foo-bar",
			"FB",
			"--foo_bar",
			"F_B",
			"--wait",
			"5m",
			"--delay",
			"10s",
			"--home",
			"https://h.example",
			"--mirror",
			"https://m.example"
		);
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("1,2|3,4|A|F|P|I|X|E|C|FB|F_B|300|10|h.example|m.example");
	}

	[Test]
	public void Two_custom_parsed_dto_members_bind_separately()
	{
		var result = CliHostRunner.Run("local-names-dto", "--from", "1,2", "--to", "5,6");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("1,2|5,6");
	}

	[Test]
	public void Parameters_named_like_another_parameters_temporary_bind_separately()
	{
		var result = CliHostRunner.Run(
			"local-names-temps",
			"--name",
			"N",
			"--name-text",
			"NT",
			"--name_text",
			"N_T",
			"--on",
			"--on_yes-val",
			"Y",
			"--tags",
			"a",
			"--tags",
			"b",
			"--tags_acc",
			"T"
		);
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Trim().Should().Be("N|NT|N_T|True|Y|a+b|T");
	}
}
