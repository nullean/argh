using AwesomeAssertions;
using Nullean.Argh.Runtime;

namespace Nullean.Argh.Tests.Unit.Runtime;

public class ArghOptionsTests
{
	/// <summary>Options as <c>name=value</c>, or a bare switch as <c>name</c>.</summary>
	[Test]
	[Arguments("", "a=1", "a=1")]
	[Arguments("a=2", "a=1", "a=2")]
	[Arguments("b=2", "a=1", "a=1 b=2")]
	[Arguments("no-color", "color", "no-color")]
	[Arguments("color", "no-color", "color")]
	[Arguments("color=false", "no-color", "color=false")]
	[Arguments("", "color no-color", "color no-color")]
	[Arguments("no-proxy=host", "proxy=url", "no-proxy=host proxy=url")]
	[Arguments("proxy=url", "no-proxy=host", "no-proxy=host proxy=url")]
	public void AddGiven_keeps_the_later_option(string flags, string given, string expected)
	{
		var merged = Parse(flags);
		ArghOptions.AddGiven(merged, Parse(given));
		string
			.Join(" ", merged.OrderBy(static o => o.Key, StringComparer.Ordinal).Select(static o => o.Value is null ? o.Key : $"{o.Key}={o.Value}"))
			.Should()
			.Be(expected);
	}

	private static Dictionary<string, string?> Parse(string options) =>
		options
			.Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Select(static o => o.Split('='))
			.ToDictionary(static o => o[0], static o => o.Length > 1 ? o[1] : null, StringComparer.OrdinalIgnoreCase);
}
