using System.ComponentModel.DataAnnotations;
using Nullean.Argh;

namespace Nullean.Argh.Tests.ParsingHost;

public class OutputOptions
{
	/// <summary>Output without colour.</summary>
	public bool Plain { get; set; }
}

public class GlobalOptions : OutputOptions
{
	/// <summary>Less output.</summary>
	public bool Quiet { get; set; }
}

public class ZoneOptions : GlobalOptions
{
	/// <summary>-z, The zone.</summary>
	public string Zone { get; set; } = "none";
}

/// <summary>An argument with the name and type of a global option.</summary>
public class NoiseOptions
{
	/// <summary>Whether it is quiet.</summary>
	[Argument]
	public bool Quiet { get; set; }
}

/// <summary>Inherits the options of the namespace.</summary>
public class CopyOptions : ZoneOptions
{
	/// <summary>How many copies.</summary>
	public int Copies { get; set; } = 1;
}

public record Target([Argument] string Name);

public record Size([property: Range(1, 5)] int Width = 2, [property: Env("PARSING_HEIGHT")] int Height = 3);

public record Secret([property: Hidden(Schema = true)] string Code = "c", int Shown = 1)
{
	[Hidden(Schema = true)]
	public string? Pin { get; init; }
}

public record Html([property: Range(1, 5)] int Indent = 2, [MaxLength(3)] string? Title = null);

public record Csv([Range(1, 9)] int Columns, [AllowedValues(",", ";")] string Separator = ",");

public union Output(Html, Csv);

internal static class Handlers
{
	private static void Print(params object?[] values) => Console.WriteLine(string.Join(" ", values.Select(static v => v is null ? "null" : $"[{v}]")));

	private static string List<T>(IEnumerable<T> values) => string.Join("|", values);

	[NoOptionsInjection]
	public static void Count([Argument, Env("PARSING_COUNT"), Range(1, 5)] int count, [Argument, Env("PARSING_NAME")] string name = "none", bool? dry = null) =>
		Print(count, name, dry);

	[NoOptionsInjection]
	public static void Rest([Argument, Env("PARSING_REST"), CollectionSyntax(Separator = ";")] int[] numbers, bool verbose = false) =>
		Print(List(numbers), verbose);

	/// <param name="name">-n, The name.</param>
	/// <param name="verbose">-v, More output.</param>
	/// <param name="text">The text.</param>
	[NoOptionsInjection]
	public static void Flags([Argument] string? text = null, string name = "none", bool verbose = false) => Print(name, verbose, text);

	[NoOptionsInjection]
	public static void Tags([Env("PARSING_TAGS"), CollectionSyntax(Separator = ",")] string[]? tags = null, [Env("PARSING_ID")] int[]? ids = null) =>
		Print(tags is null ? null : List(tags), ids is null ? null : List(ids));

	[NoOptionsInjection]
	public static void NeedTags([Env("PARSING_TAGS"), CollectionSyntax(Separator = ",")] string[] tags, [Env("PARSING_ID")] List<int> ids) =>
		Print(List(tags), List(ids));

	[NoOptionsInjection]
	public static void Items(params string[] items) => Print(items.Length, List(items));

	[NoOptionsInjection]
	public static void File(FileInfo path) => Print(path.Name);

	[NoOptionsInjection]
	public static void Folder([ExpandUserProfile] DirectoryInfo path) => Print(path.Name);

	[NoOptionsInjection]
	public static void Switch([Argument] bool on = false, [Argument] bool? off = null) => Print(on, off);

	[NoOptionsInjection]
	public static void AnyPath([Argument] FileSystemInfo path) => Print(path.Name);

	[NoOptionsInjection]
	public static void Files(FileInfo[] path) => Print(List(path.Select(static p => p.Name)));

	[NoOptionsInjection]
	public static void Validated([AsParameters] Target target) => Print(target.Name);

	[NoOptionsInjection]
	public static void Sized([AsParameters] Size size) => Print(size.Width, size.Height);

	/// <summary>Has members and a union that are hidden.</summary>
	[NoOptionsInjection]
	public static void Secrets([AsParameters] Secret secret, [Hidden(Schema = true)] Output output = default) =>
		Print(secret.Code, secret.Shown, secret.Pin, output.Value);

	[NoOptionsInjection]
	public static void Convert(Output output) => Print(output.Value);

	[NoOptionsInjection]
	public static void ConvertArgument([Argument] Output output) => Print(output.Value);

	[NoOptionsInjection]
	public static void Run() => Print("run");

	public static void RunZone(ZoneOptions options) => Print(options.Zone);

	[NoOptionsInjection]
	public static void Noise([AsParameters] NoiseOptions options) => Print(options.Quiet);

	public static void Copy([AsParameters] CopyOptions options) => Print(options.Zone, options.Copies);

	/// <param name="verify">-v, Verify it.</param>
	/// <param name="version">-V, The version.</param>
	[NoOptionsInjection]
	public static void Letters(bool verify = false, string version = "none") => Print(verify, version);
}
