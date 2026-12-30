using Nullean.Argh;

namespace Nullean.Argh.Tests.AliasHost;

internal sealed class StatusCommands
{
	/// <summary>Shows the status.</summary>
	[CommandName("status", "st")]
	[Alias("state")]
	public void Status() => Console.Out.WriteLine("marker:status");
}

internal enum ReleaseChannel
{
	Stable,
	Preview
}

/// <summary>Release commands.</summary>
internal sealed class ReleaseCommands
{
	/// <summary>Releases outside the normal flow.</summary>
	/// <param name="tag">Tag to release.</param>
	/// <param name="channel">Channel to release to.</param>
	[Alias("changelog", "gh-release")]
	[Alias("legacy-adhoc", Notice = false)]
	public void Adhoc(string? tag = null, ReleaseChannel? channel = null) => Console.Out.WriteLine($"marker:adhoc tag={tag ?? "null"}");

	/// <summary>Lists releases.</summary>
	[Shortcut("ls")]
	[Shortcut("releases", "all")]
	public void List() => Console.Out.WriteLine("marker:release-list");
}

/// <summary>Changelog commands.</summary>
internal sealed class ChangelogCommands
{
	/// <summary>Adds an entry.</summary>
	public void Add() => Console.Out.WriteLine("marker:changelog-add");
}

/// <summary>Administration of changelogs.</summary>
internal sealed class ChangelogAdminCommands
{
	/// <summary>Uploads artifacts.</summary>
	/// <param name="type">Artifact type.</param>
	public void Upload([Argument] string type) => Console.Out.WriteLine($"marker:upload type={type}");
}

internal static class Rewrites
{
	/// <summary>The old <c>changelog push --kind X</c> became <c>changelog admin upload X</c>.</summary>
	public static string[] PushToUpload(string[] old)
	{
		var i = Array.IndexOf(old, "--kind");
		return i >= 0 && i + 1 < old.Length ? [old[i + 1]] : old;
	}
}
