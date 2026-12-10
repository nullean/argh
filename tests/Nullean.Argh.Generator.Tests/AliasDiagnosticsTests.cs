using System.Collections.Immutable;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>AGH0038 (alias target missing) and AGH0039 (alias collides with an existing path) for aliases and shortcuts.</summary>
public class AliasDiagnosticsTests
{
	private static string Source(string registration, string handlers = "") =>
		$$"""
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			public static class Handlers
			{
				public static void Run() { }
				public static void Other() { }
				{{handlers}}
			}

			public static class CliRegistration
			{
				public static void Configure(IArghRootBuilder app)
				{
					app.Map("run", Handlers.Run);
					app.Map("other", Handlers.Other);
					{{registration}}
				}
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

	private static string[] Ids(ImmutableArray<Diagnostic> diagnostics) =>
		diagnostics.Where(d => d.Id.StartsWith("AGH", StringComparison.Ordinal)).Select(d => d.Id).ToArray();

	[Test]
	public void Valid_alias_and_shortcut_report_nothing() =>
		Ids(RunGenerator(Source("app.MapAlias(\"old run\", \"run\"); app.MapShortcut(\"r\", \"run\");"))).Should().BeEmpty();

	[Test]
	public void Alias_to_a_missing_target_is_reported() => Ids(RunGenerator(Source("app.MapAlias(\"old\", \"missing\");"))).Should().Equal("AGH0038");

	[Test]
	public void Alias_named_like_an_existing_command_is_reported() => Ids(RunGenerator(Source("app.MapAlias(\"other\", \"run\");"))).Should().Equal("AGH0039");

	[Test]
	public void Alias_passing_through_a_command_is_reported() => Ids(RunGenerator(Source("app.MapAlias(\"run sub\", \"other\");"))).Should().Equal("AGH0039");

	[Test]
	public void Alias_registered_twice_is_reported() =>
		Ids(RunGenerator(Source("app.MapAlias(\"old\", \"run\"); app.MapShortcut(\"old\", \"other\");"))).Should().Equal("AGH0039");

	[Test]
	public void Rewrite_that_is_a_lambda_is_reported() => Ids(RunGenerator(Source("app.MapAlias(\"old\", \"run\", a => a);"))).Should().Equal("AGH0040");

	[Test]
	public void Rewrite_that_is_a_static_method_group_is_accepted() =>
		Ids(RunGenerator(Source("app.MapAlias(\"old\", \"run\", Handlers.Same);", "public static string[] Same(string[] a) => a;"))).Should().BeEmpty();

	[Test]
	public void Attribute_alias_to_a_sibling_resolves()
	{
		var source = Source("app.Map<Handlers.Extra>();", "public sealed class Extra { [Alias(\"legacy\")] public void Current() { } }");
		Ids(RunGenerator(source)).Should().BeEmpty();
	}

	[Test]
	public void Attribute_alias_named_like_an_existing_command_is_reported()
	{
		var source = Source("app.Map<Handlers.Extra>();", "public sealed class Extra { [Shortcut(\"run\")] public void Current() { } }");
		Ids(RunGenerator(source)).Should().Equal("AGH0039");
	}
}
