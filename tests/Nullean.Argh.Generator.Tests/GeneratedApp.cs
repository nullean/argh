using System.Runtime.Loader;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>Compiles small apps with the generator in memory, and runs them.</summary>
internal static class GeneratedApp
{
	private static readonly Lazy<MetadataReference[]> s_references = new(
		static () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Append(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location)
			.Append(typeof(ArghApp).Assembly.Location)
			.Distinct()
			.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p))
			.ToArray()
	);

	/// <summary>
	/// Runs an app with the handlers in a class <c>Handlers</c> among <paramref name="types"/>, and returns the handler's
	/// <c>Handlers.Result</c>, or null when the command line was rejected. A <paramref name="library"/> is another assembly.
	/// <paramref name="register"/> also calls the registration methods, which lambdas need.
	/// </summary>
	public static async Task<string?> RunAsync(string types, string registration, string[] args, string? library = null, bool register = false)
	{
		var context = new AssemblyLoadContext(null, isCollectible: true);
		MetadataReference? reference = null;
		if (library is not null)
		{
			var image = Emit(Compile(Usings + library, null));
			_ = context.LoadFromStream(new MemoryStream(image));
			reference = MetadataReference.CreateFromImage(image);
		}

		var (diagnostics, output) = Generate(types, registration, reference);
		diagnostics.Should().BeEmpty();

		var assembly = context.LoadFromStream(new MemoryStream(Emit(output)));
		if (register)
			assembly.GetType("App.CliRegistration")!.GetMethod("Configure")!.Invoke(null, [new Nullean.Argh.Builder.ArghBuilder()]);
		var runAsync =
			assembly
				.GetTypes()
				.Single(static t => t.Name.StartsWith("ArghGenerated", StringComparison.Ordinal) && t.GetMethod("RunAsync") is not null)
				.GetMethod("RunAsync")!;
		var exitCode = await (Task<int>)runAsync.Invoke(null, [args])!;
		return exitCode == 0 ? (string)assembly.GetType("App.Handlers")!.GetField("Result")!.GetValue(null)! : null;
	}

	/// <summary>The ids of the errors and warnings the generator reports for an app.</summary>
	public static string[] Diagnostics(string types, string registration) => Generate(types, registration, null).Diagnostics.Select(static d => d.Id).ToArray();

	/// <summary>The code generated for an app.</summary>
	public static string Source(string types, string registration) =>
		string.Join("\n", Generate(types, registration, null).Output.SyntaxTrees.Skip(1).Select(static t => t.ToString()));

	private const string Usings =
		"""
		using System;
		using System.Collections.Generic;
		using System.Collections.Immutable;
		using System.ComponentModel.DataAnnotations;
		using System.IO;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		""";

	private static (Diagnostic[] Diagnostics, Compilation Output) Generate(string types, string registration, MetadataReference? library)
	{
		var compilation = Compile(
			$$"""
			{{Usings}}
			namespace App
			{
				{{types}}

				public static class CliRegistration
				{
					public static void Configure(IArghRootBuilder app)
					{
						{{registration}}
					}
				}
			}
			""",
			library
		);
		CSharpGeneratorDriver.Create([new CliParserGenerator().AsSourceGenerator()], parseOptions: s_parseOptions).RunGeneratorsAndUpdateCompilation(
			compilation,
			out var output,
			out var diagnostics
		);
		return (diagnostics.ToArray(), output);
	}

	private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview, DocumentationMode.Parse);

	private static CSharpCompilation Compile(string source, MetadataReference? library) =>
		CSharpCompilation.Create(
			"App" + Guid.NewGuid().ToString("N"),
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), s_parseOptions, path: "App.cs")],
			library is null ? s_references.Value : [.. s_references.Value, library],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

	/// <summary>Compiles without errors, nor nullable warnings in the generated code.</summary>
	private static byte[] Emit(Compilation compilation)
	{
		compilation
			.GetDiagnostics()
			.Where(
				static d => d.Severity == DiagnosticSeverity.Error ||
					(d.Severity == DiagnosticSeverity.Warning && d.Id.StartsWith("CS86", StringComparison.Ordinal))
			)
			.Select(static d => $"{d}: {d.Location.SourceTree?.GetText().Lines[d.Location.GetLineSpan().StartLinePosition.Line].ToString().Trim()}")
			.Should()
			.BeEmpty();
		using var stream = new MemoryStream();
		compilation.Emit(stream).Success.Should().BeTrue();
		return stream.ToArray();
	}
}
