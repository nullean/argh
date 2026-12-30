using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Completions;

/// <summary>What <c>__schema</c> says about default commands, options in scope and constraints.</summary>
public class SchemaContentTests
{
	private const string RootArgumentHost = "Nullean.Argh.Tests.RootArgumentHost";

	private static readonly Lazy<JsonElement> CliHost = new(static () => Schema(static args => CliHostRunner.Run(args)));
	private static readonly Lazy<JsonElement> ParsingHost = new(static () => Schema(static args => CliHostRunner.RunParsingHost(null, args)));
	private static readonly Lazy<JsonElement> RootHost = new(static () => Schema(CliHostRunner.RunRootArgumentHost));

	private static JsonElement Schema(Func<string[], ProcNet.ProcessCaptureResult> host)
	{
		using var document = JsonDocument.Parse(CliHostRunner.StdoutText(host(["__schema"])));
		return document.RootElement.Clone();
	}

	private static JsonElement Find(JsonElement parent, string list, string key, string value) =>
		parent.GetProperty(list).EnumerateArray().Single(e => e.GetProperty(key).GetString() == value);

	private static JsonElement Namespace(JsonElement parent, string segment) => Find(parent, "namespaces", "segment", segment);

	private static JsonElement Command(JsonElement parent, string name) => Find(parent, "commands", "name", name);

	private static string?[] Names(JsonElement parent, string list) =>
		parent.GetProperty(list).EnumerateArray().Select(static p => p.GetProperty("name").GetString()).ToArray();

	private static JsonElement Constraint(string command, string parameter, string kind) =>
		Find(Find(Command(CliHost.Value, command), "parameters", "name", parameter), "validations", "kind", kind);

	private static string?[] Values(JsonElement constraint) => constraint.GetProperty("values").EnumerateArray().Select(static v => v.GetString()).ToArray();

	[Test]
	public void A_command_mapped_as_the_root_alias_is_the_root_default()
	{
		var handler = RootHost.Value.GetProperty("rootDefault");

		handler.GetProperty("kind").GetString().Should().Be("root");
		handler.GetProperty("summary").GetString().Should().StartWith("Validate a package.");
		Names(handler, "parameters").Should().Equal("path", "expected-version", "skip-release-mode");
	}

	[Test]
	public void A_command_mapped_as_a_namespace_alias_is_its_default_command()
	{
		var handler = Namespace(CliHost.Value, "alias-scope").GetProperty("defaultCommand");

		handler.GetProperty("kind").GetString().Should().Be("namespace");
		Names(handler, "parameters").Should().Equal("output", "force");
	}

	[Test]
	public void The_usage_of_a_default_command_is_what_a_user_types()
	{
		var usage = Command(RootHost.Value, "validate").GetProperty("usage").GetString()!;
		RootHost.Value.GetProperty("rootDefault").GetProperty("usage").GetString().Should().Be(usage.Replace(" validate", ""));

		var feed = Namespace(RootHost.Value, "feed").GetProperty("defaultCommand").GetProperty("usage").GetString();
		feed.Should().Be($"{RootArgumentHost} feed <name>");
	}

	[Test]
	public void An_option_in_scope_is_not_a_parameter_of_the_command()
	{
		Names(Command(CliHost.Value, "hello"), "parameters").Should().Equal("name");

		var storage = Namespace(CliHost.Value, "storage");
		Names(storage, "options").Should().Equal("prefix");
		Names(storage.GetProperty("defaultCommand"), "parameters").Should().BeEmpty();
		Names(Command(storage, "list"), "parameters").Should().NotContain(["prefix", "verbose", "severity"]);
	}

	[Test]
	public void An_inherited_option_is_listed_once_where_it_is_in_scope()
	{
		Names(ParsingHost.Value, "globalOptions").Should().BeEquivalentTo("plain", "quiet");

		var own = Namespace(ParsingHost.Value, "own");
		Names(own, "options").Should().Equal("zone");
		Names(Command(own, "run"), "parameters").Should().BeEmpty();
		Names(Command(own, "copy"), "parameters").Should().Equal("copies");
	}

	[Test]
	public void An_argument_named_like_a_global_option_is_a_parameter_of_the_command() =>
		Names(Command(ParsingHost.Value, "noise"), "parameters").Should().Equal("quiet");

	[Test]
	public void A_collection_of_enums_lists_the_allowed_values()
	{
		Values(Constraint("color-set", "colors", "allowed")).Should().BeEquivalentTo("red", "blue");
	}

	[Test]
	[Arguments("validate-file-extensions-collection", "files", ".txt .json")]
	[Arguments("archive-files-variadic", "files", ".zip")]
	public void File_extensions_have_a_dot(string command, string parameter, string expected) =>
		Values(Constraint(command, parameter, "fileExtensions")).Should().Equal(expected.Split(' '));

	[Test]
	public void A_time_span_range_is_in_iso_8601()
	{
		var range = Constraint("validate-timespan-range", "window", "timeSpanRange");

		range.GetProperty("min").GetString().Should().Be("PT5M");
		range.GetProperty("max").GetString().Should().Be("PT2H");
	}
}
