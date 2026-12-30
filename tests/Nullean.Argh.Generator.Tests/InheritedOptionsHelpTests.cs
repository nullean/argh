using AwesomeAssertions;

namespace Nullean.Argh.Generator.Tests;

/// <summary>Help lists the options an options type inherits, like the parser accepts them.</summary>
public class InheritedOptionsHelpTests
{
	private const string Types =
		"""
		public class Common { public int Shared { get; set; } = 1; }
		public class Globals : Common { public int Own { get; set; } = 2; }
		public class ZoneBase : Globals { public int Region { get; set; } = 3; }
		public class Zone : ZoneBase { public int Rack { get; set; } = 4; }
		public class Shelf : Zone { }
		public static class Handlers
		{
			public static string Result = "";
			public static void Run(Globals g) => Result = "";
			public static void List(Globals g, Zone z) => Result = "";
			public static void Show(Globals g, Zone z, Shelf s) => Result = "";
		}
		""";

	private const string Registration =
		"""
		app.UseGlobalOptions<Globals>();
		app.MapRoot(Handlers.Run);
		app.Map("run", Handlers.Run);
		app.MapNamespace("zone", "Zones.", z =>
		{
			z.UseNamespaceOptions<Zone>();
			z.Map("list", Handlers.List);
			z.MapNamespace("shelf", "Shelves.", s => { s.UseNamespaceOptions<Shelf>(); s.Map("show", Handlers.Show); });
		});
		""";

	private static readonly string s_source = GeneratedApp.Source(Types, Registration);

	/// <summary>The body of a generated method, up to the line that closes it.</summary>
	private static string Method(string signature)
	{
		var start = s_source.IndexOf(signature, StringComparison.Ordinal);
		start.Should().BeGreaterThan(0);
		var lineStart = s_source.LastIndexOf('\n', start) + 1;
		var indent = s_source[lineStart..start].TakeWhile(char.IsWhiteSpace).Count();
		var end = s_source.IndexOf("\n" + s_source.Substring(lineStart, indent) + "}", start, StringComparison.Ordinal);
		return s_source[start..end];
	}

	private static int Count(string text, string part) => text.Split(part).Length - 1;

	[Test]
	[Arguments("static void PrintRootHelp()", 1, 1, 0, 0)]
	[Arguments("static void PrintHelp_Run_run()", 1, 1, 0, 0)]
	[Arguments("static void PrintHelp_Run_zone__list()", 1, 1, 1, 1)]
	[Arguments("static void PrintHelp_Run_zone__shelf__show()", 1, 1, 1, 1)]
	public void Help_lists_each_option_once(string method, int shared, int own, int region, int rack)
	{
		var help = Method(method);
		Count(help, "--shared <int>").Should().Be(shared);
		Count(help, "--own <int>").Should().Be(own);
		Count(help, "--region <int>").Should().Be(region);
		Count(help, "--rack <int>").Should().Be(rack);
	}
}
