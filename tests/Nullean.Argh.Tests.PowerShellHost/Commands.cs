using Nullean.Argh.Documentation;

namespace Nullean.Argh.Tests.PowerShellHost;

public record Globals
{
	/// <summary>Print more.</summary>
	public bool Verbose { get; set; }

	/// <summary>The account to use.</summary>
	public string? Account { get; set; }
}

public enum Format
{
	Json,
	PlainText
}

internal sealed class RootCommands
{
	/// <summary>Echo values of every type.</summary>
	/// <remarks>It prints what it got.</remarks>
	/// <param name="g">Global options.</param>
	/// <param name="text">Any text.</param>
	/// <param name="count">-c, How many.</param>
	/// <param name="ratio">A ratio.</param>
	/// <param name="format">The format.</param>
	/// <param name="all">Include all.</param>
	/// <param name="force">Overwrite.</param>
	/// <param name="tag">A tag.</param>
	/// <param name="timeout">How long to wait.</param>
	/// <param name="since">The start.</param>
	/// <param name="day">The day.</param>
	/// <param name="host">The host.</param>
	/// <example>psapp echo --text hi</example>
	public static void Echo(
		Globals g,
		string? text = null,
		int count = 1,
		double ratio = 0.5,
		Format format = Format.Json,
		bool all = true,
		bool force = false,
		string[]? tag = null,
		TimeSpan? timeout = null,
		DateTimeOffset? since = null,
		DateOnly? day = null,
		string? host = null
	) =>
		Console.WriteLine(
			FormattableString.Invariant(
				$"text={text} count={count} ratio={ratio} format={format} all={all} force={force} tag={string.Join("+", tag ?? [])} timeout={timeout} since={since:o} day={day:o} host={host} verbose={g.Verbose} account={g.Account}"
			)
		);

	/// <summary>Copy a file.</summary>
	/// <param name="g">Global options.</param>
	/// <param name="source">The file to copy.</param>
	/// <param name="target">Where to.</param>
	/// <param name="mode">How.</param>
	public static void Copy(Globals g, [Argument] string source, [Argument] string? target = null, [Argument] string? mode = null) =>
		Console.WriteLine($"source={source} target={target} mode={mode}");

	/// <summary>Fail.</summary>
	public static int Fail(Globals g, int code) => code;
}

internal sealed class StorageCommands
{
	/// <summary>Delete a blob.</summary>
	/// <param name="g">Global options.</param>
	/// <param name="name">The blob.</param>
	/// <param name="yes">Don't ask.</param>
	/// <param name="dryRun">Only show what would happen.</param>
	[CommandIntent(Intent.Destructive | Intent.RequiresConfirmation)]
	public static void Delete(Globals g, string name, [ConfirmationSkip] bool yes = false, [DryRun] bool dryRun = false) =>
		Console.WriteLine($"name={name} yes={yes} dryRun={dryRun}");

	/// <summary>List the blobs.</summary>
	[PowerShellVerb("Get-PsappBlob")]
	public static void List(Globals g) => Console.WriteLine("list");
}
