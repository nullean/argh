using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary><c>UseEnvironmentPrefix</c> gives every flag an environment variable, unless <c>[Env]</c> names another.</summary>
public class EnvironmentPrefixTests
{
	private static string Generated(string registration)
	{
		var source =
			$$"""
			using Nullean.Argh;
			using Nullean.Argh.Builder;

			namespace App
			{
				public static class Handlers
				{
					public static void Run(string outputDir, [Env("EXPLICIT_NAME")] string token) { }
				}

				public static class CliRegistration
				{
					public static void Configure(IArghRootBuilder app)
					{
						{{registration}}
						app.Map("run", Handlers.Run);
					}
				}
			}
			""";

		var tpaPaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		var references = tpaPaths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
		references.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location));
		references.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.ArghApp).Assembly.Location));

		var compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: "App.cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

		var result = CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGenerators(compilation).GetRunResult();
		return string.Join("\n", result.GeneratedTrees.Select(t => t.ToString()));
	}

	[Test]
	public void Prefix_applies_to_flags()
	{
		var generated = Generated("app.UseEnvironmentPrefix(\"MY_APP_\");");

		generated.Should().Contain("GetEnvironmentVariable(\"MY_APP_OUTPUT_DIR\")");
		generated.Should().Contain("GetEnvironmentVariable(\"EXPLICIT_NAME\")").And.NotContain("MY_APP_TOKEN");
	}

	[Test]
	public void No_prefix_leaves_flags_alone() => Generated("").Should().NotContain("OUTPUT_DIR");
}
