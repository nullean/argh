using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using Nullean.Argh;

namespace Nullean.Argh.Tests.Fixtures;

/// <summary>Glob binding tests.</summary>
internal sealed class GlobCliCommands
{
	private static void Print(string label, Glob? glob)
	{
		if (glob is null)
		{
			Console.Out.WriteLine($"{label}:(null)");
			return;
		}

		Console.Out.WriteLine($"{label}:{glob.Pattern}");
		foreach (var m in glob.Matches)
			Console.Out.WriteLine($"{(m is DirectoryInfo ? "dir" : "file")}:{m.FullName}");
	}

	/// <summary>A required glob flag; files and directories both match.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void Flag(Glob pattern) => Print("pattern", pattern);

	/// <summary>An optional glob flag.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void Optional(Glob? pattern = null) => Print("pattern", pattern);

	/// <summary>A positional glob.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void Positional([Argument] Glob pattern) => Print("pattern", pattern);

	/// <summary>Variadic positional globs.</summary>
	/// <param name="patterns">What to expand.</param>
	[NoOptionsInjection]
	public static void Variadic([Argument] Glob[] patterns)
	{
		foreach (var p in patterns)
			Print("pattern", p);
	}

	/// <summary>A repeatable glob flag.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void Repeated(List<Glob> pattern)
	{
		foreach (var p in pattern)
			Print("pattern", p);
	}

	/// <summary>Files only.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void FilesOnly([Files] Glob pattern) => Print("pattern", pattern);

	/// <summary>Directories only.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void DirectoriesOnly([Directories] Glob pattern) => Print("pattern", pattern);

	/// <summary>A glob that may match nothing.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void MayBeEmpty([AllowEmpty] Glob pattern) => Print("pattern", pattern);

	/// <summary>Extension and symlink checks on every match, existing required.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void Checked([Existing][RejectSymbolicLinks][FileExtensions(Extensions = "json,yaml")] Glob pattern) => Print("pattern", pattern);

	/// <summary>Per-match checks on variadic positionals.</summary>
	/// <param name="patterns">What to expand.</param>
	[NoOptionsInjection]
	public static void CheckedVariadic([Argument][FileExtensions(Extensions = "json")] Glob[] patterns)
	{
		foreach (var p in patterns)
			Print("pattern", p);
	}

	/// <summary>Match count between 2 and 3.</summary>
	/// <param name="pattern">What to expand.</param>
	[NoOptionsInjection]
	public static void Counted([Files][MinLength(2)][MaxLength(3)] Glob pattern) => Print("pattern", pattern);

	/// <summary>Pattern count on a collection (counts patterns, not matches).</summary>
	/// <param name="patterns">What to expand.</param>
	[NoOptionsInjection]
	public static void CountedPatterns([Argument][MinLength(2)] Glob[] patterns) => Console.Out.WriteLine($"patterns:{patterns.Length}");
}
