using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Nullean.Argh.Generator.Tests;

/// <summary><c>DocumentEnvironmentVariables</c> reaches the generated <c>__schema</c>, however the arrays are written.</summary>
public class DocumentEnvironmentVariablesTests
{
	private const string Token = """new CliEnvVarSchema("TOKEN", Description: "API token", Required: true, DefaultValue: "none")""";
	private const string Home = """new CliEnvVarSchema("HOME_DIR")""";
	private const string Config = """new CliConfigFileSchema("~/.app.json", Description: "Settings", Required: true)""";

	[Test]
	[Arguments("""variables: [new CliEnvVar("TOKEN", description: "API token", required: true, defaultValue: "none"), new CliEnvVar("HOME_DIR")]""", Token, Home)]
	[Arguments("""new[] { new CliEnvVar("TOKEN", "API token", true, "none"), new CliEnvVar("HOME_DIR") }""", Token, Home)]
	[Arguments("""new CliEnvVar[] { new("TOKEN", "API token", true, "none"), new("HOME_DIR") }""", Token, Home)]
	[Arguments("""[new(Names.Token, defaultValue: "none", required: true, description: "API" + " token")]""", Token)]
	[Arguments("""configFiles: [new("~/.app.json", description: "Settings", required: true)], variables: [new("HOME_DIR")]""", Home, Config)]
	public void Documented_variables_and_files_are_in_the_schema(string arguments, params string[] expected)
	{
		var schema = Generate(arguments);
		foreach (var entry in expected)
			schema.Should().Contain(entry);
	}

	private static string Generate(string arguments)
	{
		var source =
			$$"""
			using Nullean.Argh;
			using Nullean.Argh.Documentation;

			public static class Names { public const string Token = "TOKEN"; }
			public static class Handlers { public static void Run() { } }

			public static class CliRegistration
			{
				public static void Configure()
				{
					var app = new ArghApp();
					app.DocumentEnvironmentVariables({{arguments}});
					app.Map("run", Handlers.Run);
				}
			}
			""";
		var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Append(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location)
			.Append(typeof(ArghApp).Assembly.Location)
			.Distinct()
			.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p));
		var compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source, path: "App.cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);
		var driver = CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
		output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
		return string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(static t => t.ToString()));
	}
}
