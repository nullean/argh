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
