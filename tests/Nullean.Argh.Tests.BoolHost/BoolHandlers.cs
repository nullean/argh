namespace Nullean.Argh.Tests.BoolHost;

internal class GlobalOptions
{
	/// <summary>-v, Plain bool.</summary>
	public bool Verbose { get; set; }

	/// <summary>Bool that starts on, with an env fallback.</summary>
	[Env("ARGH_TEST_PROGRESS")]
	public bool Progress { get; set; } = true;
}

internal sealed class NamespaceOptions : GlobalOptions
{
	/// <summary>Bool with an env fallback.</summary>
	[Env("ARGH_TEST_NS_LOUD")]
	public bool Loud { get; set; }

	/// <summary>Nullable bool with an env fallback.</summary>
	[Env("ARGH_TEST_NS_TRI")]
	public bool? Tri { get; set; }
}

/// <param name="Fast">Plain bool member.</param>
/// <param name="Maybe">Nullable bool member.</param>
/// <param name="Lit">Bool member that starts on, with an env fallback.</param>
internal sealed record BoolArgs(bool Fast = false, bool? Maybe = null, [Env("ARGH_TEST_DTO_LIT")] bool Lit = true);

public record class Json(bool Pretty = true, bool Wide = false);

public record class Text;

public union Format(Json, Text);

internal static class BoolHandlers
{
	private static string Show(bool? value) => value?.ToString() ?? "null";

	/// <summary>Echo every kind of bool flag.</summary>
	/// <param name="force">-f, Plain bool.</param>
	/// <param name="color">Plain bool that starts on.</param>
	/// <param name="dryRun">-d, Nullable bool.</param>
	/// <param name="fromEnv">Plain bool with an env fallback.</param>
	/// <param name="maybe">Nullable bool with an env fallback.</param>
	[NoOptionsInjection]
	public static void BoolFlags(
		bool force = false,
		bool color = true,
		bool? dryRun = null,
		[Env("ARGH_TEST_BOOL")] bool fromEnv = false,
		[Env("ARGH_TEST_NBOOL")] bool? maybe = null
	) => Console.WriteLine($"force:{force} color:{color} dry-run:{Show(dryRun)} from-env:{fromEnv} maybe:{Show(maybe)}");

	/// <summary>Echo bool arguments.</summary>
	[NoOptionsInjection]
	public static void BoolArgs([Argument] bool first, [Argument] bool? second = null) => Console.WriteLine($"first:{first} second:{Show(second)}");

	/// <summary>Echo a repeatable bool collection.</summary>
	[NoOptionsInjection]
	public static void BoolList(bool[] bits) => Console.WriteLine($"bits:{string.Join(",", bits)}");

	/// <summary>Echo bool members of a DTO.</summary>
	[NoOptionsInjection]
	public static void BoolDto([AsParameters] BoolArgs args) => Console.WriteLine($"fast:{args.Fast} maybe:{Show(args.Maybe)} lit:{args.Lit}");

	/// <summary>Echo the bool flags of a union case.</summary>
	[NoOptionsInjection]
	public static void BoolUnion(Format format) => Console.WriteLine(format.Value is Json json ? $"pretty:{json.Pretty} wide:{json.Wide}" : "text");

	/// <summary>Echo the bool global options.</summary>
	public static void BoolGlobal(GlobalOptions g) => Console.WriteLine($"verbose:{g.Verbose} progress:{g.Progress}");

	/// <summary>Echo the bool namespace options.</summary>
	public static void BoolNs(NamespaceOptions o) => Console.WriteLine($"progress:{o.Progress} loud:{o.Loud} tri:{Show(o.Tri)}");
}
