# Supported bindings

Every type Nullean.Argh binds out of the box, how each is parsed, and the validation that applies to it. The source generator reads your parameter types at build time, so this list is the complete set: a type that is not here needs an [`[ArgumentParser]`](custom-parsers.md).

:::{note}
A parameter that is a value type, delegate or array with no binding, and has no `[ArgumentParser]`, is a build error (`AGH0041`). A class or interface parameter is not reported, because it may be an options type or a type a string converts to.
:::

## Scalars

Numbers, dates and times parse with the invariant culture, whatever the machine's locale, unless the app [sets another culture or styles](index.md#culture-and-styles).

| Type | Accepts | Notes |
|------|---------|-------|
| `string` | the raw value | |
| `byte` | 0 to 255 | digits only |
| `char` | exactly one character | |
| `Guid` | any form `Guid.TryParse` accepts | |
| `int`, `long` | whole numbers | `1e3` and `1.0` are whole numbers too |
| `float`, `double`, `decimal` | decimal or exponent notation | no thousands separators by default |
| `bool` | a switch: `--verbose`, or a value: `--verbose=false` | never required; see [Booleans](#booleans) |
| `bool?` | `--verbose` or `--no-verbose` | absent means `null` |
| `DateTime`, `DateTimeOffset` | anything `TryParse` accepts, such as `2026-01-31T10:00:00Z` | round-trip kind, surrounding whitespace allowed by default |
| `DateOnly` | `2026-01-31` | |
| `TimeOnly` | `14:30`, `14:30:15` | |
| `TimeSpan` | `30s`, `5m`, `2h`, `7d`, or `1.02:03:04`, `00:30:00` | see [TimeSpan](#timespan) |
| `enum` | a member name, case-insensitive | numeric values are rejected; `[EnumValue("x")]` renames a member |
| `Uri` | absolute or relative | restrict with `[UriScheme]` or `[Url]` |
| `FileInfo`, `DirectoryInfo` | a path | no existence check unless you add `[Existing]`; see [Paths](#paths) |
| `FileSystemInfo` | a path to a file or a directory | a `DirectoryInfo` for an existing directory or a path ending in a separator, otherwise a `FileInfo` |
| `Glob` | a glob pattern | expanded and validated per match; see [Globs](globs.md) |
| any type that implements `IParsable<T>`, such as `short` or your own `OrderId` | whatever its `TryParse` accepts | .NET 8 and later; see [`IParsable<T>` types](index.md#iparsablet-types) |
| any type with `[ArgumentParser]` | whatever the parser accepts | see [custom parsers](custom-parsers.md) |
| C# 15 `union` | a case | see [unions](unions.md) |

Every numeric and temporal type above also binds as its nullable form (`int?`, `DateTime?`, ...). A nullable is optional and is `null` when the flag is absent. A parameter with no default and a non-nullable type is required.

### TimeSpan

A compact form is an integer followed by `s`, `m`, `h` or `d` (case-insensitive). Fractions and other units (`ms`, `w`, `1.5h`) are not compact forms. Anything else goes to `TimeSpan.TryParse`, so the standard `d.hh:mm:ss` shapes work. Constrain a `TimeSpan` with `[TimeSpanRange("1s", "1h")]`.

### Booleans

A plain `bool` is a switch: its presence means `true` and it is never required. When it's absent it has the parameter's default, and `--verbose=false` turns it off. [Boolean values](flags.md#boolean-values) lists the accepted spellings. A `bool?` gets a `--no-` negation, shown in help as `--[no-]verbose`, and the generator reports AGH0026 if a real `--no-verbose` flag would collide with it.

### Paths

`FileInfo`, `DirectoryInfo` and `FileSystemInfo` are the concrete `System.IO` types. The interfaces from `System.IO.Abstractions` (`IFileInfo`, `IDirectoryInfo`) are not bound. For several files, a pattern or a shell expansion, use a [`Glob`](globs.md).

A path flag that is optional is `null` when the value is empty or whitespace. `[ExpandUserProfile]` expands a leading `~` and makes the path absolute before it is bound. The filesystem attributes are listed under [validation](#validation).

## Collections

| Shape | As a flag | As an `[Argument]` |
|-------|-----------|--------------------|
| `T[]` | yes | yes, **variadic**, and it must be the last positional |
| `List<T>`, `IList<T>`, `ICollection<T>` | yes | no (AGH0008) |
| `IEnumerable<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>` | yes | no (AGH0008) |
| `ImmutableArray<T>` | yes, when the project references `System.Collections.Immutable` | no (AGH0008) |
| `HashSet<T>`, `ISet<T>`, `IReadOnlySet<T>` | yes, `T` must be a value type (AGH0028); a duplicate value is an error | no (AGH0008) |

Only single-dimension arrays are collections. `IImmutableList<T>` and other shapes are not recognised.

The element type can be any scalar in the table, including `FileInfo`, `DirectoryInfo`, `Uri` and enums.

A collection flag is repeated by default (`--tag a --tag b`). `[CollectionSyntax(Separator = ",")]` splits one value instead (`--tag a,b`). A variadic `[Argument] T[]` may be empty; bound it with `[MinLength]` and `[MaxLength]`, which count items.

:::{note}
`[Env]` is read for scalar flags only. On a collection it is ignored.
:::

## Positionals and surplus arguments

`[Argument]` parameters are filled in declaration order. A missing required positional is an error, and so is a surplus one: a command that declares one `[Argument] string path` and is given `a b` exits with code `2` and `Error: unexpected argument 'b'.` To accept several, declare the last positional as an array:

```csharp
public int Format([Argument] FileInfo[] paths) { … }
```

A variadic positional takes every remaining token. Use a [`Glob[]`](globs.md) to expand patterns as well.

## Attributes that shape binding

| Attribute | On | Effect |
|-----------|----|--------|
| `[Argument]` | parameter, property | positional instead of a flag |
| `[ArgumentParser(typeof(P))]` | parameter, property | parse with `IArgumentParser<T>`; also valid on a whole collection |
| `[AsParameters("prefix")]` | parameter | expand a record or class into flags, with an optional prefix |
| `[CollectionSyntax(Separator = ",")]` | parameter, property | one separated value instead of a repeated flag |
| `[Env("VAR")]` | parameter, property | fall back to an environment variable; empty counts as unset by default. `Only = true` [leaves out the flag](flags.md#options-read-only-from-the-environment). `UseEnvironmentPrefix` [names one for every flag](flags.md#environment-variable-names) |
| `[EnumValue("x")]` | enum member | the CLI spelling of the member |
| `[Hidden]` | command, parameter, property, class | leave out of help; the schema too when `Schema = true` |

The `-x, --long, description` form of a `<param>` doc comment sets a short name and aliases. Short names are single letters, `-abc` does not combine, and `-e=value` is accepted.

## Validation

Failures go to stderr and the process exits with code `2`. Constraint hints appear in `--help`. [Validation](../features/validation.md) has the full reference and examples.

| Attribute | Applies to |
|-----------|------------|
| `[Range]` | numeric types; a bound at the type's own limit is [no limit](../features/validation.md#unbounded-range-limits) |
| `[TimeSpanRange(min, max)]` | `TimeSpan`, `TimeSpan?` |
| `[StringLength]`, `[MinLength]`, `[MaxLength]`, `[Length]` | `string` (length), collections (item count) |
| `[RegularExpression]`, `[EmailAddress]` | `string` |
| `[AllowedValues]`, `[DeniedValues]` | any type |
| `[Url]` | `string` (http, https, ftp) and `Uri` (http, https) |
| `[UriScheme(...)]` | `Uri` |
| `[FileExtensions]` | `FileInfo` and collections of it |
| `[Existing]`, `[NonExisting]`, `[RejectSymbolicLinks]`, `[ExpandUserProfile]` | `FileInfo`, `DirectoryInfo`, `FileSystemInfo` and collections of them |
| `[Files]`, `[Directories]`, `[AllowEmpty]` | `Glob`; AGH0043 elsewhere |

On a collection of paths each attribute runs once per item and every failing item is reported together. `[Existing]` with `[NonExisting]` is AGH0030, and a filesystem attribute on the wrong type is AGH0032.

For a validator that spans several options, register one with `ArghValidation.Register<T>` on an `[AsParameters]` or options type.

## Not supported

- `IFileInfo`, `IDirectoryInfo` and other `System.IO.Abstractions` types.
- `--` as an end-of-options marker: every token that starts with `--` is parsed as a flag.
- Combined short flags such as `-abc`.
- Shell completion of open-ended values. Enums, `[AllowedValues]` and union cases [do complete](../features/completions.md).
