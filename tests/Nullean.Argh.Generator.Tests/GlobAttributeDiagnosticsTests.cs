using System.Collections.Immutable;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>AGH0043: the Glob attributes ([Files], [Directories], [AllowEmpty]) and the filesystem attributes must fit the parameter type.</summary>
public class GlobAttributeDiagnosticsTests
{
	private static string Source(string parameter) =>
		$$"""
		using System.IO;
		using System.ComponentModel.DataAnnotations;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			public static class Handlers
			{
				public static void Run({{parameter}}) { }
			}

			public static class CliRegistration
			{
				public static void Configure(IArghRootBuilder app) => app.Map("run", Handlers.Run);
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
			[tree],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);
		var sourceErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
		(sourceErrors.Count == 0).Should().BeTrue(string.Join(Environment.NewLine, sourceErrors));

		var driver = CSharpGeneratorDriver.Create(new CliParserGenerator());
		driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
		return diagnostics;
	}

	private static string[] Agh0041(string parameter) => RunGenerator(Source(parameter)).Where(d => d.Id == "AGH0043").Select(d => d.GetMessage()).ToArray();

	[Test]
	[Arguments("[Files] string value", "[Files] only applies to Glob")]
	[Arguments("[Directories] DirectoryInfo value", "[Directories] only applies to Glob")]
	[Arguments("[AllowEmpty] FileInfo[] value", "[AllowEmpty] only applies to Glob")]
	[Arguments("[Files][Directories] Glob value", "[Files] and [Directories] conflict")]
	[Arguments("[NonExisting] Glob value", "[NonExisting] cannot apply to a Glob")]
	[Arguments("[ExpandUserProfile] Glob value", "[ExpandUserProfile] is not needed on a Glob")]
	[Arguments("[Directories][FileExtensions(Extensions = \"cs\")] Glob value", "conflicts with [Directories]")]
	[Arguments("[Files][Directories] Glob[] value", "[Files] and [Directories] conflict")]
	public void Misuse_is_reported(string parameter, string expectedFragment)
	{
		var messages = Agh0041(parameter);
		messages.Should().ContainSingle().Which.Should().Contain(expectedFragment);
	}

	[Test]
	[Arguments("Glob value")]
	[Arguments("Glob? value = null")]
	[Arguments("[Files] Glob value")]
	[Arguments("[Directories][AllowEmpty] Glob value")]
	[Arguments("[Existing][RejectSymbolicLinks][FileExtensions(Extensions = \"cs\")] Glob value")]
	[Arguments("[Argument][Files][MinLength(1)] Glob[] values")]
	[Arguments("[AllowEmpty] System.Collections.Generic.List<Glob> values")]
	public void Valid_combinations_report_nothing(string parameter) => Agh0041(parameter).Should().BeEmpty();
}
