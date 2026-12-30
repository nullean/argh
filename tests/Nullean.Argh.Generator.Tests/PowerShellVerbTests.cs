using System.Collections.Immutable;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>AGH0044: a <c>[PowerShellVerb]</c> name has to be one that PowerShell can define.</summary>
public class PowerShellVerbTests
{
	private static string Source(string name) =>
		$$"""
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			public static class Handlers
			{
				[PowerShellVerb("{{name}}")]
				public static void List() { }
			}

			public static class CliRegistration
			{
				public static void Configure(IArghRootBuilder app) => app.Map("list", Handlers.List);
			}
		}
		""";

	private static ImmutableArray<Diagnostic> RunGenerator(string source)
	{
		var tpaPaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		var references = tpaPaths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
		references.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location));

		var tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: "App.cs");
		var compilation = CSharpCompilation.Create(
			"App",
			new[] { tree },
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);
		var sourceErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
		(sourceErrors.Count == 0).Should().BeTrue(string.Join(Environment.NewLine, sourceErrors));

		var driver = CSharpGeneratorDriver.Create(new CliParserGenerator());
		driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
		return diagnostics;
	}

	[Test]
	public void A_verb_and_a_noun_are_accepted() => RunGenerator(Source("Get-AppList2")).Should().BeEmpty();

	[Test]
	[Arguments("")]
	[Arguments("List")]
	[Arguments("Get-")]
	[Arguments("Get-App List")]
	[Arguments("Get-App{")]
	[Arguments("Get-App-List")]
	public void Another_name_is_an_error(string name) =>
		RunGenerator(Source(name)).Where(static d => d.Severity == DiagnosticSeverity.Error).Select(static d => d.Id).Should().Equal("AGH0044");
}
