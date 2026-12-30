using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>
/// An IDE runs the generator on every keystroke. An edit that doesn't change the CLI must regenerate nothing, or the IDE
/// parses and binds the whole generated file again each time.
/// </summary>
public class IncrementalCachingTests
{
	private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

	private const string Handlers =
		"""
		using System.ComponentModel.DataAnnotations;
		using Nullean.Argh;

		namespace App;

		public class GlobalOptions { public bool Verbose { get; set; } public bool IsVerbose() => Verbose; public GlobalOptions() { Log = null; } public string? Log = "a"; }

		public class StorageOptions : GlobalOptions { public string? Account { get; set; } = "main"; }

		/// <summary>How loud.</summary>
		public enum Level
		{
			/// <summary>Quiet.</summary>
			Low,
			High
		}

		public record Target([property: AllowedValues("eu", "us")] string Region, int[] Ports);

		public static class Handlers
		{
			/// <summary>Says hello.</summary>
			/// <remarks>Greets someone.</remarks>
			/// <param name="name">-n,--name, Who to greet.</param>
			public static int Hello(GlobalOptions g, string name, [AsParameters] Target target, Level level = Level.High)
			{
				return name.Length;
			}
		}

		/// <summary>Storage commands.</summary>
		public class StorageCommands
		{
			/// <summary>Lists things.</summary>
			[Alias("ls")]
			public void List(StorageOptions o, [Range(1, 5)] int depth = 1) { }
		}
		""";

	private const string Registration =
		"""
		using Nullean.Argh.Builder;

		namespace App;

		public static class Cli
		{
			public static void Configure(IArghRootBuilder app)
			{
				app.UseGlobalOptions<GlobalOptions>();
				app.Map("hello", Handlers.Hello);
				app.MapNamespace<StorageCommands>("storage", ns => ns.UseNamespaceOptions<StorageOptions>());
			}
		}
		""";

	private static readonly ImmutableArray<MetadataReference> References =
	[
		.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)),
		MetadataReference.CreateFromFile(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location),
		MetadataReference.CreateFromFile(typeof(Nullean.Argh.ArghApp).Assembly.Location)
	];

	private static CSharpCompilation Compile(string handlers = Handlers, string registration = Registration, string other = "") =>
		CSharpCompilation.Create(
			"App",
			[
				CSharpSyntaxTree.ParseText(handlers, ParseOptions, "Handlers.cs"),
				CSharpSyntaxTree.ParseText(registration, ParseOptions, "Registration.cs"),
				CSharpSyntaxTree.ParseText(other, ParseOptions, "Other.cs")
			],
			References,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

	/// <summary>Runs the generator on the sources above, then again on <paramref name="edited"/>.</summary>
	private static (GeneratorRunResult Before, GeneratorRunResult After) RunTwice(CSharpCompilation edited)
	{
		var driver = CSharpGeneratorDriver.Create(
			[new CliParserGenerator().AsSourceGenerator()],
			parseOptions: ParseOptions,
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true)
		).RunGenerators(Compile());
		var before = driver.GetRunResult().Results.Single();
		before.Exception.Should().BeNull();
		before.GeneratedSources.Should().Contain(s => s.HintName == "ArghGenerated.g.cs");
		return (before, driver.RunGenerators(edited).GetRunResult().Results.Single());
	}

	private static string Edit(string source, string oldText, string newText)
	{
		source.Should().Contain(oldText);
		return source.Replace(oldText, newText);
	}

	[Test]
	[Arguments("another file", "", "", "class Unrelated { }")]
	[Arguments("the body of a mapped handler", "return name.Length;", "var x = name; return x.", "")]
	[Arguments("a line above the handlers", "public static class Handlers", "// typing\n\npublic static class Handlers", "")]
	[Arguments("the body of a method of an options type", "=> Verbose;", "=> !Verbose;", "")]
	[Arguments("the value a constructor sets", "{ Log = null; }", "{ var log = \"b\"; Log = log; }", "")]
	[Arguments("a new method above the handlers", "public static class Handlers\n{", "public static class Handlers\n{\n\tprivate static int Twice(int x) => 2 * x;", "")]
	public void Edit_that_leaves_the_cli_alone_regenerates_nothing(string where, string oldText, string newText, string other)
	{
		var handlers = oldText.Length == 0 ? Handlers : Edit(Handlers, oldText, newText);

		var (before, after) = RunTwice(Compile(handlers, other: other));

		AssertNothingRegenerated(before, after, where);
	}

	[Test]
	[Arguments("return name.Length;", "var x = name; return x.")]
	[Arguments("{ get; set; } public bool IsVerbose() => Verbose;", "{ get; set; } public bool IsVerbose() => !Verbose;")]
	[Arguments("{ Log = null; }", "{ var log = \"b\"; Log = log; }")]
	[Arguments("public static class Handlers", "// typing\n\npublic static class Handlers")]
	public void Typing_in_a_handler_body_or_a_comment_analyzes_nothing(string oldText, string newText)
	{
		var (_, after) = RunTwice(Compile(Edit(Handlers, oldText, newText)));

		foreach (var name in new[] { CliParserGenerator.TrackingNames.AssemblyInfo, CliParserGenerator.TrackingNames.AnalyzedInvocation })
			after.TrackedSteps[name].SelectMany(s => s.Outputs).Should().NotBeEmpty().And.OnlyContain(o => o.Reason == IncrementalStepRunReason.Cached, name);
	}

	[Test]
	public void Line_above_the_registrations_regenerates_nothing()
	{
		var (before, after) = RunTwice(Compile(registration: Edit(Registration, "app.UseGlobalOptions", "var x = 1;\n\n\t\tapp.UseGlobalOptions")));

		AssertNothingRegenerated(before, after, "a line above the registrations");
	}

	[Test]
	[Arguments("string name,", "string name, int count,", "Run_hello")]
	[Arguments("Greets someone", "Greets everyone", "Run_hello")]
	[Arguments("Says hello.", "Says goodbye.", "Run_hello Help")]
	[Arguments("int depth = 1", "int depth = 2", "Run_storage__list")]
	[Arguments("int[] Ports", "int[] Port", "Run_hello Dto_App_Target")]
	public void Edit_to_one_command_regenerates_only_the_files_about_it(string oldText, string newText, string files)
	{
		var (before, after) = RunTwice(Compile(Edit(Handlers, oldText, newText)));

		var unchanged = before.GeneratedSources.Select(s => s.SourceText).ToHashSet(ReferenceEqualityComparer.Instance);
		after
			.GeneratedSources
			.Where(s => !unchanged.Contains(s.SourceText))
			.Select(s => s.HintName)
			.Should()
			.BeEquivalentTo(files.Split(' ').Select(f => $"ArghGenerated.{f}.g.cs"));
	}

	private static void AssertNothingRegenerated(GeneratorRunResult before, GeneratorRunResult after, string where)
	{
		after
			.TrackedSteps[CliParserGenerator.TrackingNames.PositionFreeInvocations]
			.SelectMany(s => s.Outputs)
			.Should()
			.OnlyContain(o => o.Reason == IncrementalStepRunReason.Cached || o.Reason == IncrementalStepRunReason.Unchanged, where);
		// the driver hands back the very same text for an output it didn't run
		after.GeneratedSources.Select(s => s.SourceText).Should().Equal(before.GeneratedSources.Select(s => s.SourceText), ReferenceEquals, where);
	}

	[Test]
	[Arguments("string name,", "string name, int count,")]
	[Arguments("Says hello.", "Says goodbye.")]
	[Arguments("\"eu\", \"us\"", "\"eu\", \"ap\"")]
	[Arguments("<summary>Quiet.</summary>", "<summary>Silent.</summary>")]
	[Arguments("Range(1, 5)", "Range(1, 6)")]
	[Arguments("[Alias(\"ls\")]", "[Alias(\"dir\")]")]
	[Arguments("= \"main\"", "= \"other\"")]
	[Arguments("{ Log = null; }", "{ }")]
	[Arguments("{ Log = null; }", "{ Log = null; Verbose = true; }")]
	[Arguments("return name.Length;\n\t}", "return name.Length;\n#nullable disable\n\t}")]
	public void Edit_that_changes_the_cli_regenerates(string oldText, string newText)
	{
		var edited = Compile(Edit(Handlers, oldText, newText));

		var (_, after) = RunTwice(edited);

		var fromScratch = CSharpGeneratorDriver.Create(new CliParserGenerator()).WithUpdatedParseOptions(ParseOptions).RunGenerators(edited).GetRunResult();
		after
			.GeneratedSources
			.Select(s => s.SourceText.ToString())
			.Should()
			.Equal(fromScratch.Results.Single().GeneratedSources.Select(s => s.SourceText.ToString()));
	}

	[Test]
	public void Diagnostic_follows_the_code_it_is_about()
	{
		const string duplicate = "app.Map(\"hello\", Handlers.Hello);\n\t\tapp.Map(\"hello\", Handlers.Hello);";
		var registration = Edit(Registration, "app.Map(\"hello\", Handlers.Hello);", duplicate);
		var driver = CSharpGeneratorDriver
			.Create(new CliParserGenerator())
			.WithUpdatedParseOptions(ParseOptions)
			.RunGenerators(Compile(registration: registration));
		var line = Line(driver);

		driver = driver.RunGenerators(Compile("// moved down\n" + Handlers, registration));
		Line(driver).Should().Be(line + 1);

		// again, from the compilation that was analyzed first
		driver = driver.RunGenerators(Compile("// moved\n// further\n" + Handlers, registration));
		Line(driver).Should().Be(line + 2);

		static int Line(GeneratorDriver driver) =>
			driver.GetRunResult().Diagnostics.Single(d => d.Id == "AGH0027").Location.GetLineSpan().StartLinePosition.Line;
	}

	[Test]
	public void Edit_to_a_referenced_project_regenerates_when_it_changes_a_declaration()
	{
		var driver = Run(CSharpGeneratorDriver.Create(new CliParserGenerator()).WithUpdatedParseOptions(ParseOptions), Handlers);
		var before = Source(driver);

		driver = Run(driver, Edit(Handlers, "return name.Length;", "return 1;"));
		Source(driver).Should().BeSameAs(before);

		driver = Run(driver, Edit(Handlers, "string name,", "string name, int count,"));
		Source(driver).ToString().Should().Contain("--count");

		static SourceText Source(GeneratorDriver driver) =>
			driver.GetRunResult().Results.Single().GeneratedSources.Single(s => s.HintName == "ArghGenerated.Run_hello.g.cs").SourceText;

		static GeneratorDriver Run(GeneratorDriver driver, string handlers)
		{
			var project = Compile(handlers, registration: "").WithAssemblyName("Handlers");
			return driver.RunGenerators(Compile(handlers: "").AddReferences(project.ToMetadataReference()));
		}
	}

	[Test]
	public void Pipeline_holds_no_compiler_objects()
	{
		var (before, _) = RunTwice(Compile());

		foreach (var name in new[]
		{
			CliParserGenerator.TrackingNames.AssemblyInfo,
			CliParserGenerator.TrackingNames.AnalyzedInvocations,
			CliParserGenerator.TrackingNames.PositionFreeInvocations,
			CliParserGenerator.TrackingNames.Commands,
			CliParserGenerator.TrackingNames.BoundTypes
		})
		{
			foreach (var output in before.TrackedSteps[name].SelectMany(s => s.Outputs))
				AssertHoldsNoCompilerObjects(output.Value, name);
		}
	}

	/// <summary>Walks the object graph of a step output, as in the Roslyn incremental generator cookbook.</summary>
	private static void AssertHoldsNoCompilerObjects(object? value, string step)
	{
		Type[] forbidden = [typeof(Compilation), typeof(SemanticModel), typeof(ISymbol), typeof(SyntaxNode), typeof(Location)];
		var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
		Visit(value, step);

		void Visit(object? node, string path)
		{
			if (node is null || !visited.Add(node))
				return;

			var type = node.GetType();
			forbidden.Should().NotContain(f => f.IsAssignableFrom(type), path);
			if (type.IsPrimitive || type.IsEnum || node is string)
				return;

			if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
			{
				// ImmutableArray compares by reference, so a record that holds one never equals its copy from the previous run.
				// The outermost array is Roslyn's, from Collect(), which compares item by item.
				if (path != step)
					path.Should().EndWith("._array", "pipeline records hold EquatableArray");
				if ((bool)type.GetProperty(nameof(ImmutableArray<int>.IsDefault))!.GetValue(node)!)
					return;
				foreach (var item in (IEnumerable)node)
					Visit(item, path + "[]");
				return;
			}

			for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
			{
				foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
					Visit(field.GetValue(node), $"{path}.{field.Name}");
			}
		}
	}
}
