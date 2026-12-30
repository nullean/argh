using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary><c>[Env(…, Only = true)]</c> where it can't bind.</summary>
public class EnvironmentOnlyDiagnosticsTests
{
	private static ImmutableArray<Diagnostic> Report(string parameter, string members = "", string types = "")
	{
		var source =
			$$"""
			using System.Collections.Generic;
			using Nullean.Argh;
			using Nullean.Argh.Builder;

			namespace App
			{
				{{types}}

				public sealed class Options { {{members}} }

				public static class Handlers
				{
					public static void Run({{parameter}}) { }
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
		var result = CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGenerators(compilation).GetRunResult().Results.Single();
		result.Exception.Should().BeNull();
		return result.Diagnostics;
	}

	[Test]
	[Arguments("[Argument, Env(\"X\", Only = true)] string name", "an [Argument] is given on the command line")]
	[Arguments("[Env(\"X\", Only = true)] List<string> name", "an environment variable holds one value, not a collection")]
	public void Only_on_something_else_than_a_single_option_reports_AGH0048(string parameter, string reason)
	{
		var member = parameter.Replace("name", "Name");
		foreach (var reported in (ImmutableArray<Diagnostic>[])[
			Report("Options o, " + parameter),
			Report("Options o, [AsParameters] Args a", types: $"public sealed record Args({member});"),
			Report(
				"Options o, [AsParameters] Args a",
				types: $"public sealed class Args {{ {member.Replace("] ", "] public ")} {{ get; init; }} = default!; }}"
			),
		])
		{
			var diagnostic = reported.Single();
			diagnostic.Id.Should().Be("AGH0048");
			diagnostic.GetMessage(CultureInfo.InvariantCulture).Should().EndWith(reason);
		}
	}

	[Test]
	[Arguments("\"\"")]
	[Arguments("\" \"")]
	public void An_empty_name_reports_AGH0049(string name)
	{
		var attribute = $"[Env({name}, Only = true)]";

		Report($"Options o, {attribute} string key").Single().Id.Should().Be("AGH0049");
		Report("Options o", members: $"{attribute} public string? Key {{ get; init; }}").Single().Id.Should().Be("AGH0049");
	}

	[Test]
	public void Without_Only_nothing_changes() =>
		Report("Options o, [Argument, Env(\"X\")] string name, [Env(\"Y\", Only = false)] List<string> names").Should().BeEmpty();
}
