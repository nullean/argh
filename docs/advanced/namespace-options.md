# Namespace options

Scoped to a namespace and its children. Namespace options extend the shared state model beyond global options for hierarchical CLIs.

## Registration

```csharp
public record StorageOptions(string ConnectionString = "") : GlobalOptions;

app.MapNamespace<StorageHandlers>("storage", ns =>
{
    ns.UseNamespaceOptions<StorageOptions>();
    ns.Map("list", (StorageOptions o) => { … });
});
```

Running `myapp storage list --connection-string "…" --verbose` applies both the namespace and global flags.

## Inheritance chain

The options type must inherit the parent's options type - `GlobalOptions` at the root, or the enclosing namespace's options further down.

:::{warning}
The generator reports an error (**AGH0004**) if the inheritance chain is broken. Each namespace options type must extend its parent's options type.
:::

```csharp
public record GlobalOptions(bool Verbose = false);
public record StorageOptions(string ConnectionString = "") : GlobalOptions;
public record BlobOptions(string Container = "") : StorageOptions;

app.UseGlobalOptions<GlobalOptions>();
app.MapNamespace<StorageHandlers>("storage", ns =>
{
    ns.UseNamespaceOptions<StorageOptions>();
    ns.MapNamespace<BlobHandlers>("blob", blob =>
    {
        blob.UseNamespaceOptions<BlobOptions>();
    });
});
```

## Parsing order

:::{note}
In generated code, options are read in this order: globals → namespace options along the path → command flags and positionals. The command then binds them all, so a namespace option can also come after the command.
:::

Namespace options follow the [same rules](global-options.md#which-value-a-command-sees) as global options: they count wherever they're given, the innermost copy wins, and a bad value or a missing required option is an error of the command, with exit code 2.

A namespace without options of its own takes those of the enclosing scope in the same place: `myapp storage --verbose list`.

## Required parameter injection

Commands under a namespace are required to declare the namespace options type as a parameter. This is enforced by analyzer **AGH0021**.

Annotate the method with `[NoOptionsInjection]` to opt out.

## Combining with `[AsParameters]`

```csharp
public record DeployOptions(string Environment, bool DryRun = false) : StorageOptions;

ns.Map("deploy", ([AsParameters] DeployOptions opts) => { … });
```

Running `myapp storage deploy --connection-string "…" --environment staging --dry-run` passes all inherited and local flags.
