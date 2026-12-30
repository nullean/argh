using System.Reflection;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>Registrations that made the generator throw, which left the app without any generated code (CS8785).</summary>
public class GeneratorCrashTests
{
	private static string[] Errors(string registration, string parameters = "")
	{
		var source =
			$$"""
			using Nullean.Argh;
			using Nullean.Argh.Builder;

			namespace App
			{
				public class Globals { public bool Verbose { get; set; } }

				public static class Handlers
				{
					public static void Run(Globals g) { }

					[NoOptionsInjection]
					public static void Args({{parameters}}) { }
				}

				public static class CliRegistration
				{
					public static void Configure(IArghRootBuilder app)
					{
						app.UseGlobalOptions<Globals>();
						{{registration}}
					}
				}
			}
			""";

		var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Append(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location)
			.Append(typeof(ArghApp).Assembly.Location)
			.Distinct()
			.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p));
		var compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: "App.cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

		CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
		return diagnostics
			.Concat(output.GetDiagnostics())
			.Where(static d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785")
			.Select(static d => d.Id)
			.Distinct()
			.ToArray();
	}

	[Test]
	[Arguments("""app.Map("foo-bar", Handlers.Run); app.MapNamespace("foo", "f", g => g.Map("bar", Handlers.Run));""")]
	[Arguments("""app.Map("foo-bar", Handlers.Run); app.Map("foo_bar", Handlers.Run);""")]
	[Arguments("""app.Map("a_b", Handlers.Run); app.Map("a-005f-b", Handlers.Run);""")]
	[Arguments("""app.Map("RootDefault", Handlers.Run); app.MapRoot(Handlers.Run);""")]
	[Arguments("""app.MapNamespace("a-b", "ab", g => g.Map("c", Handlers.Run)); app.MapNamespace("a", "a", g => g.MapNamespace("b", "b", i => i.Map("c", Handlers.Run)));""")]
	[Arguments("""app.MapNamespace("Root", "r", g => g.Map("c", Handlers.Run));""")]
	public void Paths_that_look_alike_generate_code_of_their_own(string registration) => Errors(registration).Should().BeEmpty();

	[Test]
	public void An_argument_after_a_variadic_one_is_reported() =>
		Errors("""app.Map("x", Handlers.Args);""", "[Argument] string[] files, [Argument] string last").Should().Equal("AGH0031");

	[Test]
	public void Every_descriptor_can_be_looked_up_by_its_id()
	{
		const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
		var lookup = typeof(CliParserGenerator).GetMethod("GetDescriptorById", flags)!;
		var descriptors = typeof(CliParserGenerator)
			.GetFields(flags)
			.Where(static f => f.FieldType == typeof(DiagnosticDescriptor))
			.Select(static f => (DiagnosticDescriptor)f.GetValue(null)!)
			.ToList();

		descriptors.Should().NotBeEmpty();
		foreach (var descriptor in descriptors)
			lookup.Invoke(null, [descriptor.Id]).Should().BeSameAs(descriptor);
	}
}
