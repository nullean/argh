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

Numbers, `Guid` and the date types parse with the invariant culture. A `char` takes exactly one character, and a `byte` takes 0 to 255. A bad value exits with code 2 and `Error: invalid <type> for --<flag>: '<raw>'.`

A value type, delegate or array parameter (or a collection element) that is none of these, and has no `[ArgumentParser]`, is a build error (`AGH0041`) instead of being bound as a string.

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

## How it works

The source generator reads your method signatures at build time and emits typed parsers for each parameter. Parameter names are converted from camelCase to kebab-case for CLI flags.

Parameters with default values are optional; those without are required.

### File or directory

A `System.IO.FileSystemInfo` parameter takes a path that can be either. The value is a `DirectoryInfo` when the path is an existing directory or ends in a directory separator, and a `FileInfo` otherwise, including for a path that does not exist yet. Test it with `is FileInfo` and `is DirectoryInfo`. The filesystem attributes in [validation](../features/validation.md) apply, except `[FileExtensions]`, which needs a `FileInfo`.
