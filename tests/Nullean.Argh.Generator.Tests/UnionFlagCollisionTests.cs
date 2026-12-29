using System.Collections.Immutable;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>
/// AGH0036: a union parameter's case names and case flags must be unique within the command.
/// The test sources declare unions in their lowered shape (a struct with <c>object? Value</c> and one-argument
/// constructors) so they parse with the Roslyn version the generator is built against.
/// </summary>
public class UnionFlagCollisionTests
{
	private static string Source(string cases, string unionCtors, string handler) =>
		$$"""
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			{{cases}}

			public struct Format
			{
				public object? Value { get; }
				{{unionCtors}}
			}

			public static class Handlers
			{
				{{handler}}
			}

			public static class CliRegistration
			{
				public static void Configure(IArghRootBuilder app) => app.Map("convert", Handlers.Convert);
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

	private static IEnumerable<Diagnostic> Agh0036(ImmutableArray<Diagnostic> diagnostics) => diagnostics.Where(d => d.Id == "AGH0036");

	private const string JsonTableCtors =
		"""
		public Format(Json value) => Value = value;
		public Format(Table value) => Value = value;
		""";

	[Test]
	public void Flag_mode_case_flag_colliding_with_another_flag_is_reported()
	{
		var diagnostics = RunGenerator(
			Source(
				"public record class Json(bool Pretty = false); public record class Table(bool Pretty = false);",
				JsonTableCtors,
				"public static void Convert(Format format, bool jsonPretty = false) { }"
			)
		);

		var d = Agh0036(diagnostics).Should().ContainSingle().Which;
		d.Severity.Should().Be(DiagnosticSeverity.Error);
		d.GetMessage().Should().Contain("--json-pretty");
	}

	[Test]
	public void Flag_mode_case_flag_colliding_with_another_case_flag_is_reported()
	{
		// Json.PrettyPrint and JsonPretty.Print both map to --json-pretty-print.
		var diagnostics = RunGenerator(
			Source(
				"public record class Json(bool PrettyPrint = false); public record class JsonPretty(bool Print = false);",
				"""
			public Format(Json value) => Value = value;
			public Format(JsonPretty value) => Value = value;
			""",
				"public static void Convert(Format format) { }"
			)
		);

		var d = Agh0036(diagnostics).Should().ContainSingle().Which;
		d.GetMessage().Should().Contain("--json-pretty-print");
	}

	[Test]
	public void Argument_mode_shared_prop_with_different_types_is_reported()
	{
		var diagnostics = RunGenerator(
			Source(
				"public record class Json(int Pretty = 0); public record class Table(bool Pretty = false);",
				JsonTableCtors,
				"public static void Convert([Argument] Format format) { }"
			)
		);

		var d = Agh0036(diagnostics).Should().ContainSingle().Which;
		d.GetMessage().Should().Contain("--pretty");
	}

	[Test]
	public void Duplicate_case_cli_names_are_reported()
	{
		var diagnostics = RunGenerator(
			Source(
				"public record class Json; public static class V2 { public record class Json; }",
				"""
			public Format(Json value) => Value = value;
			public Format(V2.Json value) => Value = value;
			""",
				"public static void Convert(Format format) { }"
			)
		);

		var d = Agh0036(diagnostics).Should().ContainSingle().Which;
		d.GetMessage().Should().Contain("case 'json'");
	}

	[Test]
	public void Argument_mode_shared_prop_with_the_same_type_is_allowed()
	{
		var diagnostics = RunGenerator(
			Source(
				"public record class Json(bool Pretty = false, int Indent = 2); public record class Table(bool Pretty = false);",
				JsonTableCtors,
				"public static void Convert([Argument] Format format) { }"
			)
		);

		Agh0036(diagnostics).Should().BeEmpty();
	}

	[Test]
	public void Flag_mode_prefixed_case_flags_do_not_collide()
	{
		var diagnostics = RunGenerator(
			Source(
				"public record class Json(bool Pretty = false); public record class Table(bool Pretty = false);",
				JsonTableCtors,
				"public static void Convert(Format format, bool verbose = false) { }"
			)
		);

		Agh0036(diagnostics).Should().BeEmpty();
	}

	[Test]
	[Arguments("System.DateTime Since = default", "'Json.Since' (DateTime)")]
	[Arguments("int? Indent = null", "'Json.Indent' (int?)")]
	[Arguments("bool? Pretty = null", "'Json.Pretty' (bool?)")]
	[Arguments("string[]? Tags = null", "'Json.Tags' (string[]?)")]
	public void Unsupported_case_property_type_is_reported(string ctorParam, string expected)
	{
		var diagnostics = RunGenerator(
			Source(
				$"public record class Json({ctorParam}); public record class Table(bool Pretty = false);",
				JsonTableCtors,
				"public static void Convert(Format format) { }"
			)
		);

		var d = diagnostics.Should().ContainSingle(x => x.Id == "AGH0037").Which;
		d.Severity.Should().Be(DiagnosticSeverity.Error);
		d.GetMessage().Should().Contain(expected);
	}

	[Test]
	public void Framework_type_as_union_case_is_reported()
	{
		var diagnostics = RunGenerator(
			Source(
				"",
				"public Format(System.IO.FileInfo f) { Value = f; } public Format(System.IO.DirectoryInfo d) { Value = d; }",
				"public static void Convert(Format format) { }"
			)
		);

		var reported = diagnostics.Where(x => x.Id == "AGH0042").ToList();
		reported.Should().HaveCount(2);
		reported.Should().OnlyContain(x => x.Severity == DiagnosticSeverity.Error);
		reported.Select(x => x.GetMessage()).Should().Contain(m => m.Contains("System.IO.FileInfo")).And.Contain(m => m.Contains("System.IO.DirectoryInfo"));
	}

	[Test]
	public void Supported_case_property_types_are_not_reported()
	{
		var diagnostics = RunGenerator(
			Source(
				"public enum Level { Low, High = 3 } public record class Json(string Name = \"x\", int A = 1, long B = 2, float C = 1.5f, double D = 2.5, decimal E = 3.5m, Level L = Level.High, bool P = true); public record class Table(bool Pretty = false);",
				JsonTableCtors,
				"public static void Convert(Format format) { }"
			)
		);

		diagnostics.Should().NotContain(x => x.Id == "AGH0037");
	}

	private static string GlobalOptionsSource(string globalProps) =>
		$$"""
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			public record class Json(bool Pretty = false);
			public record class Table(bool Pretty = false);

			public struct Format
			{
				public object? Value { get; }
				{{JsonTableCtors}}
			}

			public class GlobalOptions
			{
				{{globalProps}}
			}

			public static class Handlers
			{
				public static void Convert(GlobalOptions g, Format format) { }
			}

			public static class CliRegistration
			{
				public static void Configure(IArghRootBuilder app)
				{
					app.UseGlobalOptions<GlobalOptions>();
					app.Map("convert", Handlers.Convert);
				}
			}
		}
		""";

	[Test]
	public void Case_flag_colliding_with_a_global_option_is_reported()
	{
		var diagnostics = RunGenerator(GlobalOptionsSource("public bool JsonPretty { get; set; }"));

		var d = Agh0036(diagnostics).Should().ContainSingle().Which;
		d.GetMessage().Should().Contain("--json-pretty (also in global options)");
	}

	[Test]
	public void Selector_colliding_with_a_global_option_is_reported()
	{
		var diagnostics = RunGenerator(GlobalOptionsSource("public string? Format { get; set; }"));

		var d = Agh0036(diagnostics).Should().ContainSingle().Which;
		d.GetMessage().Should().Contain("--format (also in global options)");
	}

	[Test]
	public void Unrelated_global_options_are_not_reported()
	{
		var diagnostics = RunGenerator(GlobalOptionsSource("public bool Verbose { get; set; }"));

		Agh0036(diagnostics).Should().BeEmpty();
	}
}
