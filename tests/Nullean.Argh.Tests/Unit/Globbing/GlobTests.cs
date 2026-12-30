using System.Diagnostics;
using AwesomeAssertions;

namespace Nullean.Argh.Tests.Unit.Globbing;

public class GlobTests
{
	// ── pure matcher: Glob.IsMatch(pattern, path) ───────────────────────────

	[Test]
	[Arguments("*.cs", "a.cs", true)]
	[Arguments("*.cs", "a.txt", false)]
	[Arguments("*.cs", "dir/a.cs", false)]
	[Arguments("a?c", "abc", true)]
	[Arguments("a?c", "ac", false)]
	[Arguments("a?c", "a/c", false)]
	[Arguments("*", "anything", true)]
	[Arguments("a*b*c", "aXXbYYc", true)]
	[Arguments("a*b*c", "aXXbYY", false)]
	[Arguments("**/*.cs", "a.cs", true)]
	[Arguments("**/*.cs", "x/y/z/a.cs", true)]
	[Arguments("**/a.cs", "a.cs", true)]
	[Arguments("src/**/a.cs", "src/a.cs", true)]
	[Arguments("src/**/a.cs", "src/x/y/a.cs", true)]
	[Arguments("src/**/a.cs", "lib/a.cs", false)]
	[Arguments("a/**", "a", false)]
	[Arguments("a/**", "a/b", true)]
	[Arguments("a/**", "a/b/c/d", true)]
	[Arguments("**", "x", true)]
	[Arguments("**", "x/y", true)]
	[Arguments("a**b", "a/b", false)]
	[Arguments("a**b", "axxb", true)]
	[Arguments("[abc].txt", "b.txt", true)]
	[Arguments("[abc].txt", "d.txt", false)]
	[Arguments("[a-c].txt", "b.txt", true)]
	[Arguments("[a-c].txt", "d.txt", false)]
	[Arguments("[!a-c].txt", "d.txt", true)]
	[Arguments("[!a-c].txt", "b.txt", false)]
	[Arguments("[^a].txt", "b.txt", true)]
	[Arguments("[]].txt", "].txt", true)]
	[Arguments("[a\\]].txt", "].txt", true)]
	[Arguments("[a-].txt", "-.txt", true)]
	[Arguments("{a,b}.cs", "a.cs", true)]
	[Arguments("{a,b}.cs", "b.cs", true)]
	[Arguments("{a,b}.cs", "c.cs", false)]
	[Arguments("{a,{b,c}}.cs", "c.cs", true)]
	[Arguments("{a,{b,c}}.cs", "d.cs", false)]
	[Arguments("{src,test}/**/*.cs", "test/x/a.cs", true)]
	[Arguments("{src,test}/**/*.cs", "lib/x/a.cs", false)]
	[Arguments("{a/b,c}/x", "a/b/x", true)]
	[Arguments("{a/b,c}/x", "c/x", true)]
	[Arguments("x{,y}", "x", true)]
	[Arguments("x{,y}", "xy", true)]
	[Arguments("x{y}", "x{y}", true)]
	[Arguments("x{y}", "xy", false)]
	[Arguments("{{a,b}}", "{a}", true)]
	[Arguments("a{b", "a{b", true)]
	[Arguments("a[b", "a[b", true)]
	[Arguments("a\\*b", "a*b", true)]
	[Arguments("a\\*b", "aXb", false)]
	[Arguments("a\\\\b", "a\\b", true)]
	[Arguments("a\\{b,c\\}", "a{b,c}", true)]
	[Arguments("a\\", "a\\", true)]
	[Arguments("src/", "src", true)]
	[Arguments("/src//a.cs", "src/a.cs", true)]
	[Arguments("src/./a.cs", "src/a.cs", true)]
	[Arguments("?.txt", "\U0001F600.txt", true)]
	[Arguments("??.txt", "\U0001F600.txt", false)]
	[Arguments("[\U0001F600-\U0001F64F].txt", "\U0001F601.txt", true)]
	public void IsMatch_cases(string pattern, string path, bool expected) => Glob.IsMatch(pattern, path).Should().Be(expected, $"'{pattern}' vs '{path}'");

	[Test]
	[Arguments("*", ".a", false)]
	[Arguments(".*", ".a", true)]
	[Arguments("?a", ".a", false)]
	[Arguments("[.]a", ".a", false)]
	[Arguments(".a", ".a", true)]
	[Arguments("**/x", "a/.b/x", false)]
	[Arguments("**/x", ".b/x", false)]
	[Arguments("**/x", "a/b/x", true)]
	[Arguments("**/.b/x", "a/.b/x", true)]
	[Arguments("**/*", "a/.b", false)]
	[Arguments("a/**", "a/.b", false)]
	[Arguments("a/**", "a/.b/c", false)]
	[Arguments("{.a,b}", ".a", true)]
	[Arguments("{*,.*}", ".a", true)]
	public void IsMatch_hidden_names_need_an_explicit_dot(string pattern, string path, bool expected) =>
		Glob.IsMatch(pattern, path).Should().Be(expected, $"'{pattern}' vs '{path}'");

	[Test]
	[Arguments("*.CS", "a.cs", true, false)]
	[Arguments("*.CS", "a.cs", true, true)]
	public void IsMatch_ignore_case_flag(string pattern, string path, bool _, bool ignoreCase) =>
		Glob.IsMatch(pattern, path, ignoreCase).Should().Be(ignoreCase);

	[Test]
	public void IsMatch_ignore_case_applies_to_literals_classes_and_ranges()
	{
		Glob.IsMatch("README.md", "readme.MD", ignoreCase: true).Should().BeTrue();
		Glob.IsMatch("README.md", "readme.MD").Should().BeFalse();
		Glob.IsMatch("[a-c].txt", "B.txt", ignoreCase: true).Should().BeTrue();
		Glob.IsMatch("[a-c].txt", "B.txt").Should().BeFalse();
		Glob.IsMatch("[!a-c].txt", "B.txt", ignoreCase: true).Should().BeFalse();
	}

	[Test]
	public void IsMatch_is_not_exponential_on_pathological_patterns()
	{
		var path = new string('a', 4000);
		var sw = Stopwatch.StartNew();
		Glob.IsMatch("a*a*a*a*a*a*a*a*a*a*b", path).Should().BeFalse();
		Glob.IsMatch("*a*a*a*a*a*a*a*a*a*a*", path).Should().BeTrue();
		Glob.IsMatch(string.Concat(Enumerable.Repeat("**/", 40)) + "x", string.Join("/", Enumerable.Repeat("d", 200)) + "/y").Should().BeFalse();
		sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
	}

	[Test]
	public void Brace_expansion_is_capped()
	{
		var ok = string.Concat(Enumerable.Repeat("{a,b}", 10));
		var tooMany = string.Concat(Enumerable.Repeat("{a,b}", 11));
		Glob.TryParse(ok, GlobKind.Files, out var g, out var error).Should().BeTrue(error);
		g!.Pattern.Should().Be(ok);
		Glob.TryParse(tooMany, GlobKind.Files, out var g2, out var error2).Should().BeFalse();
		g2.Should().BeNull();
		error2.Should().Contain("1024");
	}

	[Test]
	[Arguments("")]
	[Arguments("   ")]
	public void Empty_pattern_is_rejected(string text)
	{
		Glob.TryParse(text, GlobKind.Files, out var g, out var error).Should().BeFalse();
		g.Should().BeNull();
		error.Should().Contain("empty");
		var act = () => new Glob(text);
		act.Should().Throw<ArgumentException>();
	}

	[Test]
	public void IsLiteral_is_true_only_without_wildcards_or_alternatives()
	{
		new Glob("src/a.cs").IsLiteral.Should().BeTrue();
		// On Windows a backslash is a path separator, so there is nothing to escape with
		if (!OperatingSystem.IsWindows())
			new Glob("src/a\\*.cs").IsLiteral.Should().BeTrue();
		new Glob("src/a{b}.cs").IsLiteral.Should().BeTrue();
		new Glob("src/*.cs").IsLiteral.Should().BeFalse();
		new Glob("src/{a,b}.cs").IsLiteral.Should().BeFalse();
		new Glob("src/**").IsLiteral.Should().BeFalse();
		new Glob("src/[a].cs").IsLiteral.Should().BeFalse();
		new Glob("a?").IsLiteral.Should().BeFalse();
	}

	// ── filesystem expansion ────────────────────────────────────────────────

	private sealed class Tree : IDisposable
	{
		public string Root { get; } = Path.Combine(Path.GetTempPath(), "argh-glob-" + Guid.NewGuid().ToString("N"));

		public Tree()
		{
			foreach (var f in new[]
			{
				"a.cs",
				"b.cs",
				".hidden.cs",
				"readme.md",
				"src/x.cs",
				"src/y.json",
				"src/z.yaml",
				"src/deep/z.cs",
				"src/deep/deeper/w.cs",
				"src/.git/config.cs",
				".dot/inner.cs",
				"other/q.txt"
			})
			{
				var full = Path.Combine(Root, f);
				Directory.CreateDirectory(Path.GetDirectoryName(full)!);
				File.WriteAllText(full, "x");
			}
		}

		public string[] Expand(string pattern, GlobKind kind = GlobKind.FilesAndDirectories, string? sub = null) =>
			Relative(new Glob(pattern, kind, sub is null ? Root : Path.Combine(Root, sub)).Matches);

		public string[] Relative(IEnumerable<FileSystemInfo> matches) =>
			matches.Select(m => Path.GetRelativePath(Root, m.FullName).Replace('\\', '/') + (m is DirectoryInfo ? "/" : "")).ToArray();

		public void Dispose()
		{
			try
			{
				Directory.Delete(Root, recursive: true);
			}
			catch (IOException) { }
		}
	}

	[Test]
	public void Star_skips_dot_files_and_dot_requires_an_explicit_dot()
	{
		using var t = new Tree();
		t.Expand("*.cs").Should().Equal("a.cs", "b.cs");
		t.Expand(".*.cs").Should().Equal(".hidden.cs");
		t.Expand(".dot/*.cs").Should().Equal(".dot/inner.cs");
	}

	[Test]
	public void Globstar_finds_nested_files_but_not_inside_dot_directories()
	{
		using var t = new Tree();
		t.Expand("**/*.cs", GlobKind.Files).Should().Equal("a.cs", "b.cs", "src/deep/deeper/w.cs", "src/deep/z.cs", "src/x.cs");
		t.Expand("**/deeper/*.cs").Should().Equal("src/deep/deeper/w.cs");
		t.Expand("src/**/z.cs").Should().Equal("src/deep/z.cs");
	}

	[Test]
	public void Explicit_dot_segment_reaches_hidden_directories_below_a_globstar()
	{
		using var t = new Tree();
		t.Expand("**/.git/*").Should().Equal("src/.git/config.cs");
	}

	[Test]
	public void Trailing_globstar_matches_everything_below_but_not_the_directory_itself()
	{
		using var t = new Tree();
		t.Expand("src/**").Should().Equal("src/deep/", "src/deep/deeper/", "src/deep/deeper/w.cs", "src/deep/z.cs", "src/x.cs", "src/y.json", "src/z.yaml");
	}

	[Test]
	public void Trailing_slash_restricts_to_directories()
	{
		using var t = new Tree();
		t.Expand("s*/").Should().Equal("src/");
		t.Expand("src/**/").Should().Equal("src/deep/", "src/deep/deeper/");
		t.Expand("s*/", GlobKind.Files).Should().BeEmpty();
		t.Expand("a.cs/").Should().BeEmpty();
	}

	[Test]
	public void Kind_filters_files_and_directories()
	{
		using var t = new Tree();
		t.Expand("*").Should().Equal("a.cs", "b.cs", "other/", "readme.md", "src/");
		t.Expand("*", GlobKind.Files).Should().Equal("a.cs", "b.cs", "readme.md");
		t.Expand("*", GlobKind.Directories).Should().Equal("other/", "src/");
	}

	[Test]
	public void Brace_alternatives_class_and_question_mark()
	{
		using var t = new Tree();
		t.Expand("{a,b}.cs").Should().Equal("a.cs", "b.cs");
		t.Expand("src/{x.cs,y.json,deep/z.cs}").Should().Equal("src/deep/z.cs", "src/x.cs", "src/y.json");
		t.Expand("{a,{b,readme}}.*").Should().Equal("a.cs", "b.cs", "readme.md");
		t.Expand("{src,other}/*.{cs,txt}").Should().Equal("other/q.txt", "src/x.cs");
		t.Expand("[ab].cs").Should().Equal("a.cs", "b.cs");
		t.Expand("[!a].cs").Should().Equal("b.cs");
		t.Expand("?.cs").Should().Equal("a.cs", "b.cs");
	}

	[Test]
	public void Overlapping_alternatives_do_not_duplicate_results()
	{
		using var t = new Tree();
		t.Expand("{a,a}.cs").Should().Equal("a.cs");
		t.Expand("{*.cs,a.*}").Should().Equal("a.cs", "b.cs");
	}

	[Test]
	public void Literal_path_matches_whatever_exists_and_nothing_otherwise()
	{
		using var t = new Tree();
		t.Expand("src/x.cs").Should().Equal("src/x.cs");
		t.Expand("src").Should().Equal("src/");
		t.Expand("src", GlobKind.Files).Should().BeEmpty();
		t.Expand("missing.cs").Should().BeEmpty();
		t.Expand("src/missing/*.cs").Should().BeEmpty();
		t.Expand(".hidden.cs").Should().Equal(".hidden.cs");
	}

	[Test]
	public void Dot_dot_and_dot_segments_resolve_against_the_base_directory()
	{
		using var t = new Tree();
		t.Expand("../*.cs", GlobKind.Files, sub: "src").Should().Equal("a.cs", "b.cs");
		t.Expand("./x.cs", GlobKind.Files, sub: "src").Should().Equal("src/x.cs");
		t.Expand("deep/../x.cs", GlobKind.Files, sub: "src").Should().Equal("src/x.cs");
	}

	[Test]
	public void Absolute_patterns_ignore_the_base_directory()
	{
		using var t = new Tree();
		var abs = t.Root.Replace('\\', '/') + "/src/*.cs";
		new Glob(abs, GlobKind.Files, baseDirectory: Path.GetTempPath()).Matches.Select(m => m.Name).Should().Equal("x.cs");
	}

	[Test]
	public void Results_are_ordinal_sorted_and_stable()
	{
		using var t = new Tree();
		var g = new Glob("**/*", GlobKind.FilesAndDirectories, t.Root);
		var names = g.Matches.Select(m => m.FullName).ToArray();
		names.Should().Equal(names.OrderBy(n => n, StringComparer.Ordinal));
		new Glob("**/*", GlobKind.FilesAndDirectories, t.Root).Matches.Select(m => m.FullName).Should().Equal(names);
	}

	[Test]
	public void Matches_are_cached_but_Expand_walks_again()
	{
		using var t = new Tree();
		var g = new Glob("*.cs", GlobKind.Files, t.Root);
		g.Matches.Should().HaveCount(2);
		File.WriteAllText(Path.Combine(t.Root, "c.cs"), "x");
		g.Matches.Should().HaveCount(2);
		g.Expand().Should().HaveCount(3);
	}

	[Test]
	public void Files_and_Directories_split_the_matches()
	{
		using var t = new Tree();
		var g = new Glob("*", GlobKind.FilesAndDirectories, t.Root);
		g.Files.Select(f => f.Name).Should().Equal("a.cs", "b.cs", "readme.md");
		g.Directories.Select(d => d.Name).Should().Equal("other", "src");
	}

	[Test]
	public void Escaped_wildcards_match_literally()
	{
		if (OperatingSystem.IsWindows())
			return; // on Windows a backslash is a separator; escape with [*] instead
		using var t = new Tree();
		File.WriteAllText(Path.Combine(t.Root, "weird[1]*.txt"), "x");
		t.Expand("weird\\[1\\]\\*.txt").Should().Equal("weird[1]*.txt");
		t.Expand("weird\\[1\\]*.txt").Should().Equal("weird[1]*.txt");
		t.Expand("weird[1]*.txt").Should().BeEmpty();
	}

	[Test]
	public void Globstar_does_not_follow_symbolic_links()
	{
		if (OperatingSystem.IsWindows())
			return;
		using var t = new Tree();
		Directory.CreateSymbolicLink(Path.Combine(t.Root, "src", "loop"), t.Root);
		var all = t.Expand("**/*.cs", GlobKind.Files);
		all.Should().NotContain(p => p.Contains("loop"));
		all.Should().Contain("a.cs");
		// An explicit segment does follow the link.
		t.Expand("src/loop/*.cs", GlobKind.Files).Should().Equal("src/loop/a.cs", "src/loop/b.cs");
	}

	[Test]
	public void Case_sensitivity_follows_the_platform_default()
	{
		using var t = new Tree();
		if (OperatingSystem.IsLinux())
			t.Expand("*.CS").Should().BeEmpty();
		else
			t.Expand("*.CS").Should().Equal("a.cs", "b.cs");
	}

	[Test]
	public void Tilde_expands_to_the_user_profile_directory()
	{
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		if (string.IsNullOrEmpty(home))
			return;
		new Glob("~").Matches.Select(m => m.FullName).Should().Equal(Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar));
		new Glob("~/").Matches.Should().HaveCount(1);
		new Glob("~/argh-glob-missing-" + Guid.NewGuid().ToString("N") + "/*").Matches.Should().BeEmpty();
		new Glob("~/*", GlobKind.Directories)
			.Matches
			.Select(m => m.FullName)
			.Should()
			.AllSatisfy(p => p.Should().StartWith(Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar)));
	}

	[Test]
	public void DescribeNoMatch_names_the_pattern_and_kind()
	{
		using var t = new Tree();
		new Glob("*.zzz", GlobKind.Files, t.Root).DescribeNoMatch().Should().Be("pattern '*.zzz' matched no files.");
		new Glob("*.zzz", GlobKind.Directories, t.Root).DescribeNoMatch().Should().Be("pattern '*.zzz' matched no directories.");
		new Glob("*.zzz", GlobKind.FilesAndDirectories, t.Root).DescribeNoMatch().Should().Be("pattern '*.zzz' matched no files or directories.");
		new Glob("nope.txt", GlobKind.Files, t.Root).DescribeNoMatch().Should().Be("'nope.txt' does not exist.");
		new Glob("src", GlobKind.Files, t.Root).DescribeNoMatch().Should().Be("'src' is not a file.");
		new Glob("a.cs", GlobKind.Directories, t.Root).DescribeNoMatch().Should().Be("'a.cs' is not a directory.");
	}

	[Test]
	public void Unreadable_or_missing_base_directory_yields_no_matches_rather_than_throwing()
	{
		new Glob("**/*.cs", GlobKind.Files, Path.Combine(Path.GetTempPath(), "argh-glob-nope-" + Guid.NewGuid().ToString("N"))).Matches.Should().BeEmpty();
	}

	[Test]
	public void ToString_returns_the_original_pattern()
	{
		var g = new Glob("src/**/*.cs");
		g.ToString().Should().Be("src/**/*.cs");
		g.Pattern.Should().Be("src/**/*.cs");
		g.Kind.Should().Be(GlobKind.FilesAndDirectories);
	}
}
