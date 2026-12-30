# Globs

`Glob` binds a pattern such as `src/**/*.cs` and expands it against the filesystem. Use it where a user should be able to name many files at once: as a flag, as an `[Argument]`, as a repeatable `List<Glob>`, or as a variadic `[Argument] Glob[]`.

```csharp
public static void Format([Argument][Files][FileExtensions(Extensions = "cs")] Glob[] paths)
{
    foreach (var pattern in paths)
        foreach (var file in pattern.Files)
            Console.WriteLine(file.FullName);
}
```

```
$ myapp format "src/**/*.cs" Program.cs
```

`Glob` lives in `Nullean.Argh.Interfaces` (namespace `Nullean.Argh`). It is hand-written: no reflection, no regular expressions, no extra package, so it works under Native AOT.

## Pattern syntax

| Syntax | Matches |
|--------|---------|
| `*` | any characters within one path segment (never `/`) |
| `?` | exactly one character |
| `**` as a whole segment | zero or more directories. As the last segment it matches everything below, not the directory itself |
| `[abc]`, `[a-z]`, `[!abc]` or `[^abc]` | one character from (or, negated, not from) the set. A `]` first in the set is literal |
| `{a,b}` | either alternative. Nests, and may contain `/` (`{src,test}/**/*.cs`). `{a}` with no comma is literal text |
| `\x` | the character `x`, literally (`\*`, `\[`, `\{`) |
| a trailing `/` | directories only (`src/*/`) |
| `~`, `~/…` | the user profile directory, like [`[ExpandUserProfile]`](../features/validation.md#filesystem-path-validation) |

A pattern without a wildcard is a literal path, so a plain path always works.

A pattern with more than 1024 brace alternatives is rejected (`Error: invalid value for --paths: '…': pattern expands to more than 1024 alternatives.`).

### Dot files

Names starting with `.` are matched only by a segment that starts with a literal `.`. `*.json` skips `.eslintrc.json`, `.*.json` finds it, and `**` never descends into `.git` or any other dot directory. Name the directory yourself to go in: `**/.github/*.yml` works, because `.github` is written out. Only the leading dot counts; the Windows *hidden* attribute is ignored.

### Symbolic links

`**` does not follow symbolic links to directories, so a link back up the tree cannot loop. A segment you write explicitly (`src/link/*.cs`) does follow it. Use `[RejectSymbolicLinks]` to fail on links among the matches.

### Case sensitivity

Names compare ordinally, so `*.CS` does not match `a.cs` on Linux. On Windows and macOS, whose default filesystems ignore case, wildcards ignore case too. Literal segments (`Src/a.cs`) are looked up by the operating system and follow the filesystem.

### Separators and Windows

Always write `/`. On Windows a `\` is also read as a separator, and drive-letter and UNC roots (`C:/work/**/*.cs`) are understood. Because `\` is a separator there it cannot escape: write `[*]` for a literal `*`. On other platforms `\` escapes.

### Ordering

Results are sorted by their full path with an ordinal comparison, so the same tree always yields the same order. Duplicates, for example from overlapping alternatives, appear once.

## Shell expansion

A Unix shell expands an unquoted `src/*.cs` before your program starts, so a `Glob` receives the file names as plain tokens. They are literal patterns and bind exactly as before. Windows shells do not expand, so `Glob` expands for them. Quote the pattern (`"src/**/*.cs"`) when you want the program, not the shell, to expand it; that is the only way `**` behaves the same everywhere.

A file whose name contains a wildcard character, handed over by the shell as a plain token, is read as a pattern. Escape it (`\[`) or quote the pattern if that matters.

:::{note}
`--` as an end-of-options marker is not supported by Nullean.Argh, so a pattern that starts with `-` cannot be passed as a positional.
:::

## No match is an error

A pattern that matches nothing fails with exit code 2:

```
$ myapp format "src/**/*.cx"
Error: <paths>: pattern 'src/**/*.cx' matched no files.
Run 'myapp format --help' for usage.
```

For a literal path the message names the problem instead: `'missing.cs' does not exist.`, or `'src' is not a file.` when `[Files]` is set and the path is a directory. Every pattern that matched nothing is reported together. Add `[AllowEmpty]` to accept an empty result.

## Files, directories and counts

| Attribute | Effect | Help token |
|-----------|--------|------------|
| `[Files]` | match files only | `[files]` |
| `[Directories]` | match directories only | `[directories]` |
| `[AllowEmpty]` | a pattern that matches nothing is not an error | `[may match nothing]` |
| `[MinLength(n)]` / `[MaxLength(n)]` / `[Length(min, max)]` on a `Glob` | number of **matches** | `[min-matches: n]` / `[max-matches: n]` |

Without `[Files]` or `[Directories]` both files and directories match, like a shell. `[FileExtensions]` only makes sense for files, so it implies `[Files]`.

On a collection (`Glob[]`, `List<Glob>`) `[MinLength]` and friends count the **patterns**, as for every collection (see [Collection validation](../features/validation.md#collection-validation)), not the matches.

## Validation of every match

The filesystem attributes apply to **each matched entry**, and every failing match is reported together, as for [collections of `FileInfo`](../features/validation.md#collections-of-fileinfo-directoryinfo):

| Attribute | On a `Glob` |
|-----------|-------------|
| `[Existing]` | each match still exists when checked |
| `[RejectSymbolicLinks]` | no match may be a symbolic link or reparse point |
| `[FileExtensions(Extensions = "…")]` | every match has one of the extensions (implies `[Files]`) |

```
$ myapp lint "*"
Error: --pattern: /work/notes.txt: extension must be one of: json, yaml.
Error: --pattern: /work/readme.md: extension must be one of: json, yaml.
```

Build-time errors (`AGH0043`) catch misuse: `[Files]`, `[Directories]` or `[AllowEmpty]` on any other type, `[Files]` together with `[Directories]`, `[FileExtensions]` together with `[Directories]`, and `[NonExisting]` or `[ExpandUserProfile]` on a `Glob` (a glob only matches paths that exist, and always expands `~`).

## Using the result

```csharp
public sealed class Glob
{
    public string Pattern { get; }
    public GlobKind Kind { get; }                       // FilesAndDirectories, Files, Directories
    public bool IsLiteral { get; }
    public IReadOnlyList<FileSystemInfo> Matches { get; } // expanded once, cached
    public IReadOnlyList<FileInfo> Files { get; }
    public IReadOnlyList<DirectoryInfo> Directories { get; }
    public IReadOnlyList<FileSystemInfo> Expand(string? baseDirectory = null); // walk again
    public static bool IsMatch(string pattern, string path, bool ignoreCase = false);
}
```

`Matches` is computed when the validation runs and then reused, so your handler sees the same snapshot the checks saw. Relative patterns resolve against the current directory; `new Glob(pattern, kind, baseDirectory)` and `Expand(baseDirectory)` take another root. `Glob.IsMatch` tests a relative path against a pattern without touching the disk, which is handy in tests or for filtering a list you already have.

Matching is polynomial in the pattern and name lengths: there is no regular expression and no exponential backtracking, whatever the pattern.

## Help and schema

The placeholder is `<glob>`. `__schema` reports the parameter as a `string` and reports `existing`, `rejectSymbolicLinks`, `fileExtensions` and a match-count limit as `count`. `[Files]`, `[Directories]` and `[AllowEmpty]` are not cli-schema constraint kinds and are left out.
