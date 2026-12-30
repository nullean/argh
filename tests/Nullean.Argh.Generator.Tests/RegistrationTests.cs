using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Nullean.Argh.Builder;

namespace Nullean.Argh.Generator.Tests;

/// <summary>Compiles, and mostly runs, small apps: which registrations work, and what is reported for the others.</summary>
public class RegistrationTests
{
	private const string Types =
		"""
		public static class Names { public const string Deploy = "deploy"; public const string Old = "old"; public static string Variable = "x"; }

		public static class Handlers
		{
			public static string Result = "";
			public static void A() => Result = "a";
			public static void B() => Result = "b";
			public static void Misplaced(string name, [Argument] string who) { }
			public static Action Make() => A;

			/// <param name="first">--label, One.</param>
			/// <param name="second">--label, Two.</param>
			public static void SameLabel(string first, string second) { }
			/// <param name="b">--name, B.</param>
			public static void DocLikeParameter(string name, string b) { }
			/// <param name="host">-h, --host, The host.</param>
			public static void ShortHelp(string host) { }
			/// <param name="host">--host, --help, The host.</param>
			public static void AliasHelp(string host) { }
			public static void LongHelp(string help = "") { }
			/// <param name="u">--u=5 is good</param>
			/// <param name="v">--v is good</param>
			public static void Prose(int u = 0, int v = 0) => Result = $"{u} {v}";
			public static void Under(int Max_Size = 0) => Result = $"{Max_Size}";
		}

		file static class FileLocal { public static void Run() { } }
		public class Misplaced { public void Run(string name, [Argument] string who) { } }
		public class Commands { public void Run() => Handlers.Result = "run"; }
		public class Default { [DefaultCommand] public void Start() { } }
		public class Aliased { [Alias("--help")] [Shortcut("--l")] public void Run() { } }
		public class Under_Score { public void Foo_Bar() => Handlers.Result = "foo"; }
		[NamespaceSegment("store")] public class Store { public void Run() => Handlers.Result = "store"; }
		public record Rec { public int N { get; init; } = 1; public void Run() => Handlers.Result = $"rec {N}"; }

		/// <summary>The summary of Documented.</summary>
		/// <remarks>The remarks of Documented.</remarks>
		public class Documented { public void Run() { } }

		public class HelpOptions
		{
			/// <summary>-h, --host, The host.</summary>
			public string? Host { get; set; }
		}
		public class Extra { public int Size { get; set; } }
		public class Outer : Nullean.Argh.Middleware.ICommandMiddleware
		{
			public async System.Threading.Tasks.ValueTask InvokeAsync(
				Nullean.Argh.Middleware.CommandContext context,
				Nullean.Argh.Middleware.CommandMiddlewareDelegate next
			) { await next(context); Handlers.Result += " outer"; }
		}
		public class Inside : Nullean.Argh.Middleware.ICommandMiddleware
		{
			public async System.Threading.Tasks.ValueTask InvokeAsync(
				Nullean.Argh.Middleware.CommandContext context,
				Nullean.Argh.Middleware.CommandMiddlewareDelegate next
			) { await next(context); Handlers.Result += " inside"; }
		}

		public class Plugin { }
		public static class Extensions
		{
			public static void MapNamespace(this IArghBuilder app, Plugin plugin) { }
			public static void MapNamespace<T>(this IArghBuilder app, int order) { }
		}
		""";

	[Test]
	[Arguments("app.MapNamespace<Misplaced>(\"n\");")]
	[Arguments("app.MapNamespace<Misplaced>(\"n\", (IArghBuilder g) => g.Map(\"a\", Handlers.A));")]
	[Arguments("app.MapRoot(Handlers.Misplaced);")]
	public void Every_registration_reports_the_problems_of_its_handlers(string registration) =>
		Diagnose(registration).Should().ContainSingle().Which.Should().StartWith("AGH0003 ");

	[Test]
	[Arguments("app.Map(Names.Deploy, Handlers.A);", "deploy", "a")]
	[Arguments("app.Map(\"de\" + \"ploy\", Handlers.A);", "deploy", "a")]
	[Arguments("app.MapNamespace(Names.Deploy, \"d\", g => g.Map(\"a\", Handlers.A));", "deploy a", "a")]
	[Arguments("app.MapNamespace<Commands>(Names.Deploy, (IArghBuilder g) => g.Map(\"a\", Handlers.A));", "deploy a", "a")]
	[Arguments("app.Map(\"a\", Handlers.A); app.MapAlias(Names.Old, \"a\");", "old", "a")]
	public async Task Names_can_be_constants(string registration, string args, string expected) => (await RunAsync(registration, args)).Should().Be(expected);

	[Test]
	[Arguments("app.UseCliDescription(Names.Deploy + \" things\");", "\"deploy things\"")]
	[Arguments("app.UseSchemaVersion(Names.Deploy + \" 7\");", "\"deploy 7\"")]
	[Arguments("app.UseEnvironmentPrefix(Names.Deploy + \"_\");", "\"deploy_VERBOSE\"")]
	public void Settings_can_be_constants(string setting, string expected)
	{
		var (_, sources, diagnostics) = Generate(setting + " app.Map(\"a\", (bool verbose) => { });");

		diagnostics.Should().BeEmpty();
		sources.Should().Contain(expected);
	}

	[Test]
	[Arguments("app.Map(Names.Variable, Handlers.A);", "AGH0050 Names.Variable")]
	[Arguments("app.Map(\"\", Handlers.A);", "AGH0050 \"\"")]
	[Arguments("app.MapNamespace(Names.Variable, \"d\", g => g.Map(\"a\", Handlers.A));", "AGH0050 Names.Variable")]
	[Arguments("app.MapNamespace<Commands>(Names.Variable);", "AGH0050 Names.Variable")]
	[Arguments("app.MapAlias(Names.Variable, \"b\");", "AGH0050 Names.Variable")]
	[Arguments("app.MapShortcut(\"x\", Names.Variable);", "AGH0050 Names.Variable")]
	[Arguments("void Configure(IArghBuilder g) => g.Map(\"a\", Handlers.A); app.MapNamespace(\"n\", \"d\", Configure);", "AGH0051 Configure")]
	[Arguments("app.MapNamespace(\"n\", Names.Variable, g => g.Map(\"a\", Handlers.A));", "AGH0015 Names.Variable")]
	[Arguments("app.UseCliDescription(Names.Variable);", "AGH0015 Names.Variable")]
	[Arguments("app.UseSchemaVersion(Names.Variable);", "AGH0015 Names.Variable")]
	[Arguments("app.UseEnvironmentPrefix(Names.Variable);", "AGH0015 Names.Variable")]
	[Arguments("app.MapNamespace<Commands>(g => g.Map(\"a\", Handlers.A));", "AGH0017 MapNamespace<Commands>")]
	public void What_cannot_be_read_at_build_time_is_reported(string registration, string expected) =>
		Diagnose("app.Map(\"b\", Handlers.B); " + registration).Should().Equal(expected);

	[Test]
	[Arguments("void Local() { } app.Map(\"x\", Local);", "Local")]
	[Arguments("app.Map(\"x\", delegate (int n) { });", "delegate (int n) { }")]
	[Arguments("Action handler = Handlers.A; app.Map(\"x\", handler);", "handler")]
	[Arguments("app.Map(\"x\", Handlers.Make());", "Handlers.Make()")]
	[Arguments("app.Map(\"x\", Hidden);", "Hidden")]
	[Arguments("app.Map(\"x\", Inner.Run);", "Inner.Run")]
	[Arguments("app.Map(\"x\", FileLocal.Run);", "FileLocal.Run")]
	[Arguments("app.MapRoot(Hidden);", "Hidden")]
	[Arguments("app.MapRoot(Handlers.Make());", "Handlers.Make()")]
	public void Handler_the_generated_code_cannot_call_is_reported(string registration, string expected) =>
		Diagnose(registration).Should().Equal("AGH0002 " + expected);

	[Test]
	[Arguments("app.MapNamespace(new Plugin());")]
	[Arguments("app.MapNamespace<Plugin>(1);")]
	public void Own_extension_method_with_a_name_of_argh_is_not_reported(string registration) => Diagnose(registration).Should().BeEmpty();

	[Test]
	public void Private_rewrite_is_reported() =>
		Diagnose("app.Map(\"b\", Handlers.B); app.MapAlias(\"old\", \"b\", HiddenRewrite);").Should().Equal("AGH0040 MapAlias");

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task Methods_the_compiler_adds_to_a_record_are_not_commands(bool fromReference)
	{
		var (result, sources) = fromReference
			? await RunWithLibraryAsync(
				"app.Map<Library.Rec>();",
				"run",
				"namespace Library { public record Rec { public static string Result = \"\"; public void Run() => Result = \"rec 1\"; } }"
			)
			: (await RunAsync("app.Map<Rec>();", "run"), Generate("app.Map<Rec>();").Sources);

		result.Should().Be("rec 1");
		sources.Should().NotContain("\"equals\"").And.NotContain("\"to-string\"");
	}

	[Test]
	public void Duplicate_command_is_reported_and_left_out() => Diagnose("app.Map(\"d\", Handlers.A); app.Map(\"D\", Handlers.B);").Should().Equal("AGH0027 B");

	[Test]
	public void Duplicate_lambda_is_reported_at_its_registration() =>
		Diagnose("app.Map(\"d\", Handlers.A); app.Map(\"d\", () => { });").Should().Equal("AGH0027 Map");

	[Test]
	[Arguments("app.Map(\"x\", Handlers.A); app.MapNamespace(\"x\", \"d\", g => g.Map(\"b\", Handlers.B));", "AGH0052 MapNamespace")]
	[Arguments("app.MapNamespace<Commands>(\"n\", (IArghBuilder g) => g.MapNamespace<Default>(\"RUN\"));", "AGH0052 MapNamespace<Default>")]
	public void Command_and_namespace_with_one_name_are_reported(string registration, string expected) => Diagnose(registration).Should().Equal(expected);

	[Test]
	[Arguments("app.Map(\"x\", Handlers.SameLabel);")]
	[Arguments("app.Map(\"x\", Handlers.DocLikeParameter);")]
	[Arguments("app.MapRoot(Handlers.SameLabel);")]
	public void Flag_names_from_docs_that_clash_are_reported(string registration) =>
		Diagnose(registration).Should().ContainSingle().Which.Should().StartWith("AGH0007 ");

	[Test]
	[Arguments("app.Map(\"x\", (string userName, string UserName) => { });", "AGH0007")]
	[Arguments("app.MapRoot((string userName, string UserName) => { });", "AGH0007")]
	[Arguments("app.Map(\"x\", (string help) => { });", "AGH0054")]
	[Arguments("app.Map(\"x\", (string name, [Argument] string who) => { });", "AGH0003")]
	public void Lambda_is_checked_like_a_method(string registration, string id) =>
		Generate(registration).Diagnostics.Should().ContainSingle().Which.Id.Should().Be(id);

	[Test]
	[Arguments("app.Map(\"x\", Handlers.ShortHelp);", "'-h'")]
	[Arguments("app.Map(\"x\", Handlers.AliasHelp);", "'--help'")]
	[Arguments("app.Map(\"x\", Handlers.LongHelp);", "'--help'")]
	[Arguments("app.UseGlobalOptions<HelpOptions>(); app.Map(\"x\", () => { });", "'-h'")]
	public void Flag_that_can_only_show_help_is_reported(string registration, string flag)
	{
		var diagnostic = Generate(registration).Diagnostics.Should().ContainSingle().Subject;

		diagnostic.Id.Should().Be("AGH0054");
		diagnostic.GetMessage().Should().StartWith(flag);
	}

	[Test]
	[Arguments("app.Map(\"--help\", Handlers.A);", "AGH0013")]
	[Arguments("app.Map(\"--version\", Handlers.A);", "AGH0013")]
	[Arguments("app.Map(\"__schema\", Handlers.A);", "AGH0013")]
	[Arguments("app.Map(\"__complete\", Handlers.A);", "AGH0013")]
	[Arguments("app.Map(\"__completion\", Handlers.A);", "AGH0013")]
	[Arguments("app.Map(\"__powershell-module\", Handlers.A);", "AGH0013")]
	[Arguments("app.Map(\"__argh_root\", Handlers.A);", "AGH0013")]
	[Arguments("app.MapNamespace(\"__schema\", \"d\", g => g.Map(\"a\", Handlers.A));", "AGH0013")]
	[Arguments("app.MapNamespace(\"n\", \"d\", g => g.Map(\"-h\", Handlers.A));", "AGH0013")]
	[Arguments("app.Map(\"a\", Handlers.A); app.MapAlias(\"__schema\", \"a\");", "AGH0013")]
	[Arguments("app.Map<Aliased>();", "AGH0013 AGH0053")]
	[Arguments("app.Map(\"-x\", Handlers.A);", "AGH0053")]
	[Arguments("app.Map(\"has space\", Handlers.A);", "AGH0053")]
	[Arguments("app.MapNamespace<Commands>(\"has space\");", "AGH0053")]
	public void Name_that_cannot_be_used_or_typed_is_reported(string registration, string ids) =>
		Generate(registration).Diagnostics.Select(d => d.Id).Should().BeEquivalentTo(ids.Split(' '));

	[Test]
	public async Task Prose_that_starts_with_dashes_is_not_a_flag_name() =>
		(await RunAsync("app.Map(\"x\", Handlers.Prose);", "x --u 1 --v 2")).Should().Be("1 2");

	[Test]
	public void Namespace_name_that_differs_from_the_attribute_is_reported() =>
		Diagnose("app.MapNamespace<Store>(\"other\");").Should().Equal("AGH0018 \"other\"");

	[Test]
	public void Namespace_keeps_its_docs_when_the_callback_adds_a_type() =>
		Generate("app.MapNamespace<Documented>(\"n\", (IArghBuilder g) => g.Map<Default>());").Sources.Should().Contain("The remarks of Documented.");

	[Test]
	[Arguments("app.Map(\"new\", Handlers.A); app.MapAlias(target: \"new\", alias: \"old\");", "old", "a")]
	[Arguments("app.Map(\"new\", Handlers.A); app.MapShortcut(target: \"new\", shortcut: \"old\");", "old", "a")]
	[Arguments("app.Map(handler: Handlers.A, name: \"new\");", "new", "a")]
	[Arguments("app.MapNamespace(configure: g => g.Map(\"a\", Handlers.A), description: \"d\", name: \"n\");", "n a", "a")]
	public async Task Named_arguments_can_be_in_any_order(string registration, string args, string expected) =>
		(await RunAsync(registration, args)).Should().Be(expected);

	[Test]
	[Arguments("app.MapAndRootAlias<Commands>(); app.MapRoot(Handlers.A);", "AGH0010 MapRoot")]
	[Arguments("app.MapAndRootAlias<Commands>(); app.Map<Default>();", "AGH0010 Start")]
	public void Default_handler_after_a_root_alias_is_reported(string registration, string expected) => Diagnose(registration).Should().Equal(expected);

	[Test]
	[Arguments("app.UseMiddleware<Outer>(); app.UseMiddleware<Inside>(); app.Map(\"a\", Handlers.A);", "a")]
	[Arguments("app.UseMiddleware<Outer>().UseMiddleware<Inside>().Map(\"a\", Handlers.A);", "a")]
	[Arguments("app.MapNamespace(\"n\", \"d\", g => g.Map(\"a\", Handlers.A).Map(\"b\", Handlers.B)).UseMiddleware<Outer>().UseMiddleware<Inside>();", "n a")]
	public async Task Chained_calls_register_in_order(string registration, string args) => (await RunAsync(registration, args)).Should().Be("a inside outer");

	[Test]
	[Arguments("app.UseMiddleware<Outer>(); app.Map(\"b\", Handlers.B); app.MapNamespace(\"n\", \"d\", g => { g.Map(\"a\", Handlers.A); g.UseMiddleware<Inside>(); });", "n a", "a inside outer")]
	[Arguments("app.Map(\"a\", Handlers.A); app.MapNamespace(\"n\", \"d\", g => { g.UseMiddleware<Inside>(); g.Map(\"a\", Handlers.A); });", "a", "a")]
	[Arguments("app.MapNamespace(\"m\", \"d\", g => g.Map(\"a\", Handlers.A)); app.MapNamespace(\"n\", \"d\", g => { g.UseMiddleware<Inside>(); g.Map(\"a\", Handlers.A); });", "m a", "a")]
	[Arguments("app.MapNamespace(\"n\", \"d\", g => { g.UseMiddleware<Outer>(); g.UseMiddleware<Inside>(); g.MapRoot(Handlers.A); g.Map(\"b\", Handlers.B); });", "n", "a inside outer")]
	[Arguments("app.MapNamespace(\"n\", \"d\", g => { g.UseMiddleware<Outer>(); g.MapNamespace(\"m\", \"d\", h => { h.UseMiddleware<Inside>(); h.Map(\"a\", Handlers.A); }); });", "n m a", "a inside outer")]
	[Arguments("app.MapNamespace<Commands>(\"n\", (IArghNamespaceBuilder g) => g.UseMiddleware<Inside>());", "n run", "run inside")]
	public async Task Middleware_of_a_namespace_runs_for_its_commands(string registration, string args, string expected) =>
		(await RunAsync(registration, args)).Should().Be(expected);

	[Test]
	public void The_first_of_two_chained_commands_is_kept() => Diagnose("app.Map(\"d\", Handlers.A).Map(\"D\", Handlers.B);").Should().Equal("AGH0027 B");

	[Test]
	[Arguments("app.Map<Under_Score>();", "foo_bar", "foo")]
	[Arguments("app.Map(\"x\", Handlers.Under);", "x --max_size 3", "3")]
	public async Task Underscore_already_separates_words(string registration, string args, string expected) =>
		(await RunAsync(registration, args)).Should().Be(expected);

	[Test]
	[Arguments("app.MapNamespace(\"n\", \"d\", g => { g.UseNamespaceOptions<Extra>(); g.Map(\"a\", () => { }); });", "AGH0005 UseNamespaceOptions<Extra>")]
	[Arguments("app.UseNamespaceOptions<Extra>(); app.Map(\"a\", Handlers.A);", "AGH0005 UseNamespaceOptions<Extra>")]
	[Arguments("app.UseMiddleware((c, next) => next(c)); app.Map(\"a\", Handlers.A);", "AGH0006 UseMiddleware")]
	[Arguments("app.MapNamespace(\"n\", \"d\", g => { g.UseMiddleware((c, next) => next(c)); g.Map(\"a\", Handlers.A); });", "AGH0006 UseMiddleware")]
	[Arguments("app.MapRoot(Handlers.A); app.MapRoot(Handlers.B);", "AGH0010 MapRoot")]
	[Arguments("app.Map(\"a\", Handlers.A); app.MapAlias(\"old\", \"missing\");", "AGH0038 MapAlias")]
	[Arguments("app.Map(\"a\", Handlers.A); app.MapAlias(\"a\", \"a\");", "AGH0039 MapAlias")]
	[Arguments("app.Map(\"a\", Handlers.A); app.MapAlias(\"old\", \"a\", a => a);", "AGH0040 MapAlias")]
	public void Diagnostic_points_at_the_call(string registration, string expected) => Diagnose(registration).Should().Equal(expected);

	/// <summary>A type that wraps a builder passes on names and handlers it doesn't know. The calls on the wrapper are the registrations.</summary>
	[Test]
	public async Task Wrapped_builder_reports_nothing()
	{
		const string wrapper =
			"""
			public class Wrapper(IArghBuilder inner) : IArghBuilder
			{
				public IArghBuilder Map(string name, Delegate handler) { inner.Map(name, handler); return this; }
				public IArghBuilder MapRoot(Delegate handler) { inner.MapRoot(handler); return this; }
				public IArghBuilder MapNamespace(string name, string description, Action<IArghBuilder> configure) { inner.MapNamespace(name, description, configure); return this; }
				public IArghBuilder MapNamespace<T>(string name) where T : class { inner.MapNamespace<T>(name); return this; }
				public IArghBuilder MapNamespace<T>(string name, Action<IArghBuilder> configure) where T : class { inner.MapNamespace<T>(name, configure); return this; }
				public IArghBuilder MapNamespace<T>(string name, Action<IArghNamespaceBuilder> configure) where T : class { inner.MapNamespace<T>(name, configure); return this; }
				public IArghBuilder MapNamespace<T>(Action<IArghNamespaceBuilder> configure) where T : class { inner.MapNamespace<T>(configure); return this; }
				public IArghBuilder UseGlobalOptions<T>() where T : class { inner.UseGlobalOptions<T>(); return this; }
				public IArghBuilder UseNamespaceOptions<T>() where T : class { inner.UseNamespaceOptions<T>(); return this; }
				public IArghBuilder Map<T>() where T : class { inner.Map<T>(); return this; }
				public IArghBuilder MapAndRootAlias<T>() where T : class { inner.MapAndRootAlias<T>(); return this; }
				public IArghBuilder UseMiddleware(Func<Nullean.Argh.Middleware.CommandContext, Nullean.Argh.Middleware.CommandMiddlewareDelegate, System.Threading.Tasks.ValueTask> m) => this;
				public IArghBuilder UseMiddleware<T>() where T : Nullean.Argh.Middleware.ICommandMiddleware { inner.UseMiddleware<T>(); return this; }
				public System.Threading.Tasks.Task<int> RunAsync(string[] args) => inner.RunAsync(args);
			}
			""";

		(await RunAsync("new Wrapper(app).Map(\"deploy\", Handlers.A);", "deploy", types: Types + wrapper)).Should().Be("a");
	}

	/// <summary>The diagnostics of the generator, each with the code it underlines, and any errors in the generated code.</summary>
	private static string[] Diagnose(string registration)
	{
		var (output, _, diagnostics) = Generate(registration);
		var errors = output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error);
		return diagnostics.Select(static d => d.Id + " " + Underlined(d.Location)).Concat(errors.Select(static d => d.ToString())).ToArray();

		static string Underlined(Location location) => location.SourceTree?.GetText().ToString(location.SourceSpan) ?? "(nothing)";
	}

	private static async Task<string?> RunAsync(string registration, string args, string types = Types)
	{
		var (output, _, diagnostics) = Generate(registration, types);
		diagnostics.Should().BeEmpty();
		return await RunAsync(output, "App.Handlers", args);
	}

	/// <summary>Like <see cref="RunAsync(string, string, string)"/>, with the handler in a library that is only available as metadata.</summary>
	private static async Task<(string? Result, string Sources)> RunWithLibraryAsync(
		string registration,
		string args,
		string library,
		string handlerType = "Library.Rec"
	)
	{
		var compiled = Compile("Library" + Guid.NewGuid().ToString("N"), library);
		using var stream = new MemoryStream();
		compiled.Emit(stream).Success.Should().BeTrue();
		stream.Position = 0;
		// where the app finds it: Assembly.Load(byte[]) gives each assembly a context of its own
		System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromStream(stream);
		var (output, sources, diagnostics) = Generate(registration, reference: MetadataReference.CreateFromImage(stream.ToArray()));
		diagnostics.Should().BeEmpty();
		return (await RunAsync(output, handlerType, args), sources);
	}

	/// <summary>The <c>Result</c> of <paramref name="handlerType"/>, or null when the command line was rejected.</summary>
	private static async Task<string?> RunAsync(Compilation output, string handlerType, string args)
	{
		using var stream = new MemoryStream();
		var emitted = output.Emit(stream);
		emitted.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
		var assembly = System.Reflection.Assembly.Load(stream.ToArray());
		var runAsync =
			assembly
				.GetTypes()
				.Single(static t => t.Name.StartsWith("ArghGenerated", StringComparison.Ordinal) && t.GetMethod("RunAsync") is not null)
				.GetMethod("RunAsync")!;
		var exitCode = await (Task<int>)runAsync.Invoke(null, [args.Split(' ')])!;
		if (exitCode != 0)
			return null;
		var handlers = assembly.GetType(handlerType) ??
			AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(handlerType)).Last(static t => t is not null)!;
		return (string)handlers.GetField("Result")!.GetValue(null)!;
	}

	private static (Compilation Output, string Sources, Diagnostic[] Diagnostics) Generate(
		string registration,
		string types = Types,
		MetadataReference? reference = null
	)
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
					private static class Inner { public static void Run() { } }
					private static void Hidden() { }
					private static string[] HiddenRewrite(string[] args) => args;

					public static void Configure(IArghRootBuilder app)
					{
						{{registration}}
					}
				}
			}
			""";
		var compilation = Compile("App" + Guid.NewGuid().ToString("N"), source, reference);
		compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

		var driver = CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
		var sources = string.Concat(driver.GetRunResult().GeneratedTrees.Select(static t => t.ToString()));
		return (output, sources, [.. diagnostics]);
	}

	private static CSharpCompilation Compile(string name, string source, MetadataReference? reference = null)
	{
		var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Append(typeof(IArghBuilder).Assembly.Location)
			.Append(typeof(ArghApp).Assembly.Location)
			.Distinct()
			.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p));
		return CSharpCompilation.Create(
			name,
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), path: "App.cs")],
			reference is null ? references : references.Append(reference),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);
	}
}
