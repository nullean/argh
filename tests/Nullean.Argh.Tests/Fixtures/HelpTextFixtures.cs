using System.ComponentModel.DataAnnotations;
using Nullean.Argh.Tests.ReferencedDtos;

namespace Nullean.Argh.Tests.Fixtures;

internal enum HelpTextMode
{
	/// <summary>Skips <c>checks</c>.</summary>
	Fast,

	/// <summary>
	/// Checks
	/// everything.
	/// </summary>
	[EnumValue("complete")]
	Thorough,

	Undocumented
}

internal sealed record HelpTextOptions(HelpTextMode First)
{
	public HelpTextMode Second { get; init; }
}

/// <summary>Commands for the text of help.</summary>
internal sealed class HelpTextCommands
{
	public static void Undocumented(TestGlobalCliOptions g, string? name = null) => Console.Out.WriteLine(name);

	public static void NoOptions(TestGlobalCliOptions g) => Console.Out.WriteLine(g.Mode);

	/// <summary>Has notes and no options.</summary>
	/// <remarks>
	/// First line.
	///
	/// Second line.
	/// <para><c>only code</c></para>
	/// Last line.
	/// </remarks>
	public static void Notes(TestGlobalCliOptions g) => Console.Out.WriteLine(g.Mode);

	public static void Defaults(
		TestGlobalCliOptions g,
		string path = @"c:\temp\x",
		string quote = "\"",
		string tab = "a\tb",
		char apostrophe = '\'',
		char backslash = '\\'
	) => Console.Out.WriteLine(path + quote + tab + apostrophe + backslash);

	public static void Enums(TestGlobalCliOptions g, HelpTextMode kind, HelpTextMode[] kinds, ReferencedMode referenced, DayOfWeek? day = null) =>
		Console.Out.WriteLine($"{kind}{kinds.Length}{referenced}{day}");

	public static void EnumMembers(TestGlobalCliOptions g, [AsParameters("")] HelpTextOptions options) =>
		Console.Out.WriteLine($"{options.First}{options.Second}");

	/// <param name="g">Injected global CLI options.</param>
	/// <param name="dryRun">-d, --dry-run, --preview, Change nothing.</param>
	/// <param name="confirm">-y, --confirm, --yes, Don't ask.</param>
	public static void Switches(TestGlobalCliOptions g, bool dryRun, bool? confirm) => Console.Out.WriteLine($"{dryRun}{confirm}");

	public static void Ranges(TestGlobalCliOptions g, [Range(-5, 5)] int offset, [Range(1, 9)] int count) => Console.Out.WriteLine(offset + count);

	[Hidden]
	[CommandName("internals", "internal-tools")]
	public static void Internals(TestGlobalCliOptions g) => Console.Out.WriteLine(g.Mode);

	public static void HiddenOption(TestGlobalCliOptions g, [Hidden] string? token = null) => Console.Out.WriteLine(token);
}
