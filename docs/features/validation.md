# Validation

Annotate parameters (or `[AsParameters]` members) with standard `System.ComponentModel.DataAnnotations` attributes, optionally combined with Nullean.Argh filesystem attributes. The source generator reads the attributes at build time and emits inline validation checks. No reflection, no `Validator.ValidateObject` call, AOT-safe.

Constraint hints appear in `--help` after the description. Failures print to stderr and exit with code 2.

## Example

```csharp
public static void Deploy(
    [Range(1, 65535)]                          int port,
    [StringLength(64, MinimumLength = 2)]      string name,
    [AllowedValues("dev", "staging", "prod")]  string env,
    [RegularExpression(@"^[a-z0-9\-]+$")]      string slug,
    [UriScheme("https")]                       Uri endpoint)
{ … }
```

```
$ myapp deploy --port 99999
Error: --port: value must be between 1 and 65535.
Run 'myapp deploy --help' for usage.

$ myapp deploy --help
Options:
  --port <int>       [required] [range: 1-65535]
  --name <string>    [required] [length: 2-64]
  --env <string>     [required] [allowed: dev|staging|prod]
  --slug <string>    [required] [pattern: ^[a-z0-9\-]+$]
  --endpoint <uri>   [required] [schemes: https]
```

## DataAnnotations reference

:::{dropdown} Full attribute reference table
| Attribute | Applies to | Validates | Help token |
|-----------|------------|-----------|-----------|
| `[Range(min, max)]` | numeric | value within bounds | `[range: min-max]`, `[range: min..max]` with a negative limit, or `[min: n]` / `[max: n]` when one side has no limit |
| `[StringLength(max)]` | `string` | string length | `[max-length: n]` |
| `[StringLength(max, MinimumLength = min)]` | `string` | string length | `[length: min-max]` |
| `[MinLength(n)]` / `[MaxLength(n)]` | `string` | string length | `[min-length: n]` / `[max-length: n]` |
| `[MinLength(n)]` / `[MaxLength(n)]` | collection | item count | `[min-count: n]` / `[max-count: n]` |
| `[Length(min, max)]` (.NET 8) | `string` | string length | `[length: min-max]` |
| `[Length(min, max)]` (.NET 8) | collection | item count | `[count: min-max]` |
| `[RegularExpression(pattern)]` | `string` | regex match | `[pattern: …]` |
| `[AllowedValues(v1, v2, …)]` (.NET 8) | any | value in set | `[allowed: v1\|v2\|…]` |
| `[DeniedValues(v1, v2, …)]` (.NET 8) | any | value not in set | `[denied: v1\|v2\|…]` |
| `[EmailAddress]` | `string` | `user@host` shape | `[email]` |
| `[Url]` | `string` | absolute URL | `[url]` |
| `[Url]` | `Uri` | http or https | `[schemes: http\|https]` |
| `[FileExtensions(Extensions="json,yaml")]` | `FileInfo` (incl. collections) | file extension | `[extensions: json\|yaml]` |
| `[UriScheme("https")]` | `Uri` | URI scheme | `[schemes: https]` |
:::

## Unbounded `[Range]` limits

A bound at the parameter type's own `MinValue` or `MaxValue`, or an infinity, means "no limit":

```csharp
public static void Fetch([Range(1, int.MaxValue)] int retries) { … } // at least 1
```

Help shows `[min: 1]`, and `0` fails with "value must be at least 1."

`RangeAttribute` has no `decimal` constructor. On a `decimal` parameter, `[Range(0.1, 0.3)]` checks against exactly `0.1m` and `0.3m`. `[Range(typeof(decimal), "0.1", "0.3")]` works too. The text is read at build time with the invariant culture, and `AGH0047` reports a bound that isn't a number.

The same attributes also work on members of global and namespace options types.

## Collection validation

When `[MinLength]` / `[MaxLength]` / `[Length]` is applied to a collection parameter (`T[]`, `List<T>`, `IEnumerable<T>`, `ImmutableArray<T>`, `HashSet<T>`, etc.), it validates the **number of items**, not string length:

```csharp
public static void Process([MaxLength(5)] List<string> files) { … } // max 5 --file flags

public static void Archive([Argument][MinLength(2)][MaxLength(10)] string[] files) { … } // 2-10 positional items
```

:::{note}
Enum parameters automatically show `One of: <member1|member2>` in help, followed by the `<summary>` of each documented member (not for `System` enums). The enum type itself enforces the constraint with no extra attribute needed.
:::

## Filesystem path validation

These attributes apply to `FileInfo` / `DirectoryInfo` / `FileSystemInfo` parameters (including on `[AsParameters]` members and `[Argument]` positionals). Incompatible combinations (such as `[Existing]` with `[NonExisting]`) are diagnosed at compile time, as is applying `[FileExtensions]` to a `DirectoryInfo`.

| Attribute | Applies to | Help token |
|-----------|------------|------------|
| `[Existing]` | `FileInfo`, `DirectoryInfo` or `FileSystemInfo` | `[existing]` |
| `[NonExisting]` | `FileInfo`, `DirectoryInfo` or `FileSystemInfo` | `[unused path]` |
| `[RejectSymbolicLinks]` | `FileInfo`, `DirectoryInfo` or `FileSystemInfo` | `[no symlinks]` |
| `[ExpandUserProfile]` | `FileInfo`, `DirectoryInfo` or `FileSystemInfo` | `[expand ~ profile]` |
| `[FileExtensions(Extensions="…")]` | `FileInfo` only | `[extensions: …]` |

:::{important}
`[RejectSymbolicLinks]` runs before existence checks. A symlink pointing to a real path still fails when symlink rejection is enabled.
:::

### Example

```csharp
public static Task<int> Lint(
    [Existing][FileExtensions(Extensions="json")][RejectSymbolicLinks] FileInfo manifest,
    [ExpandUserProfile][Existing] DirectoryInfo outDir)
{ … }
```

Failures produce stderr messages such as *file does not exist* or *path must not be a symbolic link* (exit code 2).

### Collections of FileInfo / DirectoryInfo

All five filesystem attributes also work on a collection of `FileInfo` / `DirectoryInfo` — `List<FileInfo>`, `FileInfo[]`, `DirectoryInfo[]`, etc. — including a variadic `[Argument]` collection (`FileInfo[]`/`params FileInfo[]`). Each attribute is applied **per item**, and every failing item is reported together in a single error, not just the first one encountered:

```csharp
public static void Ingest(
    [Existing][FileExtensions(Extensions = "json,yaml")] List<FileInfo> configs) { … }

public static void Archive(
    [Argument][Existing][FileExtensions(Extensions = "zip")] FileInfo[] files) { … }
```

```
$ myapp ingest --configs a.json --configs missing.txt --configs b.png
Error: --configs: /path/missing.txt: file does not exist.
Error: --configs: /path/b.png: extension must be one of: json, yaml.
Run 'myapp ingest --help' for usage.
```

`[MinLength]` / `[MaxLength]` / `[Length]` on the same collection continue to validate item *count* (see [Collection validation](#collection-validation) above) and combine with the per-item filesystem checks.

### Globs

[`Glob`](../parameters/globs.md) parameters accept `[Existing]`, `[RejectSymbolicLinks]` and `[FileExtensions]`, applied to every matched file with all failures reported together. A glob that matches nothing is an error unless `[AllowEmpty]`; `[Files]` and `[Directories]` choose what may match, and `[MinLength]` / `[MaxLength]` on a single `Glob` bound the number of matches.

| Attribute | Applies to | Help token |
|-----------|------------|------------|
| `[Files]` | `Glob` | `[files]` |
| `[Directories]` | `Glob` | `[directories]` |
| `[AllowEmpty]` | `Glob` | `[may match nothing]` |

## Schema integration

Validations include JSON `kind` values in `__schema` output: `existing`, `nonExisting`, `rejectSymbolicLinks`, `expandUserProfile`. For a `Glob`, a match-count limit is reported as `count`. `[Files]`, `[Directories]` and `[AllowEmpty]` are not cli-schema constraint kinds and are left out of the schema.

Validation also runs through the `TryParseArgh` static extension emitted for `[AsParameters]` DTOs, so unit tests can assert constraints without spawning a subprocess.

## Custom validators

For rules attributes cannot express (a port that must be free of conflicts with another flag, rules that come from a domain model), register a validator for an `[AsParameters]` or global/namespace options type. It runs right after the built-in checks, and a failure prints exactly like one of them: the error, the flag's help rows, the `Run '...' for usage.` line, and exit code 2.

```csharp
using Nullean.Argh.Validation;

ArghValidation.Register<ServeOptions>(o =>
    o.Port > 1024 ? [] : [new ArghValidationError("must be above 1024", nameof(ServeOptions.Port))]);
```

```
$ myapp serve --port 80
Error: --port: must be above 1024
```

The member name in `ArghValidationError` is turned into its flag (`--port`); an error without a member is printed as `Error: <message>`. The validators of the object's type and of all its base types run, the most derived first. Register them at startup, before `RunAsync`. With none registered the generated code skips the check entirely. `TryParseArgh` runs the registered validator too and returns `false` on failure, so tests cover it without a subprocess.
