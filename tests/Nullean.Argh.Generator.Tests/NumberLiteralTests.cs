using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>Numbers in generated code carry their exact type, and <c>[Range]</c> bounds at a type's own limits emit no check.</summary>
public class NumberLiteralTests
{
	private const string Usings =
		"""
		using System;
		using System.ComponentModel.DataAnnotations;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		""";

	private static string Source(string parameter, string types = "") =>
		$$"""
		{{Usings}}
		namespace App
		{
			{{types}}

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

	private static string OptionsSource(string member) =>
		$$"""
		{{Usings}}
		namespace App
		{
			public class BaseOptions { {{member}} }

			public sealed class Options : BaseOptions { }

			public static class Handlers
			{
				public static void Run(Options o) { }
			}

			public static class CliRegistration
			{
				public static void Configure(IArghRootBuilder app)
				{
					app.UseGlobalOptions<Options>();
					app.Map("run", Handlers.Run);
				}
			}
		}
		""";

	private static (string Generated, ImmutableArray<Diagnostic> Reported) Generate(string source)
	{
		var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Append(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location)
			.Append(typeof(Nullean.Argh.ArghApp).Assembly.Location)
			.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p));
		var compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: "App.cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);
		compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

		var driver = CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
		var result = driver.GetRunResult().Results.Single();
		result.Exception.Should().BeNull();
		if (result.Diagnostics.IsEmpty)
		{
			var errors = output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToList();
			errors.Should().BeEmpty(string.Join(Environment.NewLine, errors));
		}

		// the local of a parameter is its name with a prefix
		return (string.Concat(result.GeneratedSources.Select(static s => s.SourceText.ToString())).Replace("__p_", ""), result.Diagnostics);
	}

	[Test]
	[Arguments("decimal n = 1.50m", "decimal n = 1.50m;")]
	[Arguments("float n = 1.5f", "float n = 1.5f;")]
	[Arguments("double n = 1.0 / 3", "double n = 0.3333333333333333d;")]
	[Arguments("double n = double.NaN", "double n = global::System.Double.NaN;")]
	[Arguments("float n = float.NegativeInfinity", "float n = global::System.Single.NegativeInfinity;")]
	[Arguments("long n = 5", "long n = 5L;")]
	[Arguments("decimal? n = -1.5m", "decimal? n = -1.5m;")]
	[Arguments("DayOfWeek? n = null", "global::System.DayOfWeek? n = default;")]
	[Arguments("DayOfWeek? n = DayOfWeek.Friday", "global::System.DayOfWeek? n = global::System.DayOfWeek.Friday;")]
	public void Defaults_keep_their_exact_type(string parameter, string local) => Generate(Source(parameter)).Generated.Should().Contain(local);

	[Test]
	[Arguments("[Range(0.1, 0.3)] decimal n", "n < 0.1m || n > 0.3m")]
	[Arguments("[Range(-0.1, 1e2)] decimal n", "n < -0.1m || n > 100m")]
	[Arguments("[Range(0.1 * 3, 5)] decimal n", "n < 0.30000000000000004m || n > 5")]
	[Arguments("[Range(typeof(decimal), \"1\", \"2.50\")] decimal n", "n < 1m || n > 2.50m")]
	[Arguments("[Range(typeof(double), \"0.1\", \"0.3\")] decimal n", "n < 0.1m || n > 0.3m")]
	[Arguments("[Range(typeof(decimal), \"0.5\", \"1.5\")] double n", "n < 0.5d || n > 1.5d")]
	[Arguments("[Range(typeof(int), \"1e3\", \"1.0E4\")] int n", "n < 1000 || n > 10000")]
	[Arguments("[Range(typeof(long), \"-9007199254740993\", \"9007199254740993\")] long n", "n < -9007199254740993L || n > 9007199254740993L")]
	[Arguments("[Range(typeof(decimal), \"0\", \"79228162514264337593543950334\")] decimal n", "n < 0m || n > 79228162514264337593543950334m")]
	[Arguments("[Range(4, Single.MaxValue)] float n", "if (n < 4d)")]
	[Arguments("[Range(Int64.MinValue, 10)] long n", "if (n > 10d)")]
	[Arguments("[Range(0, double.MaxValue)] decimal n", "if (n < 0m)")]
	[Arguments("[Range(0, double.PositiveInfinity)] int n", "if (n < 0d)")]
	[Arguments("[AllowedValues(double.NaN, 1.5)] double n", "!n.Equals(global::System.Double.NaN) && !n.Equals(1.5d)")]
	[Arguments("[AllowedValues(1, 0.5)] decimal n", "!(n == 1m) && !(n == 0.5m)")]
	[Arguments("[DeniedValues(0.1)] float n", "n.Equals(0.1f)")]
	[Arguments("[AllowedValues(0.1, 0.2f)] decimal n", "!(n == 0.1m) && !(n == 0.2m)")]
	public void Checks_use_literals_of_the_parameter_type(string parameter, string check) => Generate(Source(parameter)).Generated.Should().Contain(check);

	[Test]
	public void Checks_do_not_depend_on_the_culture_of_the_build()
	{
		var previous = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
			Generate(Source("[Range(typeof(double), \"1.5\", \"2.5\")] double n = 1.75"))
				.Generated
				.Should()
				.Contain("n < 1.5d || n > 2.5d")
				.And
				.Contain("n = 1.75d;");
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
		}
	}

	[Test]
	[Arguments("[Range(int.MinValue, int.MaxValue)] int n")]
	[Arguments("[Range(double.MinValue, double.MaxValue)] decimal n")]
	public void A_range_without_limits_emits_no_check(string parameter) =>
		Generate(Source(parameter)).Generated.Should().NotContain("if (n <").And.NotContain("if (n >");

	[Test]
	public void Union_case_defaults_keep_their_exact_type()
	{
		const string union =
			"""
			public sealed record Line(double Width = double.PositiveInfinity, long Length = 5, decimal Price = 1.5m);

			public readonly struct Shape
			{
				public Shape(Line value) => Value = value;

				public object? Value { get; }
			}
			""";

		var generated = Generate(Source("Shape shape", union)).Generated;

		generated
			.Should()
			.Contain("global::System.Double.PositiveInfinity;")
			.And
			.Contain("[default: {((double)(global::System.Double.PositiveInfinity)).ToString(")
			.And
			.Contain("[default: {((decimal)(1.5m)).ToString(");
	}

	[Test]
	[Arguments("typeof(decimal), \"low\", \"2\"", "decimal", "\"low\"", "\"low\" isn't a valid decimal")]
	[Arguments("typeof(decimal), \"1\", \"1,5\"", "decimal", "\"1,5\"", "\"1,5\" isn't a valid decimal (bounds use the invariant culture)")]
	[Arguments("typeof(int), \"1\", \"1.5\"", "int", "\"1.5\"", "\"1.5\" isn't a valid int")]
	[Arguments("typeof(byte), \"0\", \"256\"", "int", "\"256\"", "\"256\" isn't a valid byte")]
	[Arguments("typeof(DateTime), \"2020-01-01\", \"2021-01-01\"", "DateTime", "typeof(DateTime)", "typeof(System.DateTime) isn't a C# number type")]
	[Arguments("typeof(int), \"1\", \"5\"", "string", "typeof(int)", "the parameter isn't a C# number type but string")]
	public void Bounds_that_cannot_be_checked_report_AGH0047(string bounds, string type, string argument, string reason)
	{
		foreach (var source in (string[])[
			Source($"[Range({bounds})] {type} Amount"),
			Source("[AsParameters] Args a", $"public sealed record Args([Range({bounds})] {type} Amount);"),
			Source("[AsParameters] Args a", $"public sealed class Args {{ [Range({bounds})] public {type} Amount {{ get; init; }} = default!; }}"),
			OptionsSource($"[Range({bounds})] public {type} Amount {{ get; set; }} = default!;"),
		])
		{
			var diagnostic = Generate(source).Reported.Single();

			diagnostic.Id.Should().Be("AGH0047");
			diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
			source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length).Should().Be(argument);
			diagnostic.GetMessage(CultureInfo.InvariantCulture).Should().StartWith("[Range] on 'Amount' can't be checked: ").And.Contain(reason);
		}
	}

	[Test]
	public void Folded_options_initializers_are_read_as_defaults() =>
		Generate(OptionsSource("public double Offset { get; set; } = -1.5; public long Seconds { get; set; } = 60 * 60;"))
			.Generated
			.Should()
			.Contain("[default: {((double)(-1.5d)).ToString(")
			.And
			.Contain("[default: {((long)(3600L)).ToString(")
			.And
			.NotContain("missing required flag");
}
