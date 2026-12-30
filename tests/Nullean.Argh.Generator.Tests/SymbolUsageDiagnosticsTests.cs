using System.Collections.Immutable;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>
/// Obsolete and experimental APIs that the generated code references are reported at the registration call
/// (AGH0045, AGH0046, or the API's own diagnostic ID), and the generated code itself compiles without warnings for them.
/// </summary>
public class SymbolUsageDiagnosticsTests
{
	private const string AppSource =
		"""
		using System;
		using System.Diagnostics.CodeAnalysis;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			public enum Mode
			{
				Fast,
				[Obsolete("Use Fast.")] Slow,
				[Experimental("APPEXP001", UrlFormat = "https://example.test/{0}")] Turbo
			}

			public sealed class RunArgs
			{
				public string? Name { get; init; }

				[Obsolete("Use --name.")]
				public string? Legacy { get; init; }
			}

			public static class Commands
			{
				public static void Run(Mode mode = Mode.Fast) { }

				public static void Dto([AsParameters] RunArgs args) { }
			}

			public static class Program
			{
				public static void Configure(IArghBuilder app)
				{
					app.Map("run", Commands.Run);
					app.Map("dto", Commands.Dto);
				}

				[Obsolete("Legacy setup.")]
				public static void ConfigureLegacy(IArghBuilder app) => app.Map("legacy-dto", Commands.Dto);
			}
		}
		""";

	[Test]
	public void Obsolete_members_used_by_generated_code_are_reported_at_the_registration()
	{
		var (diagnostics, _, tree) = RunGenerator();

		var obsolete = diagnostics.Where(d => d.Id == "AGH0045").OrderBy(d => d.Location.SourceSpan.Start).ToList();
		obsolete.Count.Should().Be(2);

		AssertAtRegistration(obsolete[0], tree, "app.Map(\"run\"");
		obsolete[0].Severity.Should().Be(DiagnosticSeverity.Warning);
		obsolete[0].GetMessage().Should().Be("'Mode.Slow' is obsolete: 'Use Fast.' Argh's generated code uses it for this registration.");

		AssertAtRegistration(obsolete[1], tree, "app.Map(\"dto\"");
		obsolete[1].GetMessage().Should().Be("'RunArgs.Legacy' is obsolete: 'Use --name.' Argh's generated code uses it for this registration.");
	}

	[Test]
	public void Registration_inside_an_obsolete_member_reports_no_obsolete_usage()
	{
		var (diagnostics, _, tree) = RunGenerator();

		var legacyLine = LineOf(tree, "app.Map(\"legacy-dto\"");
		diagnostics.Should().NotContain(d => d.Id == "AGH0045" && d.Location.GetLineSpan().StartLinePosition.Line == legacyLine);
	}

	[Test]
	public void Experimental_members_used_by_generated_code_are_reported_under_their_own_id()
	{
		var (diagnostics, _, tree) = RunGenerator();

		var experimental = diagnostics.Should().ContainSingle(d => d.Id == "APPEXP001").Which;
		AssertAtRegistration(experimental, tree, "app.Map(\"run\"");
		experimental.Severity.Should().Be(DiagnosticSeverity.Error);
		experimental.Descriptor.HelpLinkUri.Should().Be("https://example.test/APPEXP001");
		experimental.GetMessage().Should().StartWith("'Mode.Turbo' is for evaluation purposes only");
	}

	[Test]
	public void Generated_code_compiles_without_obsolete_or_experimental_diagnostics()
	{
		var (_, output, _) = RunGenerator();

		var problems = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error || d.Id is "CS0612" or "CS0618" or "APPEXP001").ToList();
		problems.Should().BeEmpty(string.Join(Environment.NewLine, problems.Select(p => p.ToString())));
	}

	private const string ErrorAndCustomIdSource =
		"""
		using System;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			public sealed class Args
			{
				public string? Name { get; init; }

				[Obsolete("Removed.", error: true)]
				public string? Gone { get; init; }

				[Obsolete("Use --name.", DiagnosticId = "APPOBS001", UrlFormat = "https://example.test/{0}")]
				public string? Old { get; init; }

				[Obsolete("Removed too.", true, DiagnosticId = "APPOBS002")]
				public string? Older { get; init; }
			}

			public static class Commands
			{
				public static void Run([AsParameters] Args args) { }
			}

			public static class Program
			{
				public static void Configure(IArghBuilder app)
				{
					app.Map("run", Commands.Run);
				}
			}
		}
		""";

	[Test]
	public void Obsolete_error_is_reported_as_an_AGH0046_error()
	{
		var (diagnostics, _, tree) = RunGenerator(ErrorAndCustomIdSource);

		var error = diagnostics.Should().ContainSingle(d => d.Id == "AGH0046").Which;
		AssertAtRegistration(error, tree, "app.Map(\"run\"");
		error.Severity.Should().Be(DiagnosticSeverity.Error);
		error.GetMessage().Should().StartWith("'Args.Gone' is obsolete: 'Removed.'");
	}

	[Test]
	public void Obsolete_with_a_DiagnosticId_is_reported_under_that_id_and_severity()
	{
		var (diagnostics, _, tree) = RunGenerator(ErrorAndCustomIdSource);

		var warning = diagnostics.Should().ContainSingle(d => d.Id == "APPOBS001").Which;
		AssertAtRegistration(warning, tree, "app.Map(\"run\"");
		warning.Severity.Should().Be(DiagnosticSeverity.Warning);
		warning.Descriptor.HelpLinkUri.Should().Be("https://example.test/APPOBS001");
		warning.GetMessage().Should().StartWith("'Args.Old' is obsolete: 'Use --name.'");

		var error = diagnostics.Should().ContainSingle(d => d.Id == "APPOBS002").Which;
		error.Severity.Should().Be(DiagnosticSeverity.Error);
		diagnostics.Should().NotContain(d => d.Id == "AGH0045" || (d.Id == "AGH0046" && !d.GetMessage().Contains("Args.Gone")));
	}

	private const string ExperimentalLibrarySource =
		"""
		[assembly: System.Diagnostics.CodeAnalysis.Experimental("LIBEXP001")]

		namespace Lib
		{
			public enum LibMode { A, B }
		}
		""";

	private const string ExperimentalTypeSource =
		"""
		using System;
		using System.Diagnostics.CodeAnalysis;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			[Experimental("APPEXP002")]
			public sealed class PreviewArgs
			{
				public string? Name { get; init; }
			}

			public static class Commands
			{
		#pragma warning disable APPEXP002, LIBEXP001
				public static void Preview([AsParameters] PreviewArgs args) { }

				public static void FromLib(Lib.LibMode mode) { }
		#pragma warning restore APPEXP002, LIBEXP001
			}

			public static class Program
			{
				public static void Configure(IArghBuilder app)
				{
					app.Map("preview", Commands.Preview);
					app.Map("from-lib", Commands.FromLib);
				}
			}
		}
		""";

	[Test]
	public void Experimental_types_and_assemblies_are_reported_under_their_own_id()
	{
		var library = CompileLibrary("Lib", ExperimentalLibrarySource);
		var (diagnostics, _, tree) = RunGenerator(ExperimentalTypeSource, library);

		var type = diagnostics.Should().ContainSingle(d => d.Id == "APPEXP002").Which;
		AssertAtRegistration(type, tree, "app.Map(\"preview\"");
		type.Severity.Should().Be(DiagnosticSeverity.Error);

		// [assembly: Experimental] makes every type in the assembly experimental, as it does for the compiler.
		var assembly = diagnostics.Should().ContainSingle(d => d.Id == "LIBEXP001").Which;
		AssertAtRegistration(assembly, tree, "app.Map(\"from-lib\"");
		assembly.Severity.Should().Be(DiagnosticSeverity.Error);
	}

	private const string NamedByCallerSource =
		"""
		using System;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			[Obsolete("Old group.")]
			public sealed class OldCommands
			{
				public static void Go() { }
			}

			public static class Commands
			{
				[Obsolete("Old handler.")]
				public static void OldCmd() { }
			}

			public static class Program
			{
				public static void Configure(IArghBuilder app)
				{
		#pragma warning disable CS0612, CS0618
					app.Map<OldCommands>();
					app.Map("old", Commands.OldCmd);
		#pragma warning restore CS0612, CS0618
				}
			}
		}
		""";

	[Test]
	public void Symbols_the_call_names_itself_are_left_to_the_compiler()
	{
		var (diagnostics, _, _) = RunGenerator(NamedByCallerSource);

		// The compiler already reports Map<OldCommands>() and the Commands.OldCmd method group at the call.
		diagnostics.Should().NotContain(d => d.Id == "AGH0045" || d.Id == "AGH0046");
	}

	private const string RegistrationKindsSource =
		"""
		using System;
		using System.Threading.Tasks;
		using Nullean.Argh;
		using Nullean.Argh.Builder;
		using Nullean.Argh.Middleware;
		using Nullean.Argh.Parsing;

		namespace App
		{
			public enum Mode { Fast, [Obsolete("Use Fast.")] Slow }

			public sealed class GlobalOpts
			{
				public bool Verbose { get; set; }

				[Obsolete("Use --verbose.")]
				public bool Loud { get; set; }
			}

			public sealed class NsCommands
			{
				public static void List(Mode mode = Mode.Fast) { }
			}

			[Obsolete("Use a newer parser.")]
			public sealed class OldParser : IArgumentParser<int>
			{
				public bool TryParse(string raw, ParserOptions options, out int value) => int.TryParse(raw, out value);
			}

			public sealed class GlobalMiddleware : ICommandMiddleware
			{
				[Obsolete("Use the factory.")]
				public GlobalMiddleware() { }

				public ValueTask InvokeAsync(CommandContext context, CommandMiddlewareDelegate next) => next(context);
			}

			public sealed class CommandMiddleware : ICommandMiddleware
			{
				[Obsolete("Old constructor.")]
				public CommandMiddleware() { }

				public ValueTask InvokeAsync(CommandContext context, CommandMiddlewareDelegate next) => next(context);
			}

			public record class Csv([property: Obsolete("Property only.")] bool Header = false);

			public record class Json
			{
				[Obsolete("Use Csv.")]
				public Json(bool pretty = false) { }
			}

			public struct Format
			{
				public object? Value { get; }
				public Format(Csv value) => Value = value;
				public Format(Json value) => Value = value;
			}

			// Stand-in for the hosting builder's method: the generator keys on the method name, not on the Hosting assembly.
			public static class HostingLike
			{
				public static IArghBuilder MapScoped<T>(this IArghBuilder b) where T : class => b.Map<T>();
			}

			public sealed class ScopedCommands
			{
				public static void Scoped(Mode mode = Mode.Fast) { }
			}

			public static class Commands
			{
				public static void Convert(Format format) { }

		#pragma warning disable CS0618
				public static void Parse([ArgumentParser(typeof(OldParser))] int n) { }
		#pragma warning restore CS0618

				[Middleware<CommandMiddleware>]
				public static void WithMiddleware() { }
			}

			public static class Program
			{
				public static void Configure(IArghBuilder app)
				{
					app.UseGlobalOptions<GlobalOpts>();
					app.UseMiddleware<GlobalMiddleware>();
					app.MapNamespace<NsCommands>("ns");
					app.MapScoped<ScopedCommands>();
					app.Map("convert", Commands.Convert);
					app.Map("parse", Commands.Parse);
					app.Map("with-middleware", Commands.WithMiddleware);
				}
			}
		}
		""";

	[Test]
	[Arguments("app.UseGlobalOptions<GlobalOpts>", "UseGlobalOptions<GlobalOpts>", "GlobalOpts.Loud")]
	[Arguments("app.UseMiddleware<GlobalMiddleware>", "UseMiddleware<GlobalMiddleware>", "GlobalMiddleware.GlobalMiddleware()")]
	[Arguments("app.MapNamespace<NsCommands>", "MapNamespace<NsCommands>", "Mode.Slow")]
	[Arguments("app.MapScoped<ScopedCommands>", "MapScoped<ScopedCommands>", "Mode.Slow")]
	[Arguments("app.Map(\"convert\"", "Map", "Json.Json(bool)")]
	[Arguments("app.Map(\"parse\"", "Map", "OldParser")]
	[Arguments("app.Map(\"with-middleware\"", "Map", "CommandMiddleware.CommandMiddleware()")]
	public void Each_registration_kind_reports_what_its_generated_code_uses(string registration, string method, string symbol)
	{
		var (diagnostics, _, tree) = RunGenerator(RegistrationKindsSource);

		var line = LineOf(tree, registration);
		var usage = diagnostics.Should().ContainSingle(d => d.Id == "AGH0045" && d.Location.GetLineSpan().StartLinePosition.Line == line).Which;
		AssertAtRegistration(usage, tree, registration, method);
		usage.GetMessage().Should().StartWith($"'{symbol}' is obsolete");
	}

	private const string PragmaSource =
		"""
		using System;
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App
		{
			public enum Mode { Fast, [Obsolete("Use Fast.")] Slow }

			public static class Commands
			{
				public static void Run(Mode mode = Mode.Fast) { }
			}

			public static class Program
			{
				public static void Configure(IArghBuilder app)
				{
		#pragma warning disable AGH0045
					app.Map("quiet", Commands.Run);
		#pragma warning restore AGH0045
					app.Map("loud", Commands.Run);
				}
			}
		}
		""";

	[Test]
	public async Task Pragma_at_the_registration_suppresses_the_diagnostic()
	{
		var (diagnostics, output, tree) = RunGenerator(PragmaSource);
		var usages = diagnostics.Where(d => d.Id == "AGH0045").ToImmutableArray();
		usages.Length.Should().Be(2);

		// Generator diagnostics aren't filtered here, so relay them through an analyzer: the analyzer driver applies
		// #pragma the same way the compiler does for generator diagnostics, and reports what it suppressed.
		var withAnalyzers = output.WithAnalyzers(
			ImmutableArray.Create<DiagnosticAnalyzer>(new RelayAnalyzer(usages)),
			new CompilationWithAnalyzersOptions(
				new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
				null,
				concurrentAnalysis: false,
				logAnalyzerExecutionTime: false,
				reportSuppressedDiagnostics: true
			)
		);
		var relayed = (await withAnalyzers.GetAnalyzerDiagnosticsAsync()).Where(d => d.Id == "AGH0045").ToList();

		var quiet = relayed.Should().ContainSingle(d => d.Location.GetLineSpan().StartLinePosition.Line == LineOf(tree, "app.Map(\"quiet\"")).Which;
		quiet.IsSuppressed.Should().BeTrue();
		var loud = relayed.Should().ContainSingle(d => d.Location.GetLineSpan().StartLinePosition.Line == LineOf(tree, "app.Map(\"loud\"")).Which;
		loud.IsSuppressed.Should().BeFalse();
	}

	/// <summary>Reports the given diagnostics from a compilation action, so the analyzer driver filters them.</summary>
	// Created directly by the test, never loaded by a compiler, so it needs no [DiagnosticAnalyzer] registration.
#pragma warning disable RS1001
	private sealed class RelayAnalyzer(ImmutableArray<Diagnostic> diagnostics) : DiagnosticAnalyzer
#pragma warning restore RS1001
	{
		public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => diagnostics.Select(d => d.Descriptor).Distinct().ToImmutableArray();

		public override void Initialize(AnalysisContext context)
		{
			context.EnableConcurrentExecution();
			context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
			context.RegisterCompilationAction(c =>
			{
				foreach (var d in diagnostics)
					c.ReportDiagnostic(d);
			});
		}
	}

	private static void AssertAtRegistration(Diagnostic diagnostic, SyntaxTree tree, string registration, string method = "Map")
	{
		// The location must be in the user's syntax tree, so #pragma and [SuppressMessage] apply.
		diagnostic.Location.SourceTree.Should().BeSameAs(tree);
		diagnostic.Location.GetLineSpan().StartLinePosition.Line.Should().Be(LineOf(tree, registration));
		tree.GetText().ToString(diagnostic.Location.SourceSpan).Should().Be(method);
	}

	private static int LineOf(SyntaxTree tree, string text) =>
		tree.GetText().Lines.GetLineFromPosition(tree.GetText().ToString().IndexOf(text, StringComparison.Ordinal)).LineNumber;

	/// <summary>Compiles <paramref name="source"/> into an in-memory assembly the app can reference.</summary>
	private static MetadataReference CompileLibrary(string assemblyName, string source)
	{
		var library = CSharpCompilation.Create(
			assemblyName,
			new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)) },
			BuildReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
		);
		using var stream = new MemoryStream();
		var emitted = library.Emit(stream);
		emitted.Success.Should().BeTrue(string.Join(Environment.NewLine, emitted.Diagnostics));
		return MetadataReference.CreateFromImage(stream.ToArray());
	}

	private static (ImmutableArray<Diagnostic> Diagnostics, Compilation Output, SyntaxTree Tree) RunGenerator(
		string source = AppSource,
		params MetadataReference[] extraReferences
	)
	{
		var tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), new CSharpParseOptions(LanguageVersion.Preview), path: "Program.cs");
		var compilation = CSharpCompilation.Create(
			"App",
			new[] { tree },
			BuildReferences().AddRange(extraReferences),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

		var userErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
		userErrors.Should().BeEmpty(string.Join(Environment.NewLine, userErrors.Select(e => e.ToString())));

		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			new[] { new CliParserGenerator().AsSourceGenerator() },
			parseOptions: (CSharpParseOptions)tree.Options
		);
		driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
		driver.GetRunResult().Results.Should().ContainSingle().Which.Exception.Should().BeNull();
		return (diagnostics, output, tree);
	}

	private static ImmutableArray<MetadataReference> BuildReferences()
	{
		var builder = ImmutableArray.CreateBuilder<MetadataReference>();
		foreach (var path in ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator))
			builder.Add(MetadataReference.CreateFromFile(path));
		builder.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location));
		builder.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.Runtime.ArghRuntime).Assembly.Location));
		return builder.ToImmutable();
	}
}
