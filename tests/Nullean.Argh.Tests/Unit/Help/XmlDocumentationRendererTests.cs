using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Nullean.Argh.Help;

namespace Nullean.Argh.Tests.Unit.Help;

public class XmlDocumentationRendererTests
{
	[Test]
	public void Summary_collapses_comment_line_breaks_to_one_output_line()
	{
		const string inner =
			"""
			Demonstrates <c>x</c>, <see cref="System.Environment"/>,
			<see langword="null"/>, <paramref name="n"/>.
			""";
		using var sw = new StringWriter();
		XmlDocumentationRenderer.WriteIndentedDoc(sw, "   ", inner, isRemarks: false);
		var lines = sw.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
		lines.Should().HaveCount(1);
		lines[0].Should().Contain("Demonstrates");
		lines[0].Should().Contain("null");
	}

	[Test]
	public void Remarks_two_para_does_not_emit_runs_of_blank_lines()
	{
		const string inner = """
			<para>First.</para>
			<para>Second.</para>
			""";
		using var sw = new StringWriter();
		XmlDocumentationRenderer.WriteIndentedDoc(sw, "   ", inner, isRemarks: true);
		var text = sw.ToString().ReplaceLineEndings("\n");
		text.Should().NotContain("\n\n\n");
	}

	[Test]
	public void Example_block_emits_example_section_and_plain_code_lines()
	{
		const string inner = "<example><code>dotnet run --help\n</code></example>";
		using var sw = new StringWriter();
		XmlDocumentationRenderer.WriteIndentedDoc(sw, "   ", inner, isRemarks: true);
		var s = sw.ToString();
		s.Should().Contain("Example:");
		s.Should().NotContain("--- example ---");
		s.Should().Contain("dotnet run --help");
		s.Should().NotContain("\x1b[7m");
		if (CliHelpFormatting.UseAnsiColors)
			s.Should().Contain("\x1b[1mExample:");
	}

	private static readonly FieldInfo ColorsOverride =
		typeof(CliHelpFormatting).GetField("UseAnsiColorsOverride", BindingFlags.NonPublic | BindingFlags.Static)!;

	/// <summary>What <paramref name="inner"/> gives as remarks, with or without ANSI codes.</summary>
	private static string Render(string inner, bool colors)
	{
		ColorsOverride.SetValue(null, colors);
		try
		{
			using var sw = new StringWriter();
			XmlDocumentationRenderer.WriteIndentedDoc(sw, "", inner, isRemarks: true);
			return sw.ToString().ReplaceLineEndings("\n");
		}
		finally
		{
			ColorsOverride.SetValue(null, null);
		}
	}

	[Test]
	[Arguments("<c>x</c>", "\x1b[1m")]
	[Arguments("<b>x</b>", "\x1b[1m")]
	[Arguments("<i>x</i>", "\x1b[3m")]
	[Arguments("<u>x</u>", "\x1b[4m")]
	[Arguments("<see langword=\"x\"/>", "\x1b[1m")]
	public void Style_ends_with_its_element(string element, string style) =>
		Render($"Before {element} after", colors: true).Should().Contain(style + "x\x1b[0m");

	[Test]
	public void Colors_do_not_change_the_lines()
	{
		const string inner =
			"""

			First.

			Second with <c>code</c>
			<para>Third.</para>

			<para><see langword="null"/></para>
			<code>
			one

			  two
			</code>
			<list type="bullet"><item>item</item></list>

			""";

		var plain = Render(inner, colors: false);

		Regex.Replace(Render(inner, colors: true), @"\x1b\[[0-9;]*m", "").Should().Be(plain);
		plain.Should().Be("First.\nSecond with code\nThird.\nnull\n  one\n    two\n  - item\n");
	}
}
