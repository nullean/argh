# Flags (named options)

Parameters without `[Argument]` become `--kebab-case` long flags. A `bool` flag defaults to `false` (or the parameter's default); pass `--flag` to set it, or `--flag=<value>` to give its value.

```csharp
public static Task<int> Build(string outputDir, bool release = false) { … }
// myapp build --output-dir ./bin --release
```

## Naming convention

C# parameter names are automatically converted from camelCase to kebab-case:

- `outputDir` → `--output-dir`
- `dryRun` → `--dry-run`
- `verbose` → `--verbose`

An underscore stays: `max_size` and `Max_Size` both become `--max_size`. Method names become command names the same way.

## Long name override

By default the CLI long name is derived from the C# parameter name. To use a different primary name, place a `--long-name` token before the description in an XML `<param>` tag.

Additional `--names` after the first become aliases. Once an explicit long name is specified, the derived name is dropped entirely. Text with a space or `=` before the comma is part of the description, not a name.

Two flags of a command with the same name are an error (`AGH0007`). `-h` and `--help` always show help, so a flag that uses one gets a warning (`AGH0054`).

```csharp
/// <summary>Tag one or more resources.</summary>
/// <param name="tags">-t, --tag, Tags to apply.</param>
public static void Tag(string[] tags) { … }
```

```
--tag a --tag b    ✓  (explicit primary name)
-t a               ✓  (short alias)
--tags             ✗  (derived name is dropped)
```

```csharp
/// <param name="outputDir">-o, --out, --output, Output directory.</param>
public static void Build(string outputDir) { … }
```

```
--out ./bin         ✓  (primary)
--output ./bin      ✓  (alias)
-o ./bin            ✓  (short alias)
--output-dir        ✗  (derived name is dropped)
```

:::{tip}
This also works on `[AsParameters]` properties, fields, and primary-constructor parameters via their `<summary>` or `<param>` doc lines.
:::

## Nullable bool - `--flag` / `--no-flag` pairs

A `bool?` flag generates **both** `--flag` (sets `true`) and `--no-flag` (sets `false`). Omitting either leaves the value `null`, letting you distinguish "not specified" from an explicit false.

Help output shows `--flag / --no-flag` for nullable bools.

```csharp
public static Task<int> Deploy(string env, bool? dryRun = null) { … }
// myapp deploy staging               → dryRun is null
// myapp deploy staging --dry-run     → dryRun is true
// myapp deploy staging --no-dry-run  → dryRun is false
```

## Boolean values

A boolean value on the command line, such as `--flag=<value>`, `-f=<value>` or a `bool` argument, is one of these, ignoring case. Anything else is an error.

| `true` | `false` |
|---|---|
| `y`, `yes`, `t`, `true`, `on`, `1` | `n`, `no`, `f`, `false`, `off`, `0` |

`--no-flag` takes no value, like git: `--no-flag=true`, `--no-flag=false` and `--no-flag=` are errors. A boolean environment variable (`[Env]`) is `false` when it's one of the `false` spellings and `true` for anything else; an empty one is unset, or `false` with `TreatEmptyAsUnset = false`. These are clap's `BoolishValueParser` and `FalseyValueParser`.

The command line wins over the environment variable; the environment variable wins over the default.

## Environment variable names

`[Env("VAR")]` on a parameter reads that variable when the flag is absent. `UseEnvironmentPrefix` gives every flag a variable without an attribute on each one:

```csharp
app.UseEnvironmentPrefix("MY_APP_");
// --output-dir  falls back to  MY_APP_OUTPUT_DIR
```

The name is the prefix, then the flag's long name in upper case with `-` as `_`. An explicit `[Env]` name wins, and the prefix is not added to it. The prefix applies to flags only, not to positionals. A union selector and its case flags read no environment variable at all. Help shows the variable as `[env: MY_APP_OUTPUT_DIR]`. The prefix must be a string literal or constant, because the generator reads it at build time (`AGH0015` otherwise).

## Options read only from the environment

For a secret, `[Env(…, Only = true)]` leaves out the flag, so the value can't end up in shell history or a process list:

```csharp
public static int Migrate(string server, [Env("DB_PASSWORD", Only = true)] string password) { … }
```

```
Environment variables:
  DB_PASSWORD  [required] The database password.
```

The value is parsed and validated like any option. A missing or invalid one is an error that names the variable and never shows its value. Help and `__schema` don't show a default. `--password` is an unknown option, and the error says which variable to set.

It works on parameters, `[AsParameters]` members, and global and namespace options, but not on an `[Argument]`, a collection or a union (`AGH0048`). `AGH0049` reports an empty variable name.

## Required vs optional

Parameters without a default value are required flags. Parameters with a default value are optional.

```csharp
public static Task<int> Deploy(
    string environment,           // required: --environment <value>
    bool dryRun = false,          // optional: --dry-run
    string? region = null)        // optional: --region <value>
{ … }
```

## Collections

Collection flags (`T[]`, `List<T>`, and the other [collection types](index.md#supported-types)) accept the flag multiple times by default. Use `[CollectionSyntax]` for comma-separated values instead.

```csharp
public static Task<int> Deploy(string[] targets, [CollectionSyntax(Separator = ",")] string[] tags) { … }
// Repeated:   myapp deploy --targets web --targets api
// Separator:  myapp deploy --targets web,api --tags blue,green
```
