using AwesomeAssertions;

namespace Nullean.Argh.Generator.Tests;

/// <summary>The types that parameters and members may have: each app compiles and binds, or gets an AGH error.</summary>
public class TypeSupportTests
{
	private const string Map = """app.Map("run", Handlers.Run);""";

	private static string Handler(string parameters, string result, string types = "") =>
		$$"""
		{{types}}

		public static class Handlers
		{
			public static string Result = "";
			public static string List<T>(IEnumerable<T>? values) => values is null ? "null" : string.Join(",", values);
			public static void Run({{parameters}}) => Result = $"{{result}}";
		}
		""";

	private static async Task ShouldBind(string types, string args, string? expected, string registration = Map, string? library = null) =>
		(await GeneratedApp.RunAsync(types, registration, args.Split(' '), library)).Should().Be(expected);

	private const string Defaults =
		"""
		public enum Mode { Fast, Slow }
		public class Options
		{
			public string[] Tags { get; set; } = ["a", "b"];
			public List<int> Ids { get; init; } = new() { 1 };
			public TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(3);
			public string Name { get; set; } = string.Empty + "n";
			public Mode Mode { get; set; } = Enum.Parse<Mode>("Slow");
			public Uri Site { get; set; } = new("https://a.b/");
			public DateOnly Day = new(2026, 1, 2);
		}
		public record Sized(int Width = 1) { public int Height { get; init; } = Math.Max(2, 3); }
		public record Named(string Name) { public string Title { get; init; } = string.Concat("t", "u"); }
		""";

	private const string DefaultsResult = "{List(o.Tags)} {List(o.Ids)} {o.Wait} {o.Name} {o.Mode} {o.Site} {o.Day:yyyy-MM-dd}";

	[Test]
	[Arguments("run", "a,b 1 00:00:03 n Slow https://a.b/ 2026-01-02")]
	[Arguments("run --tags c --ids 4 --ids 5 --wait 5s --name m --mode fast --site https://c.d/ --day 2027-01-02", "c 4,5 00:00:05 m Fast https://c.d/ 2027-01-02")]
	public async Task Any_initializer_of_an_option_is_its_default(string args, string expected) =>
		await ShouldBind(Handler("Options o", DefaultsResult, Defaults), args, expected, "app.UseGlobalOptions<Options>(); " + Map);

	[Test]
	[Arguments("run", "a,b 1 00:00:03 n Slow https://a.b/")]
	[Arguments("run --site=", "a,b 1 00:00:03 n Slow https://a.b/")]
	[Arguments("run --tags c --ids 4 --wait 5s --name m --mode fast --site https://c.d/", "c 4 00:00:05 m Fast https://c.d/")]
	public async Task Any_initializer_of_a_member_is_its_default(string args, string expected) =>
		await ShouldBind(Handler("[AsParameters] Options o", DefaultsResult.Replace(" {o.Day:yyyy-MM-dd}", ""), Defaults), args, expected);

	[Test]
	[Arguments("Sized", "{o.Width} {o.Height}", "run", "1 3")]
	[Arguments("Sized", "{o.Width} {o.Height}", "run --width 4 --height 5", "4 5")]
	[Arguments("Named", "{o.Name} {o.Title}", "run --name n", "n tu")]
	[Arguments("Named", "{o.Name} {o.Title}", "run", null)]
	public async Task An_initializer_in_a_record_is_a_default(string type, string result, string args, string? expected)
	{
		await ShouldBind(Handler($"[AsParameters] {type} o", result, Defaults), args, expected);
		await ShouldBind(Handler($"{type} o", result, Defaults), args, expected, $"app.UseGlobalOptions<{type}>(); " + Map);
	}

	private const string Dependent =
		"""
		public record Trimmed(string Name) { public string Name { get; init; } = Name.Trim(); }
		public class Assigned(string name) { public string Name { get; set; } = name; }
		public class Optional(int n = 5) { public int N { get; set; } = n; }
		public record Greeting(string Name) { public string Text { get; init; } = "Hi " + Name; public int Length { get; init; } = Name.Length; }
		public class Strict
		{
			private string _name = "";
			public required string Name { get => _name; set => _name = value ?? throw new ArgumentNullException(nameof(value)); }
			public TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(3);
		}
		public class Late
		{
			[Argument] public TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(3);
			[Argument] public string Path { get; set; } = string.Concat("a", "b");
		}
		public record Pair(string Name) { public string Upper { get; init; } = Name.ToUpperInvariant(); }
		""";

	/// <summary>An initializer that isn't a literal runs with the values given on the command line.</summary>
	[Test]
	[Arguments("Trimmed", "{o.Name}", "run --name x", "x")]
	[Arguments("Trimmed", "{o.Name}", "run", null)]
	[Arguments("Greeting", "{o.Text} {o.Length}", "run --name bob", "Hi bob 3")]
	[Arguments("Greeting", "{o.Text} {o.Length}", "run --name bob --text t", "t 3")]
	[Arguments("Greeting", "{o.Text} {o.Length}", "run", null)]
	[Arguments("Strict", "{o.Name} {o.Wait}", "run --name x", "x 00:00:03")]
	[Arguments("Strict", "{o.Name} {o.Wait}", "run", null)]
	public async Task An_initializer_may_use_the_values_given(string type, string result, string args, string? expected)
	{
		await ShouldBind(Handler($"[AsParameters] {type} o", result, Dependent), args, expected);
		await ShouldBind(Handler($"{type} o", result, Dependent), args, expected, $"app.UseGlobalOptions<{type}>(); " + Map);
	}

	[Test]
	[Arguments("Assigned", "{o.Name}", "run", null)]
	[Arguments("Assigned", "{o.Name}", "run --name x", "x")]
	[Arguments("Optional", "{o.N}", "run", "5")]
	[Arguments("Optional", "{o.N}", "run --n 6", "6")]
	public async Task An_option_set_by_a_constructor_is_like_its_parameter(string type, string result, string args, string? expected) =>
		await ShouldBind(Handler($"{type} o", result, Dependent), args, expected, $"app.UseGlobalOptions<{type}>(); " + Map);

	private const string Inherited =
		"""
		public class Base
		{
			public virtual int Level { get; set; } = 1;
			public virtual TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(1);
			public int Size { get; set; } = 1;
		}
		public class Overrides : Base
		{
			public override int Level { get; set; } = 2;
			public override TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(2);
			public new string Size { get; set; } = "s";
		}
		public class Sets : Base { public Sets() { Level = 3; (Wait, Size) = (TimeSpan.FromSeconds(3), 3); } }
		public class Calls : Base { public Calls() => Prepare(); private void Prepare() => Level = Size = 4; }
		public class SetsOnly
		{
			public SetsOnly() { Name = "n"; On = true; Count = 5; }
			public string Name { get; set; }
			public bool On { get; set; }
			public int? Count { get; set; }
		}
		public record Positional(int Level = 1, string Name = "p");
		public record Passes(string Extra = "e") : Positional(6, "q");
		public class Guards { public Guards(string name) { ArgumentNullException.ThrowIfNull(name); Name = name; } public string Name { get; set; } public int Level { get; set; } = 7; }
		""";

	[Test]
	[Arguments("Overrides", "{o.Level} {o.Wait} {o.Size}", "run", "2 00:00:02 s")]
	[Arguments("Overrides", "{o.Level} {o.Wait} {o.Size}", "run --level 9 --wait 9s --size x", "9 00:00:09 x")]
	[Arguments("Sets", "{o.Level} {o.Wait} {o.Size}", "run", "3 00:00:03 3")]
	[Arguments("Sets", "{o.Level} {o.Wait} {o.Size}", "run --size 9", "3 00:00:03 9")]
	[Arguments("Calls", "{o.Level} {o.Wait} {o.Size}", "run", "4 00:00:01 4")]
	[Arguments("SetsOnly", "{o.Name} {o.On} {o.Count}", "run", "n True 5")]
	[Arguments("SetsOnly", "{o.Name} {o.On} {o.Count}", "run --name x --count 9", "x True 9")]
	[Arguments("Passes", "{o.Level} {o.Name} {o.Extra}", "run", "6 q e")]
	[Arguments("Passes", "{o.Level} {o.Name} {o.Extra}", "run --name x --extra y", "6 x y")]
	[Arguments("Guards", "{o.Name} {o.Level}", "run --name x", "x 7")]
	[Arguments("Guards", "{o.Name} {o.Level}", "run", null)]
	public async Task A_derived_type_or_a_constructor_may_change_a_default(string type, string result, string args, string? expected)
	{
		await ShouldBind(Handler($"[AsParameters] {type} o", result, Inherited), args, expected);
		await ShouldBind(Handler($"{type} o", result, Inherited), args, expected, $"app.UseGlobalOptions<{type}>(); " + Map);
	}

	[Test]
	[Arguments("Overrides", "[default: {((int)(2))", "[default: {((int)(1))")]
	[Arguments("Guards", "[default: {((int)(7))", "[default: {((int)(1))")]
	[Arguments("Sets", "--level", "[default: ")]
	public void Help_shows_the_default_of_the_derived_type(string type, string shown, string notShown) =>
		GeneratedApp.Source(Handler($"[AsParameters] {type} o", "", Inherited), Map).Should().Contain(shown).And.NotContain(notShown);

	[Test]
	[Arguments("", "1 00:00:01 a | 2 00:00:02 b | 2 00:00:02 c")]
	[Arguments("--level 9 --name x", "9 00:00:01 x | 9 00:00:02 x | 9 00:00:02 x")]
	[Arguments("--wait 9s", "1 00:00:09 a | 2 00:00:09 b | 2 00:00:09 c")]
	public async Task A_namespace_may_change_the_default_of_an_outer_option(string args, string expected)
	{
		const string types =
			"""
			public record Outer(string Name = "a") { public virtual int Level { get; set; } = 1; public virtual TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(1); }
			public record Inner(string Name = "b") : Outer(Name) { public override int Level { get; set; } = 2; public override TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(2); }
			public record Innermost() : Inner("c");
			public static class Handlers
			{
				public static string Result = "";
				public static void Run(Outer a, Inner b, Innermost c) =>
					Result = $"{a.Level} {a.Wait} {a.Name} | {b.Level} {b.Wait} {b.Name} | {c.Level} {c.Wait} {c.Name}";
			}
			""";
		const string registration =
			"""
			app.UseGlobalOptions<Outer>();
			app.MapNamespace("n", "d", n => { n.UseNamespaceOptions<Inner>(); n.MapNamespace("m", "d", m => { m.UseNamespaceOptions<Innermost>(); m.Map("run", Handlers.Run); }); });
			""";
		await ShouldBind(types, ("n m run " + args).Trim(), expected, registration);
		await ShouldBind(types, (args + " n m run").Trim(), expected, registration);
		GeneratedApp.Source(types, registration).Should().Contain("[default: {((int)(1))").And.Contain("[default: {((int)(2))");
	}

	private const string Constants =
		"""
		public static class Known { public const string Name = "k"; public const bool On = true; public const char Letter = 'c'; public const Mode Chosen = Mode.Slow; }
		public enum Mode { Fast, Slow }
		public class Named
		{
			private const string Hidden = "x\"y";
			public string Own { get; set; } = Hidden;
			public string? Other { get; set; } = Known.Name;
			public string Joined { get; set; } = Known.Name + "2";
			public bool On { get; set; } = Known.On;
			public char Letter { get; set; } = Known.Letter;
			public Mode Mode { get; set; } = Known.Chosen;
			public Mode? Maybe { get; set; } = Known.Chosen;
		}
		""";

	[Test]
	[Arguments("run", "x\"y k k2 True c Slow Slow")]
	[Arguments("run --own a --other b --joined c --letter d --mode fast --maybe fast", "a b c True d Fast Fast")]
	public async Task A_constant_is_a_default(string args, string expected)
	{
		const string result = "{o.Own} {o.Other} {o.Joined} {o.On} {o.Letter} {o.Mode} {o.Maybe}";
		await ShouldBind(Handler("[AsParameters] Named o", result, Constants), args, expected);
		await ShouldBind(Handler("Named o", result, Constants), args, expected, "app.UseGlobalOptions<Named>(); " + Map);
	}

	[Test]
	[Arguments("run", "00:00:03 ab")]
	[Arguments("run 5s", "00:00:05 ab")]
	[Arguments("run 5s c", "00:00:05 c")]
	public async Task An_argument_keeps_its_default(string args, string expected) =>
		await ShouldBind(Handler("[AsParameters] Late o", "{o.Wait} {o.Path}", Dependent), args, expected);

	[Test]
	public async Task Two_AsParameters_of_one_type_have_their_own_defaults() =>
		await ShouldBind(
			Handler("""[AsParameters("a")] Pair a, [AsParameters("b")] Pair b""", "{a.Upper} {b.Upper}", Dependent),
			"run --a-name x --b-name y",
			"X Y"
		);

	[Test]
	[Arguments("null!")]
	[Arguments("default!")]
	public async Task A_null_that_silences_the_compiler_is_not_a_default(string initializer) =>
		await ShouldBind(
			Handler("[AsParameters] Options o", "{o.Name}", $$"""public class Options { public string Name { get; set; } = {{initializer}}; }"""),
			"run",
			null
		);

	private const string Library =
		"""
		namespace Lib
		{
			public sealed class Request
			{
				public required string Name { get; init; }
				public required string? Note { get; init; }
				public int Count { get; init; } = 4;
				public string[] Tags { get; init; } = ["a"];
			}
		}
		""";

	[Test]
	[Arguments("run --name n", "n  4 a")]
	[Arguments("run --name n --note o --count 5 --tags b", "n o 5 b")]
	[Arguments("run", null)]
	public async Task A_type_from_another_assembly_may_have_required_members(string args, string? expected)
	{
		const string result = "{r.Name} {r.Note} {r.Count} {List(r.Tags)}";
		await ShouldBind(Handler("[AsParameters] Lib.Request r", result), args, expected, library: Library);
		await ShouldBind(Handler("Lib.Request r", result), args, expected, "app.UseGlobalOptions<Lib.Request>(); " + Map, Library);
	}

	private const string Scopes =
		"""
		public class Globals { public string[] Tags { get; set; } = []; [CollectionSyntax(Separator = ",")] public int[] Ids { get; set; } = [9]; }
		public class Zone : Globals { /// <summary>-l, The levels.</summary>
			public List<int>? Levels { get; set; } }

		public static class Handlers
		{
			public static string Result = "";
			public static string List<T>(IEnumerable<T>? values) => values is null ? "null" : string.Join(",", values);
			public static void Run(Globals g) => Result = $"{List(g.Tags)} {List(g.Ids)}";
			public static void Zone(Zone z) => Result = $"{List(z.Tags)} {List(z.Ids)} {List(z.Levels)}";
		}
		""";

	[Test]
	[Arguments("run", " 9")]
	[Arguments("run --tags a --tags b --ids 1,2", "a,b 1,2")]
	[Arguments("--tags a --tags b --ids 1,2 run", "a,b 1,2")]
	[Arguments("--tags a run --tags b", "a,b 9")]
	[Arguments("--tags a zone --tags b -l 1 run --tags c --levels 2", "a,b,c 9 1,2")]
	[Arguments("zone run", " 9 null")]
	[Arguments("--ids x run", null)]
	public async Task Options_may_be_collections(string args, string? expected) =>
		await ShouldBind(
			Scopes,
			args,
			expected,
			"""
			app.UseGlobalOptions<Globals>();
			app.Map("run", Handlers.Run);
			app.MapNamespace("zone", "z", g => { g.UseNamespaceOptions<Zone>(); g.Map("run", Handlers.Zone); });
			"""
		);

	[Test]
	[Arguments("[Range(1, 5)] int[] v", "run --v 1 --v 5", "1,5")]
	[Arguments("[Range(1, 5)] int[] v", "run --v 1 --v 6", null)]
	[Arguments("[Range(1, 5)] List<int>? v = null", "run", "null")]
	[Arguments("[Range(1, 5)] List<int>? v = null", "run --v 0", null)]
	[Arguments("[Argument, Range(1.5, 5)] decimal[] v", "run 1.5 2", "1.5,2")]
	[Arguments("[Argument, Range(1.5, 5)] decimal[] v", "run 1.5 1.4", null)]
	[Arguments("[RegularExpression(\"^a\")] string[] v", "run --v ab", "ab")]
	[Arguments("[RegularExpression(\"^a\")] string[] v", "run --v ab --v b", null)]
	[Arguments("[AllowedValues(1, 2)] HashSet<long> v", "run --v 1", "1")]
	[Arguments("[AllowedValues(1, 2)] HashSet<long> v", "run --v 3", null)]
	[Arguments("[DeniedValues(\"a\")] string[] v", "run --v a", null)]
	[Arguments("[EmailAddress] string[] v", "run --v a@b --v c", null)]
	[Arguments("[TimeSpanRange(\"1s\", \"1m\")] TimeSpan[] v", "run --v 2s", "00:00:02")]
	[Arguments("[TimeSpanRange(\"1s\", \"1m\")] TimeSpan[] v", "run --v 2m", null)]
	[Arguments("[Range(1, 5)] int?[] v", "run --v 6", null)]
	[Arguments("[Url] Uri[] v", "run --v https://a.b/", "https://a.b/")]
	[Arguments("[Url] Uri[] v", "run --v file:///a", null)]
	[Arguments("[Url] string[] v", "run --v a", null)]
	[Arguments("[UriScheme(\"ftp\")] Uri[] v", "run --v ftp://a/", "ftp://a/")]
	[Arguments("[UriScheme(\"ftp\")] Uri[] v", "run --v http://a/", null)]
	public async Task Validation_attributes_check_each_element(string parameter, string args, string? expected) =>
		await ShouldBind(Handler(parameter, "{List(v)}"), args, expected);

	[Test]
	[Arguments("int?[] v", "run --v 1 --v 2", "1,2")]
	[Arguments("IReadOnlySet<Guid?> v", "run --v 11111111-1111-1111-1111-111111111111", "11111111-1111-1111-1111-111111111111")]
	[Arguments("List<double?> v", "run --v 1.5", "1.5")]
	[Arguments("[Argument] long?[] v", "run 1 2", "1,2")]
	[Arguments("DayOfWeek?[] v", "run --v monday", "Monday")]
	[Arguments("short?[] v", "run --v 1", "1")]
	[Arguments("string?[] v", "run --v a", "a")]
	[Arguments("List<FileInfo?> v", "run --v a", "a")]
	public async Task Collections_may_have_nullable_elements(string parameter, string args, string expected) =>
		await ShouldBind(Handler(parameter, "{List(v)}"), args, expected);

	private const string Unions =
		"""
		public record Json(int Indent = 2);
		public record Xml(string Ns);
		public readonly struct Format { public Format(Json value) => Value = value; public Format(Xml value) => Value = value; public object? Value { get; } }
		public class Options { public Format Format { get; set; } }
		public record Record(Format Format);
		""";

	[Test]
	[Arguments("Format? format = null", Map)]
	[Arguments("Format[] format", Map)]
	[Arguments("[AsParameters] Options o", Map)]
	[Arguments("[AsParameters] Record o", Map)]
	[Arguments("Options o", "app.UseGlobalOptions<Options>(); " + Map)]
	public void A_union_that_is_not_a_plain_parameter_is_reported(string parameter, string registration) =>
		GeneratedApp.Diagnostics(Handler(parameter, "", Unions), registration).Should().Equal("AGH0041");

	[Test]
	[Arguments("IServiceProvider? services = null", Map)]
	[Arguments("Dictionary<string, string> map", Map)]
	[Arguments("Service service", Map)]
	[Arguments("int count, Service service", Map)]
	[Arguments("[AsParameters] Members m", Map)]
	[Arguments("[AsParameters] Positional m", Map)]
	[Arguments("Members m", "app.UseGlobalOptions<Members>(); " + Map)]
	public void An_unsupported_class_or_interface_is_reported(string parameter, string registration) =>
		GeneratedApp
			.Diagnostics(
				Handler(
					parameter,
					"",
					"""
					public class Service { }
					public class Members { public Service? Service { get; set; } }
					public record Positional(Service? Service = null);
					"""
				),
				registration
			)
			.Should()
			.Equal("AGH0041");

	[Test]
	[Arguments("object v", "run --v a", "a")]
	[Arguments("dynamic v", "run --v a", "a")]
	[Arguments("IComparable v", "run --v a", "a")]
	public async Task A_type_that_a_string_converts_to_binds_the_text(string parameter, string args, string expected) =>
		await ShouldBind(Handler(parameter, "{v}"), args, expected);

	[Test]
	[Arguments("[UriScheme(\"https\")] string v")]
	[Arguments("[UriScheme(\"https\")] string[] v")]
	[Arguments("[UriScheme(\"https\")] int v")]
	public void UriScheme_on_another_type_is_reported(string parameter) => GeneratedApp.Diagnostics(Handler(parameter, ""), Map).Should().Equal("AGH0024");

	[Test]
	public async Task Two_AsParameters_of_one_type_may_have_param_docs() =>
		await ShouldBind(
			"""
			public record End(string Host, int Port = 1);

			public static class Handlers
			{
				public static string Result = "";

				/// <summary>Copy.</summary>
				/// <param name="a">source</param>
				/// <param name="b">target</param>
				/// <param name="host">-n, The name.</param>
				public static void Run([AsParameters("src")] End a, [AsParameters("dst")] End b, string host) => Result = $"{a.Host} {b.Host} {b.Port} {host}";
			}
			""",
			"run --src-host x --dst-host y --dst-port 2 -n z",
			"x y 2 z"
		);

	[Test]
	[Arguments("run --e default", "default")]
	[Arguments("run --e class --f event", "class")]
	public async Task Enum_members_may_be_named_like_a_keyword(string args, string expected) =>
		await ShouldBind(Handler("E e, E f = E.@event", "{e}", "public enum E { @default, @class, @event }"), args, expected);

	[Test]
	[Arguments("E")]
	[Arguments("E[]")]
	public void Allowed_enum_members_are_shown_as_typed(string type)
	{
		var source = GeneratedApp.Source(
			Handler($"[AllowedValues(E.LightBlue, E.Red)] {type} e", "", "public enum E { Red, [EnumValue(\"light-blue\")] LightBlue, Green }"),
			Map
		);
		source.Should().Contain("[allowed: light-blue|red]").And.Contain("new string[] { \"light-blue\", \"red\" }").And.NotContain("\"E.");
	}

	[Test]
	[Arguments("A, a", "E e")]
	[Arguments("[EnumValue(\"x\")] A, [EnumValue(\"x\")] B", "E e")]
	[Arguments("[EnumValue(\"b\")] A, B", "E? e = null")]
	[Arguments("A, a", "E[] e")]
	[Arguments("A, a", "[AsParameters] Members e")]
	public void Enum_members_with_the_same_text_are_reported(string members, string parameter) =>
		GeneratedApp
			.Diagnostics(Handler(parameter, "", $$"""public enum E { {{members}} } public class Members { public E E { get; set; } }"""), Map)
			.Should()
			.Equal("AGH0055");

	[Test]
	public async Task A_namespace_name_may_have_braces() =>
		await ShouldBind(Handler("", "ok"), "ns{x} run", "ok", """app.MapNamespace("ns{x}", "{braces}", g => g.Map("run", Handlers.Run));""");
}
