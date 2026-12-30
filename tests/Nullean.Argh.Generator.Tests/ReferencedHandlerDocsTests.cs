using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>A handler in a referenced assembly has the docs of that assembly's documentation file.</summary>
public class ReferencedHandlerDocsTests
{
	private const string Library =
		"""
		namespace Lib
		{
			public static class Handlers
			{
				/// <summary>Copies a file.</summary>
				/// <remarks>
				/// First line.
				///   Indented line.
				/// </remarks>
				/// <param name="target">-t, --target, --to, Where to.</param>
				public static void Copy(string target) { }
			}
		}
		""";

	private const string App =
		"""
		using Nullean.Argh.Builder;

		namespace App
		{
			public static class CliRegistration
			{
				public static void Configure(IArghRootBuilder app) => app.Map("copy", Lib.Handlers.Copy);
			}
		}
		""";

	private static CSharpCompilation Compile(string assemblyName, string source, IEnumerable<MetadataReference> references) =>
		CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: assemblyName + ".cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

	[Test]
	public void Handler_in_a_referenced_assembly_has_docs_and_short_options()
	{
		var tpaPaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		var references = tpaPaths
			.Append(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location)
			.Distinct()
			.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p))
			.ToList();
		var directory = Directory.CreateTempSubdirectory("argh-docs-");
		try
		{
			var path = Path.Combine(directory.FullName, "Lib.dll");
			using (var dll = File.Create(path))
			using (var xml = File.Create(Path.ChangeExtension(path, ".xml")))
				Compile("Lib", Library, references).Emit(dll, xmlDocumentationStream: xml).Success.Should().BeTrue();

			var app = Compile("App", App, references.Append(MetadataReference.CreateFromFile(path)));
			CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGeneratorsAndUpdateCompilation(app, out var output, out _);
			var generated = string.Join("\n", output.SyntaxTrees.Select(static t => t.ToString()));

			generated.Should().Contain("\"Copies a file.\"");
			generated.Should().Contain(@"\nFirst line.\n  Indented line.\n");
			generated.Should().Contain("\"-t, --to, --target <string>\"");
			generated.Should().Contain("Where to.");
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}
}
