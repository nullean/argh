# Global options

Share state across commands without repeating parameters on every method signature. Globals are available to every command, and can be given before or after it.

## Registration

```csharp
public record GlobalOptions(bool Verbose = false);

app.UseGlobalOptions<GlobalOptions>();
app.Map("build", (GlobalOptions g) => { if (g.Verbose) … });
```

`myapp build --verbose` and `myapp --verbose build` both apply the global flag.

## How it works

- `UseGlobalOptions<T>()` registers the type as the global options record.
- An option counts wherever it's given. When it's given twice, the last one wins. The command line wins over `[Env]`.
- A required option can also come after the command. The command reports a missing or invalid option, so `--help` always works.
- Every command handler can accept the global options type as a parameter.
- Global options appear in the `Global options:` section of `--help` for every command.

## Which value a command sees

Each scope has its own copy of the options, and it starts from the values of the scope around it. A command reads the innermost copy, also when it asks for a base type such as `GlobalOptions`. With a namespace `storage` that has `StorageOptions : GlobalOptions`, the line below gives both types `Level` 4:

```
myapp --level 3 storage --level 4 list
```

An option given before the namespace, after it or after the command reaches the command all the same.

## Options types

An options type can be a class or a record. The generator binds:

- records and classes that inherit from another options type
- `init` and `required` members, and constructor parameters, with the defaults the constructor declares
- one type used in more than one scope, such as `Options` as the global options and as the options of a namespace
- collections: a repeated flag takes the values given before and after the command, `myapp --tag a run --tag b`

A `required` member or a constructor parameter without a default is a required option.

## Invalid values

The command binds global options like its own flags, so a bad value is reported the same way. `myapp run --level x` exits with code 2 and `Error: invalid int for --level: 'x'.`, followed by the option's help row and the usage hint. The same goes for a bad value in the environment variable of an option. An `[EnumValue("slow-mo")]` name replaces the C# name of an enum member, for options as for command flags: `--mode slow-mo`.

## Parsing order

:::{note}
In generated code, options are read in this order: globals → namespace options along the path → command flags and positionals. The command then binds them all.
:::

## Combining with `[AsParameters]`

A command can extend global options and annotate it with `[AsParameters]` to inherit those flags alongside its own:

```csharp
public record DeployOptions(string Environment, bool DryRun = false) : GlobalOptions;

app.Map("deploy", ([AsParameters] DeployOptions opts) => { … });
```

Running `myapp deploy --environment staging --dry-run --verbose` passes both the deploy-specific and global flags.
