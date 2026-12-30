using AwesomeAssertions;

namespace Nullean.Argh.Generator.Tests;

/// <summary>Compiles and runs small apps whose handlers are lambdas.</summary>
[NotInParallel]
public class LambdaTests
{
	private const string Types =
		"""
		public class Globals { public int Level { get; set; } = 1; }
		public class Storage : Globals { public string Zone { get; set; } = "none"; }
		public record Deploy(string Env, int Port = 3);
		public static class Handlers
		{
			public static string Result = "";
			public static void Ref(ref int n) => Result = $"{n}";
			public static void Out(out int n) { n = 1; Result = "out"; }
			public static void In(in int n, [AsParameters] in Deploy d) => Result = $"{n} {d.Env}";
		}
		""";

	[Test]
	[Arguments("list", "list")]
	[Arguments("--other", "root other")]
	[Arguments("a list", "a list")]
	[Arguments("a", "a root")]
	[Arguments("a inner list", "a inner list")]
	[Arguments("a inner", "a inner root")]
	public async Task Each_scope_runs_its_own_lambdas(string args, string expected) =>
		(await RunAsync(
			"""
			app.MapRoot((bool other = false) => { Handlers.Result = "root" + (other ? " other" : ""); });
			app.Map("list", () => { Handlers.Result = "list"; });
			app.MapNamespace("a", "a", a =>
			{
				a.MapRoot(() => { Handlers.Result = "a root"; });
				a.Map("list", () => { Handlers.Result = "a list"; });
				a.MapNamespace("inner", "i", i =>
				{
					i.MapRoot(() => { Handlers.Result = "a inner root"; });
					i.Map("list", () => { Handlers.Result = "a inner list"; });
				});
			});
			""",
			args
		)).Should().Be(expected);

	[Test]
	[Arguments("(ref int n) => { Handlers.Result = $\"{n}\"; }", "3")]
	[Arguments("(in int n) => { Handlers.Result = $\"{n}\"; }", "3")]
	[Arguments("(ref readonly int n) => { Handlers.Result = $\"{n}\"; }", "3")]
	[Arguments("(out int n) => { n = 1; Handlers.Result = \"out\"; }", "out")]
	[Arguments("Handlers.Ref", "3")]
	[Arguments("Handlers.Out", "out")]
	[Arguments("Handlers.In", "3 e")]
	public async Task A_handler_may_take_references(string handler, string expected) =>
		(await RunAsync($"""app.Map("run", {handler});""", handler == "Handlers.In" ? "run --n 3 --env e" : "run --n 3")).Should().Be(expected);

	[Test]
	[Arguments("async System.Threading.Tasks.Task () => { await System.Threading.Tasks.Task.Delay(50); Handlers.Result = \"done\"; }")]
	[Arguments("async System.Threading.Tasks.ValueTask () => { await System.Threading.Tasks.Task.Delay(50); Handlers.Result = \"done\"; }")]
	[Arguments("async System.Threading.Tasks.ValueTask<string> () => { await System.Threading.Tasks.Task.Delay(50); return Handlers.Result = \"done\"; }")]
	[Arguments("async System.Threading.Tasks.ValueTask<int> () => { await System.Threading.Tasks.Task.Delay(50); Handlers.Result = \"done\"; return 0; }")]
	public async Task An_async_lambda_is_awaited(string lambda) => (await RunAsync($"""app.Map("run", {lambda});""", "run")).Should().Be("done");

	[Test]
	[Arguments("--level 2 run", "2")]
	[Arguments("run --level 2", "2")]
	[Arguments("deploy --env x", "x 3 True")]
	[Arguments("deploy --port 4 --env x", "x 4 True")]
	[Arguments("deploy", null)]
	[Arguments("--level 2 storage --zone z list --name n", "2 z n")]
	[Arguments("storage list --zone z --name n", "1 z n")]
	public async Task A_lambda_takes_options_and_AsParameters(string args, string? expected) =>
		(await RunAsync(
			"""
			app.UseGlobalOptions<Globals>();
			app.Map("run", (Globals g) => { Handlers.Result = $"{g.Level}"; });
			app.Map("deploy", ([AsParameters] Deploy d, System.Threading.CancellationToken ct) => { Handlers.Result = $"{d.Env} {d.Port} {ct.CanBeCanceled}"; });
			app.MapNamespace("storage", "s", g =>
			{
				g.UseNamespaceOptions<Storage>();
				g.Map("list", (Storage s, string name) => { Handlers.Result = $"{s.Level} {s.Zone} {name}"; });
			});
			""",
			args
		)).Should().Be(expected);

	[Test]
	[Arguments("hi", "World 1")]
	[Arguments("hi --name bob --count 2", "bob 2")]
	[Arguments("join a b", "a,b")]
	[Arguments("fail", null)]
	public async Task A_lambda_can_have_default_values_and_params(string args, string? expected) =>
		(await RunAsync(
			"""
			app.Map("hi", (string name = "World", int count = 1) => { Handlers.Result = $"{name} {count}"; });
			app.Map("join", ([Argument] params string[] files) => { Handlers.Result = string.Join(",", files); });
			app.Map("fail", (int code = 4) => code);
			""",
			args
		)).Should().Be(expected);

	[Test]
	[Arguments("run", "done 17")]
	[Arguments("run --p17 0", null)]
	public async Task A_lambda_can_have_more_parameters_than_Func(string args, string? expected)
	{
		var parameters = string.Join(", ", Enumerable.Range(1, 17).Select(static i => $"int p{i} = {i}"));
		var lambda =
			$$"""async System.Threading.Tasks.ValueTask<int> ({{parameters}}) => { await System.Threading.Tasks.Task.Delay(50); Handlers.Result = $"done {p17}"; return p17 == 0 ? 1 : 0; }""";
		(await RunAsync($"""app.Map("run", {lambda});""", args)).Should().Be(expected);
	}

	private static Task<string?> RunAsync(string registration, string args) => OptionsScopeTests.RunAsync(Types, registration, args, register: true);
}
