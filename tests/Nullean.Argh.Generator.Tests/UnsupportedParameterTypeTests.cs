using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>
/// AGH0041: a parameter type that no binding exists for is an error rather than a silent string.
/// The supported types must stay clean, with generated code that compiles.
/// </summary>
public class UnsupportedParameterTypeTests
{
	private static string Source(string parameter) =>
		$$"""
		using System;
		using System.Collections.Generic;
		using System.Collections.Immutable;
		using System.IO;
		using System.Threading;
		using Nullean.Argh;
		using Nullean.Argh.Builder;
		using Nullean.Argh.Parsing;

		namespace App
		{
			public enum Mode { A, B }

			public readonly record struct Point(int X, int Y);

			public sealed class PointParser : IArgumentParser<Point>
			{
				public bool TryParse(string raw, ParserOptions options, out Point value) { value = default; return true; }
			}

			public sealed record Args(int Count, Guid Id, string? Name = null);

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

	private static (List<Diagnostic> Generator, List<Diagnostic> Compile) Run(string source)
	{
		var tpaPaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		var references = tpaPaths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
		references.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location));
		references.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.ArghApp).Assembly.Location));

		var tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: "App.cs");
		var compilation = CSharpCompilation.Create(
			"App",
			[tree],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);
		var sourceErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
		sourceErrors.Should().BeEmpty(string.Join(Environment.NewLine, sourceErrors));

		var driver = CSharpGeneratorDriver.Create(new CliParserGenerator());
		var result = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
		_ = result;
		return (diagnostics.Where(d => d.Id.StartsWith("AGH", StringComparison.Ordinal)).ToList(), output
			.GetDiagnostics()
			.Where(d => d.Severity == DiagnosticSeverity.Error)
			.ToList());
	}

	[Test]
	[Arguments("short level")]
	[Arguments("short? level")]
	[Arguments("ushort level")]
	[Arguments("uint level")]
	[Arguments("ulong level")]
	[Arguments("sbyte level")]
	[Arguments("Point point")]
	[Arguments("Action callback")]
	[Arguments("List<short> levels")]
	[Arguments("short[] levels")]
	[Arguments("ISet<Point> points")]
	[Arguments("ImmutableArray<ulong> levels")]
	[Arguments("int[,] grid")]
	[Arguments("int[][] jagged")]
	public void Unsupported_type_is_reported(string parameter)
	{
		var (generator, _) = Run(Source(parameter));

		var d = generator.Should().ContainSingle().Which;
		d.Id.Should().Be("AGH0041");
		d.Severity.Should().Be(DiagnosticSeverity.Error);
	}

	[Test]
	public void Report_names_the_parameter_and_its_type()
	{
		var (generator, _) = Run(Source("short level"));

		generator.Should().ContainSingle().Which.GetMessage().Should().Contain("'level'").And.Contain("'short'");
	}

	[Test]
	[Arguments("string name")]
	[Arguments("string? name = null")]
	[Arguments("bool flag")]
	[Arguments("bool? flag")]
	[Arguments("int n, long l, float f, double d, decimal m")]
	[Arguments("int? n, long? l, float? f, double? d, decimal? m")]
	[Arguments("byte b, byte? ob, char c, char? oc, Guid g, Guid? og")]
	[Arguments("DateTime d, DateTimeOffset o, TimeSpan t, DateOnly n")]
	[Arguments("DateTime? d, DateTimeOffset? o, TimeSpan? t, DateOnly? n")]
	[Arguments("Mode mode")]
	[Arguments("Mode? mode = null")]
	[Arguments("FileInfo file, DirectoryInfo dir, Uri uri")]
	[Arguments("FileInfo? file = null, DirectoryInfo? dir = null, Uri? uri = null")]
	[Arguments("CancellationToken ct")]
	[Arguments("string name, CancellationToken ct = default")]
	[Arguments("[ArgumentParser(typeof(PointParser))] Point point")]
	[Arguments("[AsParameters] Args args")]
	[Arguments("[Argument] string[] names")]
	[Arguments("List<int> ints, IList<string> strings, ICollection<Mode> modes, IReadOnlyCollection<Guid> guids, IEnumerable<char> chars")]
	[Arguments("int[] ints, IReadOnlyList<byte> bytes, ISet<int> intSet, HashSet<Mode> modes, IReadOnlySet<long> longs, ImmutableArray<Guid> guids")]
	[Arguments("List<FileInfo> files, IList<Uri> uris, IEnumerable<DateTime> dates")]
	public void Supported_type_is_clean_and_generated_code_compiles(string parameter)
	{
		var (generator, compile) = Run(Source(parameter));

		generator.Should().BeEmpty(string.Join(Environment.NewLine, generator));
		compile.Should().BeEmpty(string.Join(Environment.NewLine, compile));
	}

	[Test]
	[Arguments("ISet<string> tags")]
	[Arguments("HashSet<string> tags")]
	[Arguments("IReadOnlySet<string> tags")]
	public void Set_of_a_reference_type_is_reported_as_AGH0028(string parameter)
	{
		var (generator, _) = Run(Source(parameter));

		generator.Should().ContainSingle().Which.Id.Should().Be("AGH0028");
	}
}
