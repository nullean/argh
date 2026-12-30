# Parameters and binding

Method parameters become CLI flags automatically. No attribute boilerplate for the common case.

## Overview

Nullean.Argh supports several parameter binding modes:

- **[Supported bindings](bindings.md)** - every type, collection shape and validation the generator supports
- **[Flags](flags.md)** - named options (`--output-dir ./bin`), derived from C# parameter names
- **[Arguments](arguments.md)** - positional parameters (`myapp deploy production`), marked with `[Argument]`
- **[Globs](globs.md)** - `Glob` patterns (`src/**/*.cs`) expanded against the filesystem, with per-match validation
- **[Unions](unions.md)** - C# 15 `union` types; the caller picks a case (`--format json --json-pretty`)
- **[DTO binding](../features/dto-binding.md)** - expand records/classes into individual flags with `[AsParameters]`
- **[Custom parsers](custom-parsers.md)** - `IArgumentParser<T>` for types with no built-in support
- **[Validation](../features/validation.md)** - DataAnnotations and filesystem path attributes

## Supported types

| Category | Types |
|----------|-------|
| Primitives | `string`, `bool`, `byte`, `char`, `int`, `long`, `float`, `double`, `decimal`, and the nullable form of each |
| System | `Guid`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `DateOnly`, `TimeOnly` (nullable too), `enum`, `FileInfo`, `DirectoryInfo`, `FileSystemInfo`, `Uri` |
| Filesystem patterns | [`Glob`](globs.md) |
| Collections | `T[]`, `List<T>`, `IList<T>`, `ICollection<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>`, `IEnumerable<T>`, `ImmutableArray<T>`, `HashSet<T>`, `ISet<T>`, `IReadOnlySet<T>` |
| Parsable | Any type that implements [`IParsable<T>`](#iparsablet-types), such as `short`, `BigInteger` or your own types |

Numbers and dates parse with the invariant culture unless you [set another](#culture-and-styles). A `char` takes exactly one character, and a `byte` takes 0 to 255. A bad value exits with code 2 and `Error: invalid <type> for --<flag>: '<raw>'.`

A value type, delegate or array parameter (or a collection element) that is none of these, and has no `[ArgumentParser]`, is a build error (`AGH0041`) instead of being bound as a string.

### Culture and styles

Numbers, dates, times and `TimeSpan` values parse with the invariant culture, whatever the machine is set to. To accept another culture's format, set it on the app or hosting builder:

```csharp
app.UseCulture(CultureInfo.GetCultureInfo("de-DE"));
// myapp pay --amount 1,5 --day 15.06.2024
```

`UseParserOptions` sets the styles as well:

```csharp
app.UseParserOptions(new ParserOptions
{
    Culture = CultureInfo.GetCultureInfo("en-GB"),
    NumberStyles = NumberStyles.Float | NumberStyles.AllowThousands, // --count 1,000
    DateTimeStyles = DateTimeStyles.AdjustToUniversal,
});
```

| Option | Default | Notes |
|--------|---------|-------|
| `Culture` | `InvariantCulture` | |
| `NumberStyles` | `Float` | For every number type: `1.5`, `-2` and `1e3` parse, `1,000` doesn't. An `int` or `long` accepts any whole number, such as `1e3` or `1.0`; a `byte` takes digits only. |
| `DateTimeStyles` | `RoundtripKind \| AllowWhiteSpaces` | `2024-06-15T14:30:00Z` stays UTC. `DateOnly` uses only the whitespace flags, and `TimeSpan` none. |

The options apply to flags, positionals, environment variables and collection elements, and [custom parsers](custom-parsers.md) receive them. Help and validation errors show numbers in the culture (`[default: 1,5]`). Names, enum values and `__schema` stay invariant. `TryParseArgh` and `TryParseArghExact` have overloads that take `ParserOptions` for one call.

A culture reads dates in its own calendar: under `fa-IR`, `2024-06-15` is a day in the Persian year 2024.

### Collections

`ImmutableArray<T>` needs a reference to `System.Collections.Immutable`, which is part of the shared framework on current .NET. Set types (`HashSet<T>`, `ISet<T>`, `IReadOnlySet<T>`) reject a repeated value (`Error: duplicate value '1' for --ids.`) and only take value-type or enum elements (`AGH0028`). An optional collection parameter declared nullable (`IList<int>? ids = null`) is `null` when the flag is absent; an optional `ImmutableArray<T>` is the empty array.

Collection flags accept the flag multiple times by default. Use `[CollectionSyntax(Separator=",")]` for comma-separated input instead. For variadic positionals, use `[Argument] T[]` or `[Argument] params T[]`.

::::tab-set

:::tab-item Repeated flag
:sync: repeated

```csharp
public static Task<int> Deploy(string[] targets) { … }
```

```
myapp deploy --targets web --targets api
```

:::

:::tab-item Comma-separated
:sync: separator

```csharp
public static Task<int> Deploy([CollectionSyntax(Separator = ",")] string[] tags) { … }
```

```
myapp deploy --tags blue,green
```

:::

::::

### `IParsable<T>` types

On .NET 8 and later, a type that implements `IParsable<T>` binds without a [custom parser](custom-parsers.md). That covers your own types, such as an `OrderId`, and .NET types such as `short`, `uint`, `Half` and `BigInteger`.

```csharp
public static Task<int> Ship(OrderId order, short? batch = null) { … }
// myapp ship --order ORD-42
```

Its `TryParse` gets the configured culture, and number types get the `NumberStyles` too. An `[ArgumentParser]` on the parameter wins, and the other types in the table keep Argh's own parsing.

## How it works

The source generator reads your method signatures at build time and emits typed parsers for each parameter. Parameter names are converted from camelCase to kebab-case for CLI flags.

Parameters with default values are optional; those without are required.

### File or directory

A `System.IO.FileSystemInfo` parameter takes a path that can be either. The value is a `DirectoryInfo` when the path is an existing directory or ends in a directory separator, and a `FileInfo` otherwise, including for a path that does not exist yet. Test it with `is FileInfo` and `is DirectoryInfo`. The filesystem attributes in [validation](../features/validation.md) apply, except `[FileExtensions]`, which needs a `FileInfo`.
