using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>Compiles and runs small apps: which value global and namespace options have in a handler.</summary>
public class OptionsScopeTests
{
	private const string Classes =
		"""
		public class Globals { public bool Verbose { get; set; } public int Level { get; set; } = 1; public bool? Color { get; set; } }
		public class Storage : Globals { public string Zone { get; set; } = "none"; }
		public class Deploy : Storage { public string? File { get; set; } }

		public static class Handlers
		{
			public static string Result = "";
			public static void List(Globals g, Storage s) => Result = $"{g.Verbose} {g.Level} {g.Color} | {s.Verbose} {s.Level} {s.Color} {s.Zone}";
			public static void Upload([AsParameters] Deploy d) => Result = $"{d.Verbose} {d.Level} {d.Color} {d.Zone} {d.File}";
		}
		""";

	private const string ClassesRegistration =
		"""
		app.UseGlobalOptions<Globals>();
		app.MapNamespace("storage", "s", g => { g.UseNamespaceOptions<Storage>(); g.Map("list", Handlers.List); g.Map("upload", Handlers.Upload); });
		""";

	[Test]
	[Arguments("--verbose --level 3 --color storage list", "True 3 True | True 3 True none")]
	[Arguments("storage --verbose --level 3 --no-color list", "True 3 False | True 3 False none")]
	[Arguments("storage list --verbose --level 3 --color", "True 3 True | True 3 True none")]
	[Arguments("--level 3 --zone z storage list", null)]
	[Arguments("--level 3 --color storage --level 4 --zone z list --no-color", "False 4 False | False 4 False z")]
	[Arguments("--no-color storage --color list", "False 1 True | False 1 True none")]
	[Arguments("--no-color storage list --color", "False 1 True | False 1 True none")]
	[Arguments("--level x storage list", null)]
	[Arguments("storage list --level x", null)]
	public async Task An_option_counts_wherever_it_is_given(string args, string? expected) =>
		(await RunAsync(Classes, ClassesRegistration, args)).Should().Be(expected);

	[Test]
	[Arguments("--verbose --level 3 --color storage --zone z upload --file f", "True 3 True z f")]
	[Arguments("--level 3 storage upload --level 4", "False 4  none ")]
	[Arguments("storage upload", "False 1  none ")]
	public async Task AsParameters_gets_the_inherited_options_given_before_the_command(string args, string expected) =>
		(await RunAsync(Classes, ClassesRegistration, args)).Should().Be(expected);

	private const string Records =
		"""
		public enum Mode { Fast, Slow }
		public record Globals(string Name, Mode Mode = Mode.Slow, bool? Color = null);
		public record Storage(string Zone = "none") : Globals("base") { public int Port { get; init; } = 80; }
		public class InitOnly { public string Name { get; init; } = "d"; }
		public class NeedsName { public required string Name { get; set; } }

		public static class Handlers
		{
			public static string Result = "";
			public static void Global(Globals g) => Result = $"{g.Name} {g.Mode} {g.Color}";
			public static void List(Storage s) => Result = $"{s.Name} {s.Mode} {s.Zone} {s.Port}";
			public static void Init(InitOnly o) => Result = o.Name;
			public static void Needs(NeedsName o) => Result = o.Name;
		}
		""";

	[Test]
	[Arguments("--name n global", "n Slow ")]
	[Arguments("--name n --mode fast storage --port 1 list", "n Fast none 1")]
	[Arguments("--name n storage list --zone z", "n Slow z 80")]
	[Arguments("global --name n", "n Slow ")]
	[Arguments("storage list --name n --mode fast", "n Fast none 80")]
	[Arguments("--name n storage --name o list", "o Slow none 80")]
	[Arguments("global --help", "")]
	[Arguments("storage", "")]
	[Arguments("storage list", null)]
	[Arguments("global", null)]
	public async Task Records_with_inheritance_and_required_members_bind(string args, string? expected) =>
		(await RunAsync(
			Records,
			"""
			app.UseGlobalOptions<Globals>();
			app.Map("global", Handlers.Global);
			app.MapNamespace("storage", "s", g => { g.UseNamespaceOptions<Storage>(); g.Map("list", Handlers.List); });
			""",
			args
		)).Should().Be(expected);

	[Test]
	[Arguments("InitOnly", "Init", "run", "d")]
	[Arguments("InitOnly", "Init", "run --name n", "n")]
	[Arguments("NeedsName", "Needs", "--name n run", "n")]
	public async Task Init_only_and_required_properties_bind(string type, string handler, string args, string expected) =>
		(await RunAsync(Records, $"""app.UseGlobalOptions<{type}>(); app.Map("run", Handlers.{handler});""", args)).Should().Be(expected);

	private const string Variables =
		"""
		public enum Mode { Fast, [EnumValue("slow-mo")] Slow }
		public class Options { [Env("ARGH_SCOPE_LEVEL")] public int Level { get; set; } = 1; [Env("ARGH_SCOPE_MODE")] public Mode Mode { get; set; } = Mode.Fast; }
		public class DeployOptions : Options { }

		public static class Handlers
		{
			public static string Result = "";
			public static void Run(Options o) => Result = $"{o.Level} {o.Mode}";
			public static void Deploy([AsParameters] DeployOptions o) => Result = $"{o.Level} {o.Mode}";
		}
		""";

	[Test]
	[NotInParallel("ARGH_SCOPE")]
	[Arguments("run", "5", "slow-mo", "5 Slow")]
	[Arguments("--level 3 run", "5", null, "3 Fast")]
	[Arguments("run --level 3", "5", null, "3 Fast")]
	[Arguments("--level 3 deploy", "5", null, "3 Fast")]
	[Arguments("--level 3 run", "x", null, "3 Fast")]
	[Arguments("run", "x", null, null)]
	[Arguments("run --mode slow-mo", null, null, "1 Slow")]
	[Arguments("--mode slow-mo run", null, null, "1 Slow")]
	public async Task The_command_line_wins_over_the_variable_wherever_the_option_is_given(string args, string? level, string? mode, string? expected)
	{
		Environment.SetEnvironmentVariable("ARGH_SCOPE_LEVEL", level);
		Environment.SetEnvironmentVariable("ARGH_SCOPE_MODE", mode);
		try
		{
			(await RunAsync(
				Variables,
				"""app.UseGlobalOptions<Options>(); app.Map("run", Handlers.Run); app.Map("deploy", Handlers.Deploy);""",
				args
			)).Should().Be(expected);
		}
		finally
		{
			Environment.SetEnvironmentVariable("ARGH_SCOPE_LEVEL", null);
			Environment.SetEnvironmentVariable("ARGH_SCOPE_MODE", null);
		}
	}

	private const string Shared =
		"""
		public class Options { public int Level { get; set; } = 1; public bool Dry { get; set; } }
		public class ZoneOptions : Options { public string Zone { get; set; } = "none"; }

		public static class Handlers
		{
			public static string Result = "";
			public static void Run(Options o) => Result = $"{o.Level} {o.Dry}";
			public static void RunZone(ZoneOptions o) => Result = $"{o.Level} {o.Dry} {o.Zone}";
		}
		""";

	[Test]
	[Arguments("a run --level 2", "2 False")]
	[Arguments("--dry b --level 3 inner run", "3 True")]
	[Arguments("b --level 3 inner --dry run", "3 True")]
	[Arguments("b --level 3 inner --level 4 run", "4 False")]
	public async Task Scopes_can_share_an_options_type(string args, string expected) =>
		(await RunAsync(
			Shared,
			"""
			app.UseGlobalOptions<Options>();
			app.MapNamespace("a", "a", g => { g.UseNamespaceOptions<Options>(); g.Map("run", Handlers.Run); });
			app.MapNamespace("b", "b", g =>
			{
				g.UseNamespaceOptions<Options>();
				g.MapNamespace("inner", "i", i => { i.UseNamespaceOptions<Options>(); i.Map("run", Handlers.Run); });
			});
			""",
			args
		)).Should().Be(expected);

	[Test]
	[Arguments("--dry plain --level 3 run", "3 True")]
	[Arguments("plain --level 3 inner --dry run", "3 True")]
	[Arguments("plain --level=3 inner --level 4 run --dry", "4 True")]
	[Arguments("plain --level x run", null)]
	[Arguments("plain --bogus run", null)]
	[Arguments("own --level 3 --zone z inner --zone y --dry run", "3 True y")]
	public async Task A_namespace_without_options_takes_those_of_the_enclosing_scope(string args, string? expected) =>
		(await RunAsync(
			Shared,
			"""
			app.UseGlobalOptions<Options>();
			app.MapNamespace("plain", "p", g => { g.Map("run", Handlers.Run); g.MapNamespace("inner", "i", i => i.Map("run", Handlers.Run)); });
			app.MapNamespace("own", "o", g =>
			{
				g.UseNamespaceOptions<ZoneOptions>();
				g.MapNamespace("inner", "i", i => i.Map("run", Handlers.RunZone));
			});
			""",
			args
		)).Should().Be(expected);

	private const string Defaults =
		"""
		public class Globals { public bool Verbose { get; set; } }
		public class Storage : Globals { public string Zone { get; set; } = "none"; }
		public struct Format { public object? Value { get; } public Format(Json value) => Value = value; public Format(Csv value) => Value = value; }
		public record Json(int Indent = 2);
		public record Csv(string Separator = ",");

		public static class Handlers
		{
			public static string Result = "";
			/// <param name="output">-o, --out, Output</param>
			public static void Root(Globals g, [Argument] string path = ".", string? output = null, bool? dry = null) => Result = $"{path} {output} {dry} {g.Verbose}";
			/// <param name="output">-o, --out, Output</param>
			public static void List(Storage s, [Argument] string path = ".", string? output = null) => Result = $"{path} {output} {s.Zone} {s.Verbose}";
			public static void Convert(Globals g, Format format) => Result = $"{format.Value} {g.Verbose}";
			public static void Build(Globals g) => Result = "build";
		}
		""";

	[Test]
	[Arguments("--out o src", "src o  False")]
	[Arguments("--out=o", ". o  False")]
	[Arguments("-o o src", "src o  False")]
	[Arguments("--no-dry src", "src  False False")]
	[Arguments("--verbose --out o src", "src o  True")]
	[Arguments("--out o --verbose src", "src o  True")]
	[Arguments("--verbose build", "build")]
	[Arguments("--bogus src", null)]
	[Arguments("storage --out o src", "src o none False")]
	[Arguments("--verbose storage --zone z -o o src", "src o z True")]
	[Arguments("storage --out o --zone z", ". o z False")]
	[Arguments("storage --bogus", null)]
	[Arguments("plain --verbose build", "build")]
	[Arguments("plain --out o build", null)]
	[Arguments("defaults --verbose --out o src", "src o  True")]
	[Arguments("defaults --out o --verbose src", "src o  True")]
	[Arguments("defaults --verbose build", "build")]
	public async Task A_default_command_takes_its_flags_in_front_of_its_arguments(string args, string? expected) =>
		(await RunAsync(
			Defaults,
			"""
			app.UseGlobalOptions<Globals>();
			app.MapRoot(Handlers.Root);
			app.Map("build", Handlers.Build);
			app.MapNamespace("storage", "s", g => { g.UseNamespaceOptions<Storage>(); g.MapRoot(Handlers.List); });
			app.MapNamespace("plain", "p", g => g.Map("build", Handlers.Build));
			app.MapNamespace("defaults", "d", g => { g.MapRoot(Handlers.Root); g.Map("build", Handlers.Build); });
			""",
			args
		)).Should().Be(expected);

	[Test]
	[Arguments("--format json --json-indent 4", "Json { Indent = 4 } False")]
	[Arguments("--csv-separator ; --format csv --verbose", "Csv { Separator = ; } True")]
	public async Task A_default_command_takes_the_flags_of_a_union(string args, string expected) =>
		(await RunAsync(Defaults, "app.UseGlobalOptions<Globals>(); app.MapRoot(Handlers.Convert);", args)).Should().Be(expected);

	/// <summary>The handler's <c>Result</c>, or null when the command line was rejected.</summary>
	/// <param name="register">Also calls the registration methods, which lambdas need. They are process-wide, so don't run such tests in parallel.</param>
	internal static async Task<string?> RunAsync(string types, string registration, string args, bool register = false)
	{
		var source =
			$$"""
			using System;
			using Nullean.Argh;
			using Nullean.Argh.Builder;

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
			""";

		var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Append(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location)
			.Append(typeof(ArghApp).Assembly.Location)
			.Distinct()
			.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p));
		var compilation = CSharpCompilation.Create(
			"App" + Guid.NewGuid().ToString("N"),
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: "App.cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

		CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
		output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

		using var stream = new MemoryStream();
		output.Emit(stream).Success.Should().BeTrue();
		var assembly = System.Reflection.Assembly.Load(stream.ToArray());
		if (register)
			assembly.GetType("App.CliRegistration")!.GetMethod("Configure")!.Invoke(null, [new Nullean.Argh.Builder.ArghBuilder()]);
		var runAsync =
			assembly
				.GetTypes()
				.Single(static t => t.Name.StartsWith("ArghGenerated", StringComparison.Ordinal) && t.GetMethod("RunAsync") is not null)
				.GetMethod("RunAsync")!;
		var exitCode = await (Task<int>)runAsync.Invoke(null, [args.Split(' ')])!;
		return exitCode == 0 ? (string)assembly.GetType("App.Handlers")!.GetField("Result")!.GetValue(null)! : null;
	}
}
