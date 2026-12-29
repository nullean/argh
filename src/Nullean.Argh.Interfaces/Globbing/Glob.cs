using System.Runtime.InteropServices;

namespace Nullean.Argh;

/// <summary>Which filesystem entries a <see cref="Glob"/> may match.</summary>
public enum GlobKind
{
	/// <summary>Files and directories (what a Unix shell matches).</summary>
	FilesAndDirectories = 0,

	/// <summary>Files only.</summary>
	Files = 1,

	/// <summary>Directories only.</summary>
	Directories = 2
}

/// <summary>
/// A glob pattern that can be bound as a CLI flag, an <c>[Argument]</c> or a collection element, and expanded against the
/// filesystem. Hand-written, allocation-light and reflection-free: it works under Native AOT and adds no package dependency.
/// <para>
/// Syntax: <c>*</c> (any characters within one path segment), <c>?</c> (one character), <c>**</c> as a whole segment
/// (zero or more directories; a trailing <c>**</c> matches everything below), <c>[abc]</c> / <c>[a-z]</c> / <c>[!abc]</c>
/// character classes, <c>{a,b}</c> alternatives (nestable, may contain <c>/</c>) and <c>\x</c> to escape a character.
/// A pattern with no wildcard is a literal path. Separators are always <c>/</c>; on Windows a <c>\</c> is also read as a
/// separator (and therefore cannot escape; use <c>[*]</c>). A leading <c>~</c> or <c>~/</c> is the user profile directory.
/// </para>
/// <para>
/// Names starting with <c>.</c> are matched only by a segment that starts with a literal <c>.</c>, and <c>**</c> does not
/// descend into them. <c>**</c> does not follow symbolic links, so it cannot loop. Results are sorted by ordinal full path.
/// Names compare case-sensitively except on Windows and macOS, where the default filesystems are case-insensitive.
/// A pattern that expands to more than <see cref="MaxAlternatives"/> brace alternatives is rejected.
/// Matching is polynomial (no regular expressions, no exponential backtracking).
/// </para>
/// </summary>
public sealed class Glob
{
	/// <summary>Upper bound on the number of alternatives a pattern with <c>{a,b}</c> groups may expand to.</summary>
	public const int MaxAlternatives = 1024;

	private static readonly bool WindowsSeparators = Path.DirectorySeparatorChar == '\\';

	private static readonly bool DefaultIgnoreCase = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

	private readonly Variant[] _variants;
	private volatile IReadOnlyList<FileSystemInfo>? _matches;

	/// <summary>Creates a glob; throws <see cref="ArgumentException"/> when <paramref name="pattern"/> is not usable (see <see cref="TryParse"/>).</summary>
	/// <param name="pattern">The pattern, e.g. <c>src/**/*.cs</c>.</param>
	/// <param name="kind">Which entries may match.</param>
	/// <param name="baseDirectory">Directory relative patterns resolve against; defaults to the current directory at expansion time.</param>
	public Glob(string pattern, GlobKind kind = GlobKind.FilesAndDirectories, string? baseDirectory = null)
	{
		if (!TryBuild(pattern, out var variants, out var error))
			throw new ArgumentException(error, nameof(pattern));
		Pattern = pattern;
		Kind = kind;
		BaseDirectory = baseDirectory;
		_variants = variants!;
	}

	private Glob(string pattern, GlobKind kind, string? baseDirectory, Variant[] variants)
	{
		Pattern = pattern;
		Kind = kind;
		BaseDirectory = baseDirectory;
		_variants = variants;
	}

	/// <summary>The pattern exactly as the user typed it.</summary>
	public string Pattern { get; }

	/// <summary>Which entries may match.</summary>
	public GlobKind Kind { get; }

	/// <summary>The directory relative patterns resolve against, or <c>null</c> for the current directory.</summary>
	public string? BaseDirectory { get; }

	/// <summary>True when the pattern names a single path (no wildcard and no alternatives).</summary>
	public bool IsLiteral => _variants.Length == 1 && _variants[0].IsLiteral;

	/// <summary>
	/// The entries the pattern matches, expanded once on first access and cached. Files and directories as
	/// <see cref="FileInfo"/> and <see cref="DirectoryInfo"/>, ordinal-sorted by full path.
	/// </summary>
	public IReadOnlyList<FileSystemInfo> Matches => _matches ??= Expand(null);

	/// <summary>The matched files (see <see cref="Matches"/>).</summary>
	public IReadOnlyList<FileInfo> Files => Matches.OfType<FileInfo>().ToList();

	/// <summary>The matched directories (see <see cref="Matches"/>).</summary>
	public IReadOnlyList<DirectoryInfo> Directories => Matches.OfType<DirectoryInfo>().ToList();

	/// <summary>Parses <paramref name="text"/> without throwing.</summary>
	public static bool TryParse(string? text, GlobKind kind, out Glob? glob, out string? error)
	{
		glob = null;
		if (!TryBuild(text, out var variants, out error))
			return false;
		glob = new Glob(text!, kind, null, variants!);
		return true;
	}

	/// <summary>Walks the filesystem now (uncached) and returns the matches, ordinal-sorted by full path.</summary>
	/// <param name="baseDirectory">Overrides <see cref="BaseDirectory"/> for relative patterns.</param>
	public IReadOnlyList<FileSystemInfo> Expand(string? baseDirectory = null)
	{
		var start = Path.GetFullPath(baseDirectory ?? BaseDirectory ?? Directory.GetCurrentDirectory());
		var results = new Dictionary<string, FileSystemInfo>(StringComparer.Ordinal);
		foreach (var v in _variants)
		{
			var dir = start;
			if (v.Home)
			{
				dir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
				if (string.IsNullOrEmpty(dir))
					continue;
			}
			else if (v.Root is not null)
				dir = v.Root;

			if (v.Segments.Length == 0)
			{
				if (Kind != GlobKind.Files && Directory.Exists(dir))
					results[dir] = new DirectoryInfo(dir);
				continue;
			}

			var walker = new Walker(Kind, v.DirectoryOnly, DefaultIgnoreCase, results);
			walker.Walk(dir, v.Segments, 0);
		}

		var list = new List<FileSystemInfo>(results.Values);
		list.Sort(static (a, b) => string.CompareOrdinal(a.FullName, b.FullName));
		return list;
	}

	/// <summary>Why nothing matched, phrased for an error message (without the <c>Error: --flag:</c> prefix).</summary>
	public string DescribeNoMatch()
	{
		if (!IsLiteral)
		{
			var what = Kind switch
			{
				GlobKind.Files => "files",
				GlobKind.Directories => "directories",
				_ => "files or directories"
			};
			return $"pattern '{Pattern}' matched no {what}.";
		}

		if (Kind != GlobKind.FilesAndDirectories)
		{
			var any = new Glob(Pattern, GlobKind.FilesAndDirectories, BaseDirectory);
			if (any.Matches.Count > 0)
				return Kind == GlobKind.Files ? $"'{Pattern}' is not a file." : $"'{Pattern}' is not a directory.";
		}

		return $"'{Pattern}' does not exist.";
	}

	/// <summary>Returns <see cref="Pattern"/>.</summary>
	public override string ToString() => Pattern;

	/// <summary>
	/// Tests a relative, <c>/</c>-separated path against a pattern without touching the filesystem.
	/// Leading, trailing and doubled slashes are ignored (so a trailing <c>/</c> does not restrict to directories here).
	/// A backslash always escapes. <c>~</c> and absolute roots get no special treatment.
	/// </summary>
	public static bool IsMatch(string pattern, string path, bool ignoreCase = false)
	{
		if (!TryExpandBraces(pattern, out var alternatives))
			return false;
		var parts = path.Split(['/'], StringSplitOptions.RemoveEmptyEntries);
		foreach (var alt in alternatives)
		{
			var segs = ParseSegments(alt, out _);
			if (MatchSegments(segs, parts, ignoreCase))
				return true;
		}

		return false;
	}

	// ── parsing ─────────────────────────────────────────────────────────────

	private sealed class Variant
	{
		public bool Home;
		public string? Root;
		public Segment[] Segments = [];
		public bool DirectoryOnly;
		public bool IsLiteral;
	}

	private sealed class Segment
	{
		public string? Literal;
		public bool GlobStar;
		public Token[] Tokens = [];
	}

	private enum TokenType : byte
	{
		Literal,
		Any,
		Star,
		Class
	}

	private readonly struct Token
	{
		public Token(TokenType type, int cp = 0, bool negate = false, int[]? ranges = null)
		{
			Type = type;
			Cp = cp;
			Negate = negate;
			Ranges = ranges;
		}

		public TokenType Type { get; }
		public int Cp { get; }
		public bool Negate { get; }
		public int[]? Ranges { get; }
	}

	private static bool TryBuild(string? pattern, out Variant[]? variants, out string? error)
	{
		variants = null;
		if (string.IsNullOrWhiteSpace(pattern))
		{
			error = "pattern must not be empty.";
			return false;
		}

		var text = WindowsSeparators ? pattern!.Replace('\\', '/') : pattern!;
		if (!TryExpandBraces(text, out var alternatives))
		{
			error = $"pattern expands to more than {MaxAlternatives} alternatives.";
			return false;
		}

		var list = new Variant[alternatives.Count];
		for (var i = 0; i < alternatives.Count; i++)
		{
			var alt = alternatives[i];
			var v = new Variant();
			if (alt == "~" || alt.StartsWith("~/", StringComparison.Ordinal))
			{
				v.Home = true;
				alt = alt.Substring(1);
			}
			else if (Path.IsPathRooted(alt))
			{
				var root = Path.GetPathRoot(alt);
				if (!string.IsNullOrEmpty(root) && root!.IndexOfAny(['*', '?', '[']) < 0)
				{
					v.Root = root;
					alt = alt.Substring(root.Length);
				}
			}

			v.Segments = ParseSegments(alt, out var dirOnly);
			v.DirectoryOnly = dirOnly;
			v.IsLiteral = v.Segments.All(static s => s.Literal is not null);
			list[i] = v;
		}

		variants = list;
		error = null;
		return true;
	}

	private static Segment[] ParseSegments(string pattern, out bool directoryOnly)
	{
		directoryOnly = pattern.Length > 1 && pattern[pattern.Length - 1] == '/';
		var result = new List<Segment>();
		foreach (var raw in pattern.Split('/'))
		{
			if (raw.Length == 0 || raw == ".")
				continue;
			if (raw == "**")
			{
				if (result.Count == 0 || !result[result.Count - 1].GlobStar)
					result.Add(new Segment { GlobStar = true });
				continue;
			}

			result.Add(CompileSegment(raw));
		}

		// A trailing ** means "everything below": ** / *  (so it never matches the directory itself and skips dot entries).
		if (result.Count > 0 && result[result.Count - 1].GlobStar)
			result.Add(CompileSegment("*"));

		return result.ToArray();
	}

	private static Segment CompileSegment(string raw)
	{
		var tokens = new List<Token>();
		var literal = new System.Text.StringBuilder();
		var wild = false;
		var i = 0;
		while (i < raw.Length)
		{
			var c = raw[i];
			if (c == '\\' && i + 1 < raw.Length)
			{
				var cp = ReadCp(raw, i + 1, out var len);
				tokens.Add(new Token(TokenType.Literal, cp));
				literal.Append(raw, i + 1, len);
				i += 1 + len;
			}
			else if (c == '*')
			{
				wild = true;
				if (tokens.Count == 0 || tokens[tokens.Count - 1].Type != TokenType.Star)
					tokens.Add(new Token(TokenType.Star));
				i++;
			}
			else if (c == '?')
			{
				wild = true;
				tokens.Add(new Token(TokenType.Any));
				i++;
			}
			else if (c == '[' && TryParseClass(raw, i, out var cls, out var next))
			{
				wild = true;
				tokens.Add(cls);
				i = next;
			}
			else
			{
				var cp = ReadCp(raw, i, out var len);
				tokens.Add(new Token(TokenType.Literal, cp));
				literal.Append(raw, i, len);
				i += len;
			}
		}

		return wild ? new Segment { Tokens = tokens.ToArray() } : new Segment { Literal = literal.ToString(), Tokens = tokens.ToArray() };
	}

	private static int ReadCp(string s, int i, out int len)
	{
		if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
		{
			len = 2;
			return char.ConvertToUtf32(s[i], s[i + 1]);
		}

		len = 1;
		return s[i];
	}

	private static bool TryParseClass(string s, int start, out Token token, out int next)
	{
		token = default;
		next = start;
		var j = start + 1;
		var negate = false;
		if (j < s.Length && (s[j] == '!' || s[j] == '^'))
		{
			negate = true;
			j++;
		}

		var ranges = new List<int>();
		var first = true;
		while (j < s.Length)
		{
			var c = s[j];
			if (c == ']' && !first)
			{
				token = new Token(TokenType.Class, 0, negate, ranges.ToArray());
				next = j + 1;
				return true;
			}

			first = false;
			var lo = ReadClassCp(s, ref j);
			if (j + 1 < s.Length && s[j] == '-' && s[j + 1] != ']')
			{
				j++;
				var hi = ReadClassCp(s, ref j);
				ranges.Add(lo);
				ranges.Add(hi);
			}
			else
			{
				ranges.Add(lo);
				ranges.Add(lo);
			}
		}

		return false;
	}

	private static int ReadClassCp(string s, ref int j)
	{
		if (s[j] == '\\' && j + 1 < s.Length)
			j++;
		var cp = ReadCp(s, j, out var len);
		j += len;
		return cp;
	}

	// ── brace expansion ─────────────────────────────────────────────────────

	private static bool TryExpandBraces(string pattern, out List<string> result)
	{
		result = [];
		var stack = new Stack<string>();
		stack.Push(pattern);
		while (stack.Count > 0)
		{
			var cur = stack.Pop();
			if (!TryFindGroup(cur, out var open, out var close, out var alts))
			{
				result.Add(cur);
				if (result.Count > MaxAlternatives)
					return false;
				continue;
			}

			if (stack.Count + result.Count + alts.Count > MaxAlternatives)
				return false;
			var prefix = cur.Substring(0, open);
			var suffix = cur.Substring(close + 1);
			for (var k = alts.Count - 1; k >= 0; k--)
				stack.Push(prefix + cur.Substring(alts[k].Start, alts[k].End - alts[k].Start) + suffix);
		}

		return true;
	}

	private static bool TryFindGroup(string s, out int open, out int close, out List<(int Start, int End)> alts)
	{
		open = close = -1;
		alts = [];
		var i = 0;
		while (i < s.Length)
		{
			var c = s[i];
			if (c == '\\')
				i += 2;
			else if (c == '[' && TryParseClass(s, i, out _, out var next))
				i = next;
			else if (c == '{' && TryScanGroup(s, i, out var end, out var found))
			{
				open = i;
				close = end;
				alts = found;
				return true;
			}
			else
				i++;
		}

		return false;
	}

	private static bool TryScanGroup(string s, int open, out int close, out List<(int Start, int End)> alts)
	{
		close = -1;
		alts = [];
		var depth = 0;
		var segStart = open + 1;
		var i = open;
		while (i < s.Length)
		{
			var c = s[i];
			if (c == '\\')
			{
				i += 2;
				continue;
			}

			if (c == '[' && TryParseClass(s, i, out _, out var next))
			{
				i = next;
				continue;
			}

			if (c == '{')
				depth++;
			else if (c == '}')
			{
				depth--;
				if (depth == 0)
				{
					alts.Add((segStart, i));
					close = i;
					return alts.Count >= 2;
				}
			}
			else if (c == ',' && depth == 1)
			{
				alts.Add((segStart, i));
				segStart = i + 1;
			}

			i++;
		}

		return false;
	}

	// ── matching ────────────────────────────────────────────────────────────

	private static int Fold(int cp) => cp < 0x10000 ? char.ToUpperInvariant((char)cp) : cp;

	private static bool CpEquals(int a, int b, bool ic) => a == b || (ic && Fold(a) == Fold(b));

	private static bool InClass(in Token t, int cp, bool ic)
	{
		var hit = RangesContain(t.Ranges!, cp);
		if (!hit && ic && cp < 0x10000)
			hit = RangesContain(t.Ranges!, char.ToLowerInvariant((char)cp)) || RangesContain(t.Ranges!, char.ToUpperInvariant((char)cp));
		return hit != t.Negate;
	}

	private static bool RangesContain(int[] ranges, int cp)
	{
		for (var i = 0; i < ranges.Length; i += 2)
		{
			if (cp >= ranges[i] && cp <= ranges[i + 1])
				return true;
		}

		return false;
	}

	/// <summary>Matches one path segment against a compiled segment pattern. Iterative with single-star backtracking: O(n*m).</summary>
	private static bool MatchName(Segment seg, string name, bool ic)
	{
		if (seg.Literal is not null)
			return string.Equals(seg.Literal, name, ic ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

		var t = seg.Tokens;
		if (name.Length == 0)
			return false;
		if (name[0] == '.' && !(t.Length > 0 && t[0].Type == TokenType.Literal && t[0].Cp == '.'))
			return false;

		int ti = 0, si = 0, starT = -1, starS = 0;
		while (si < name.Length)
		{
			if (ti < t.Length && t[ti].Type == TokenType.Star)
			{
				starT = ti++;
				starS = si;
				continue;
			}

			if (ti < t.Length)
			{
				var cp = ReadCp(name, si, out var len);
				var tk = t[ti];
				var ok = tk.Type switch
				{
					TokenType.Literal => CpEquals(tk.Cp, cp, ic),
					TokenType.Any => true,
					_ => InClass(tk, cp, ic)
				};
				if (ok)
				{
					ti++;
					si += len;
					continue;
				}
			}

			if (starT < 0)
				return false;
			ti = starT + 1;
			ReadCp(name, starS, out var sl);
			starS += sl;
			si = starS;
		}

		while (ti < t.Length && t[ti].Type == TokenType.Star)
			ti++;
		return ti == t.Length;
	}

	private static bool MatchSegments(Segment[] pat, string[] path, bool ic)
	{
		int pi = 0, si = 0, starP = -1, starS = 0;
		while (si < path.Length)
		{
			if (pi < pat.Length && pat[pi].GlobStar)
			{
				starP = pi++;
				starS = si;
			}
			else if (pi < pat.Length && MatchName(pat[pi], path[si], ic))
			{
				pi++;
				si++;
			}
			else if (starP >= 0)
			{
				if (path[starS][0] == '.')
					return false;
				starS++;
				si = starS;
				pi = starP + 1;
			}
			else
				return false;
		}

		while (pi < pat.Length && pat[pi].GlobStar)
			pi++;
		return pi == pat.Length;
	}

	// ── filesystem walk ─────────────────────────────────────────────────────

	private sealed class Walker
	{
		private readonly GlobKind _kind;
		private readonly bool _dirOnly;
		private readonly bool _ic;
		private readonly Dictionary<string, FileSystemInfo> _results;

		public Walker(GlobKind kind, bool dirOnly, bool ic, Dictionary<string, FileSystemInfo> results)
		{
			_kind = kind;
			_dirOnly = dirOnly;
			_ic = ic;
			_results = results;
		}

		private bool Wants(bool isDirectory) =>
			_dirOnly
				? isDirectory && _kind != GlobKind.Files
				: _kind switch
				{
					GlobKind.Files => !isDirectory,
					GlobKind.Directories => isDirectory,
					_ => true
				};

		public void Walk(string dir, Segment[] segs, int i)
		{
			var seg = segs[i];
			var last = i == segs.Length - 1;
			if (seg.GlobStar)
			{
				Walk(dir, segs, i + 1);
				foreach (var sub in Children(dir))
				{
					if (sub is not DirectoryInfo d || d.Name[0] == '.' || IsLink(d))
						continue;
					Walk(d.FullName, segs, i);
				}

				return;
			}

			if (seg.Literal is not null)
			{
				var path = Path.Combine(dir, seg.Literal);
				if (last)
				{
					if (Directory.Exists(path))
					{
						if (Wants(true))
							_results[Path.GetFullPath(path)] = new DirectoryInfo(path);
					}
					else if (File.Exists(path) && Wants(false))
						_results[Path.GetFullPath(path)] = new FileInfo(path);
				}
				else if (Directory.Exists(path))
					Walk(path, segs, i + 1);

				return;
			}

			foreach (var e in Children(dir))
			{
				if (!MatchName(seg, e.Name, _ic))
					continue;
				var isDir = e is DirectoryInfo;
				if (last)
				{
					if (Wants(isDir))
						_results[e.FullName] = e;
				}
				else if (isDir)
					Walk(e.FullName, segs, i + 1);
			}
		}

		private static FileSystemInfo[] Children(string dir)
		{
			try
			{
				return new DirectoryInfo(dir).GetFileSystemInfos();
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				return [];
			}
		}

		private static bool IsLink(FileSystemInfo d)
		{
			try
			{
				return (d.Attributes & FileAttributes.ReparsePoint) != 0;
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				return true;
			}
		}
	}
}
