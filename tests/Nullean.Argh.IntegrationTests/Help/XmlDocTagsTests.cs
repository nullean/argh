using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;
using Nullean.Argh.Tests.Fixtures;

namespace Nullean.Argh.IntegrationTests.Help;

/// <summary>Every XML doc tag, read from the <c>///</c> comments: the CLI host has no documentation file.</summary>
public class XmlDocTagsTests
{
	[Test]
	public void Help_renders_every_tag()
	{
		var result = CliHostRunner.Run("xml-docs", "tags", "--help");

		XmlDocExpectedText.Normalize(CliHostRunner.StdoutText(result)).Should().Be(XmlDocExpectedText.Help(CliHostPaths.CliHostAssemblyName));
	}

	[Test]
	public void Schema_renders_every_tag()
	{
		using var schema = JsonDocument.Parse(CliHostRunner.StdoutText(CliHostRunner.Run("__schema")));

		var ns = schema.RootElement.GetProperty("namespaces").EnumerateArray().Single(static n => n.GetProperty("segment").GetString() == "xml-docs");
		ns.GetProperty("summary").GetString().Should().Be(XmlDocExpectedText.NamespaceSummaryLine);
		var command = ns.GetProperty("commands")[0];
		command.GetProperty("summary").GetString().Should().Be(XmlDocExpectedText.SummaryLine);
		command.GetProperty("notes").GetString().Should().StartWith(XmlDocExpectedText.Notes);
		command.GetProperty("parameters")[0].GetProperty("summary").GetString().Should().Be(XmlDocExpectedText.LevelLine);
	}
}
