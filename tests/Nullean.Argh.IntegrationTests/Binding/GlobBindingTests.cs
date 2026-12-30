using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

public class GlobBindingTests : IDisposable
{
	private static readonly Dictionary<string, string> NoColor = new(StringComparer.Ordinal) { ["NO_COLOR"] = "1" };

	private readonly string _root = Path.Combine(Path.GetTempPath(), "argh-globcli-" + Guid.NewGuid().ToString("N"));

	public GlobBindingTests()
	{
		foreach (var f in new[] { "a.json", "b.json", "c.yaml", "notes.txt", "sub/d.json", "sub/e.txt", ".hidden.json", "empty-dir/.keep" })
		{
			var full = Path.Combine(_root, f);
			Directory.CreateDirectory(Path.GetDirectoryName(full)!);
			File.WriteAllText(full, "x");
		}
	}

	public void Dispose()
	{
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException) { }

		GC.SuppressFinalize(this);
	}

	private string P(string relative) => _root.Replace('\\', '/') + "/" + relative;

	private string F(string relative) => Path.GetFullPath(Path.Combine(_root, relative));

	private static string[] Lines(string text) => ConsoleOutput.Normalize(text).Split('\n', StringSplitOptions.RemoveEmptyEntries);

	// ── binding shapes ─────────────────────────────────────────────────────

	[Test]
	public void Flag_expands_a_pattern_into_ordinal_sorted_matches()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "flag", "--pattern", P("*.json"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r)).Should().Equal($"pattern:{P("*.json")}", $"file:{F("a.json")}", $"file:{F("b.json")}");
	}

	[Test]
	public void Flag_accepts_a_plain_path_as_a_literal_pattern_like_a_shell_expanded_token()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "flag", "--pattern", F("a.json"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r)).Should().Equal($"pattern:{F("a.json")}", $"file:{F("a.json")}");
	}

	[Test]
	public void Positional_glob_with_globstar_and_braces()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "positional", P("**/*.{json,txt}"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r))
			.Skip(1)
			.Should()
			.Equal($"file:{F("a.json")}", $"file:{F("b.json")}", $"file:{F("notes.txt")}", $"file:{F("sub/d.json")}", $"file:{F("sub/e.txt")}");
	}

	[Test]
	public void Optional_flag_absent_binds_null()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "optional");
		r.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(r).Trim().Should().Be("pattern:(null)");
	}

	[Test]
	public void Variadic_positionals_expand_each_pattern()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "variadic", P("*.yaml"), P("sub/*.txt"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r))
			.Should()
			.Equal($"pattern:{P("*.yaml")}", $"file:{F("c.yaml")}", $"pattern:{P("sub/*.txt")}", $"file:{F("sub/e.txt")}");
	}

	[Test]
	public void Repeated_flag_collects_every_pattern()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "repeated", "--pattern", P("*.yaml"), "--pattern", P("*.txt"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r))
			.Where(l => l.StartsWith("file:", StringComparison.Ordinal))
			.Should()
			.Equal($"file:{F("c.yaml")}", $"file:{F("notes.txt")}");
	}

	[Test]
	public void Dot_files_need_an_explicit_dot()
	{
		var star = CliHostRunner.Run(NoColor, "glob", "flag", "--pattern", P("*.json"));
		CliHostRunner.StdoutText(star).Should().NotContain(".hidden.json");
		var dot = CliHostRunner.Run(NoColor, "glob", "flag", "--pattern", P(".*.json"));
		dot.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(dot).Should().Contain($"file:{F(".hidden.json")}");
	}

	// ── kind attributes ────────────────────────────────────────────────────

	[Test]
	public void Files_attribute_ignores_directories()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "files-only", "--pattern", P("*"));
		r.ExitCode.Should().Be(0);
		var lines = Lines(CliHostRunner.StdoutText(r));
		lines.Should().NotContain(l => l.StartsWith("dir:", StringComparison.Ordinal));
		lines.Should().Contain($"file:{F("notes.txt")}");
	}

	[Test]
	public void Directories_attribute_ignores_files()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "directories-only", "--pattern", P("*"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r)).Skip(1).Should().Equal($"dir:{F("empty-dir")}", $"dir:{F("sub")}");
	}

	[Test]
	public void Files_attribute_on_a_directory_path_reports_it_is_not_a_file()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "files-only", "--pattern", F("sub"));
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain($"Error: --pattern: '{F("sub")}' is not a file.");
	}

	// ── no match ───────────────────────────────────────────────────────────

	[Test]
	public void No_match_is_an_error_by_default()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "flag", "--pattern", P("*.nope"));
		r.ExitCode.Should().Be(2);
		var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
		stderr.Should().Contain($"Error: --pattern: pattern '{P("*.nope")}' matched no files or directories.");
		stderr.Should().Contain("for usage.");
		CliHostRunner.StdoutText(r).Should().BeEmpty();
	}

	[Test]
	public void No_match_for_a_literal_path_says_it_does_not_exist()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "positional", F("missing.txt"));
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain($"Error: <pattern>: '{F("missing.txt")}' does not exist.");
	}

	[Test]
	public void AllowEmpty_accepts_no_match()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "may-be-empty", "--pattern", P("*.nope"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r)).Should().Equal($"pattern:{P("*.nope")}");
	}

	[Test]
	public void Variadic_reports_every_pattern_that_matched_nothing()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "variadic", P("*.json"), P("*.one"), P("*.two"));
		r.ExitCode.Should().Be(2);
		var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
		stderr.Should().Contain($"pattern '{P("*.one")}' matched no").And.Contain($"pattern '{P("*.two")}' matched no");
		stderr.Should().NotContain(P("*.json") + "' matched");
	}

	// ── per-match validation ───────────────────────────────────────────────

	[Test]
	public void Extension_check_applies_to_every_match_and_reports_all_failures()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "checked", "--pattern", P("*"));
		// FileExtensions implies files, so the directories are not reported; c.yaml is allowed, notes.txt is not.
		r.ExitCode.Should().Be(2);
		var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
		stderr.Should().Contain($"Error: --pattern: {F("notes.txt")}: extension must be one of: json, yaml.");
		stderr.Should().NotContain("a.json").And.NotContain("c.yaml").And.NotContain("sub:");
	}

	[Test]
	public void Extension_check_passes_when_every_match_has_an_allowed_extension()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "checked", "--pattern", P("*.{json,yaml}"));
		r.ExitCode.Should().Be(0);
		Lines(CliHostRunner.StdoutText(r)).Skip(1).Should().Equal($"file:{F("a.json")}", $"file:{F("b.json")}", $"file:{F("c.yaml")}");
	}

	[Test]
	public void Variadic_extension_check_collects_failures_across_patterns()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "checked-variadic", P("*.json"), P("*.txt"), P("sub/*"));
		r.ExitCode.Should().Be(2);
		var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
		stderr.Should().Contain($"Error: <patterns>: {F("notes.txt")}: extension must be one of: json.");
		stderr.Should().Contain($"Error: <patterns>: {F("sub/e.txt")}: extension must be one of: json.");
		stderr.Should().NotContain("a.json").And.NotContain("d.json");
	}

	[Test]
	public void Match_count_bounds_apply_to_a_scalar_glob()
	{
		var tooFew = CliHostRunner.Run(NoColor, "glob", "counted", "--pattern", P("*.yaml"));
		tooFew.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(tooFew)).Should().Contain("produced 1 match(es), expected between 2 and 3.");

		var tooMany = CliHostRunner.Run(NoColor, "glob", "counted", "--pattern", P("**/*.*"));
		tooMany.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(tooMany)).Should().Contain("expected between 2 and 3.");

		var ok = CliHostRunner.Run(NoColor, "glob", "counted", "--pattern", P("*.json"));
		ok.ExitCode.Should().Be(0);
	}

	[Test]
	public void Min_length_on_a_collection_counts_patterns_not_matches()
	{
		var one = CliHostRunner.Run(NoColor, "glob", "counted-patterns", P("*.json"));
		one.ExitCode.Should().Be(2);
		var two = CliHostRunner.Run(NoColor, "glob", "counted-patterns", P("*.json"), P("*.yaml"));
		two.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(two).Trim().Should().Be("patterns:2");
	}

	// ── help and schema ────────────────────────────────────────────────────

	[Test]
	public void Help_shows_the_glob_type_hint_and_validation_tokens()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "checked", "--help");
		r.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		text.Should().Contain("--pattern <glob>");
		text.Should().Contain("[existing]").And.Contain("[no symlinks]").And.Contain("[extensions: json|yaml]");

		var empty = ConsoleOutput.Normalize(CliHostRunner.StdoutText(CliHostRunner.Run(NoColor, "glob", "may-be-empty", "--help")));
		empty.Should().Contain("[may match nothing]");
		var dirs = ConsoleOutput.Normalize(CliHostRunner.StdoutText(CliHostRunner.Run(NoColor, "glob", "directories-only", "--help")));
		dirs.Should().Contain("[directories]");
		var counted = ConsoleOutput.Normalize(CliHostRunner.StdoutText(CliHostRunner.Run(NoColor, "glob", "counted", "--help")));
		counted.Should().Contain("[files]").And.Contain("[min-matches: 2]").And.Contain("[max-matches: 3]");
	}

	[Test]
	public void Schema_describes_globs_as_strings_with_a_count_constraint()
	{
		var r = CliHostRunner.Run(NoColor, "__schema");
		r.ExitCode.Should().Be(0);
		var json = CliHostRunner.StdoutText(r);
		// cli-schema v1 has no kind for these Argh behaviours, so they stay out; the match count is a plain count.
		json.Should().Contain("\"count\"").And.NotContain("\"allowEmpty\"").And.NotContain("\"matchCount\"").And.NotContain("\"directories\"");
	}

	[Test]
	public void Invalid_pattern_is_a_parse_error()
	{
		var r = CliHostRunner.Run(NoColor, "glob", "flag", "--pattern", string.Concat(Enumerable.Repeat("{a,b}", 11)));
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("invalid value for --pattern").And.Contain("1024");
	}
}
