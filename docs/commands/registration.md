# Command registration

## Map(name, handler)

Bind a command name to a delegate, either a method group or a lambda:

```csharp
app.Map("deploy", DeployHandlers.Run);
app.Map("greet", (string name) => Console.WriteLine($"Hello, {name}!"));
```

The command name determines the CLI invocation path: `myapp deploy …`, `myapp greet …`.

## Map&lt;T&gt;()

Register every public method on `T` as a command. Method names are converted to kebab-case:

```csharp
app.Map<StorageHandlers>();
```

If `StorageHandlers` has methods `List()` and `Upload(string path)`, this creates commands `myapp list` and `myapp upload --path …`.

## MapRoot(handler)

Define a default handler when no subcommand is given:

```csharp
app.MapRoot(Handlers.DefaultAction);
```

At the app level this handles bare `myapp` invocations. Inside a `MapNamespace` callback, it handles `myapp <namespace>` without a subcommand.

A token that names no command or namespace also goes to the default handler (`MapRoot`, or the target of `MapAndRootAlias`)
when it is a flag, or when the handler takes an `[Argument]`: with `Validate([Argument] string path, …)` as the root alias,
`myapp app.nupkg` runs the same as `myapp validate app.nupkg`. Commands and namespaces are matched first, so a value that
equals a command name runs that command. A handler without an `[Argument]` keeps the `unknown command` error and its
suggestions.

A default handler also takes its own flags when the app has [global](../advanced/global-options.md) or [namespace options](../advanced/namespace-options.md). With `UseGlobalOptions` and a `MapRoot` handler that has a `path` argument and an `--output` flag, `myapp --output o src` and `myapp --output o` both run the handler. After such a flag a word is an argument of the handler, not a command name, so `myapp --output o build` runs the handler with `path` set to `build`. A global option, such as `--verbose`, does not do this: `myapp --verbose build` still runs the `build` command. The same goes for a namespace's own `MapRoot` handler: `myapp storage --output o src`.

When using `MapRoot`, the XML doc on the handler method becomes the app-level overview in `--help`:

```csharp
/// <summary>Manage and deploy your application's cloud resources.</summary>
/// <remarks>
/// Run <c>myapp &lt;command&gt; --help</c> for details on any command.
/// </remarks>
public static Task<int> Root() { … }

app.MapRoot(Root);
```

## UseCliDescription

For apps with no default root command, use `UseCliDescription` to set a plain one-liner shown beneath the `Usage:` line:

```csharp
app.UseCliDescription("Manage and deploy your application's cloud resources.");
```

:::{note}
`UseCliDescription` is on `IArghRootBuilder` (not `IArghBuilder`), so it is unavailable inside `MapNamespace` configure callbacks.
:::

:::{warning}
`UseCliDescription` cannot be combined with `MapRoot`. The generator reports `AGH0023` if both are present.
:::
