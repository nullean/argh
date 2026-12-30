---
name: nullean-argh
description: >-
  Use when building or changing a .NET command-line app with Nullean.Argh. Methods become commands, their XML doc
  comments become --help, and a source generator emits all parsing and dispatch, so the app is AOT-safe.
---

# Nullean.Argh

A source-generated CLI framework: register handler methods on an `ArghApp`, and the generator turns their parameters
into flags and positionals at build time, with help text from `///` comments. For DI and the generic host, use
`Nullean.Argh.Hosting` instead (skill `nullean-argh-hosting`).

## The calls you need

```csharp
using Nullean.Argh;

var app = new ArghApp();
app.UseGlobalOptions<GlobalOptions>();
app.Map("greet", Handlers.Greet);            // a method group: its XML docs become --help
app.Map("copy", Handlers.Copy);
app.MapNamespace<StorageCommands>("storage"); // `storage list`: every public method is a command
return await app.RunAsync(args);

/// <summary>Options every command accepts.</summary>
public sealed class GlobalOptions
{
	/// <summary>-v, --verbose, Print more output.</summary>
	public bool Verbose { get; set; }
}

public static class Handlers
{
	/// <summary>Greets someone by name.</summary>
	/// <param name="name">-n, --name, Who to greet.</param>
	/// <param name="times">How many times.</param>
	public static int Greet(GlobalOptions g, string name, int times = 1)
	{
		for (var i = 0; i < times; i++) Console.WriteLine($"hello {name}");
		return 0;
	}

	/// <summary>Copies files.</summary>
	/// <param name="dest">Destination directory.</param>
	/// <param name="files">Files to copy.</param>
	public static async Task<int> Copy(GlobalOptions g, [Argument] string dest, [Argument] string[] files, CancellationToken ct)
	{
		await Task.Delay(1, ct);
		return files.Length == 0 ? 1 : 0;
	}
}

/// <summary>Blob storage.</summary>
public sealed class StorageCommands(GlobalOptions g)
{
	/// <summary>Lists objects.</summary>
	/// <param name="prefix">Only objects under this prefix.</param>
	public void List(string? prefix = null) => Console.WriteLine($"list {prefix}");
}
```

- `myapp greet -n Ann --times 2 -v`, `myapp copy out a.txt b.txt`, `myapp storage list --prefix logs/`.
- A parameter is a `--kebab-case` flag. One without a default is `[required]`, and `[Argument]` makes it positional.
  A trailing `[Argument] T[]` collects the rest.
- A handler returns `void`, `int`, `Task` or `Task<int>`; the `int` is the exit code. A `CancellationToken`
  parameter is cancelled on Ctrl+C.
- `<param>` text starting with `-x, --long,` sets the short name and replaces the derived long name. On an options
  class, the same goes into the property's `<summary>`.
- `[AsParameters]` binds a record's constructor parameters as flags (`[AsParameters("app")]` prefixes them `--app-`).

## Attributes

All live in `Nullean.Argh` (`using Nullean.Argh;`), except the last group, in `Nullean.Argh.Documentation`.

**Naming and routing**

- `[CommandName("name", "alias"...)]` on a method: the CLI name instead of the one derived from the method name.
  Extra names are visible shortcuts. `[CommandName("list", "ls")]`.
- `[NamespaceSegment("storage")]` on a class: the segment `MapNamespace<T>()` uses when you give no name.
- `[DefaultCommand]` on a method: runs when the namespace (or app) is selected with no subcommand, like `MapRoot`.
  `MapAndRootAlias<T>()` does the same and keeps the method reachable by name; with several methods, exactly one
  needs `[DefaultCommand]` (`AGH0029`).
- `[Alias("old")]` or `[Alias("changelog", "gh-release")]` on a method: a hidden old name for a renamed command.
  One segment is a sibling; several are a path from the root. Prints a deprecation notice to `stderr` unless
  `Notice = false`. `app.MapAlias("old path", "new path")` does the same for commands and namespaces; a third
  argument, a static `string[] Rewrite(string[] oldArgs)` method group, maps old arguments to new ones.
- `[Shortcut("ls")]` on a method, or `app.MapShortcut("st", "storage")`: a visible alternative name, listed in help
  and completions, silent. Neither kind appears in `__schema`.

**Visibility**

- `[Hidden]` on a command, parameter, property or class: leaves it out of `--help` and completions. It still parses
  and still shows in `__schema`. `[Hidden(Schema = true)]` also marks it `hidden: true` in `__schema`
  so tools can skip it.
- `[NoOptionsInjection]` on a method or class: the command does not have to take the global or namespace options
  type, so `AGH0021` stays quiet. The flags still parse.
- `[Obsolete("message")]` marks a command or parameter deprecated in `__schema`.

**Parameters**

- `[Argument]` positional; `[AsParameters("prefix")]` binds a DTO as flags; `[Env("VAR")]` env fallback,
  `[Env("VAR", Only = true)]` env only, for secrets;
  `[CollectionSyntax(Separator = ",")]` splits one value; `[ArgumentParser(typeof(P))]` custom parser;
  `[EnumValue("fire-red")]` the CLI string of an enum member.
- Validation: `[Existing]`, `[NonExisting]`, `[RejectSymbolicLinks]`, `[ExpandUserProfile]`, `[UriScheme("https")]`,
  `[TimeSpanRange("1s", "1h")]`, plus the `System.ComponentModel.DataAnnotations` ones.

**Behaviour**

- `[Middleware<T>]` on a method: per-command middleware. `[CommandIntrinsic]`: the command reports about the CLI
  itself, so the host drops startup logs below Warning.

**Schema metadata** (`Nullean.Argh.Documentation`; no effect on parsing)

- `[CommandIntent(Intent.Destructive | Intent.RequiresConfirmation)]`: side-effect flags (`Destructive`,
  `Idempotent`, `RequiresConfirmation`) as `intent` in `__schema`.
- `[MutationScope(MutationScope.Global)]`: blast radius, `File`, `Directory` or `Global`, as `intent.scope`.
- `[RequiresAuth]`: `intent.requiresAuth: true`.
- `[ConfirmationSkip]`, `[DryRun]` on a flag (`--yes`, `--dry-run`): marks its `role`. `[CommandOutput]` marks the
  output-format flag.

```csharp
[CommandIntent(Intent.Destructive | Intent.RequiresConfirmation)]
[MutationScope(MutationScope.Global)]
[RequiresAuth]
public static Task Delete([ConfirmationSkip] bool yes = false) { … }
```

## Gotchas

- Once `UseGlobalOptions<T>()` is registered, every method-group command must take `T` as a parameter, or as a
  constructor parameter of its class. Otherwise the build fails with `AGH0021`.
- A lambda (`app.Map("ping", (string host) => ...)`) works, but it has no XML docs, so it gets no description and no
  flag descriptions in `--help`. Use a method for anything users read help for.
- Global options bind from the `<summary>` of settable properties on a class. A positional record's `<param>` docs
  give no short names or descriptions there.
- The generator reads registrations at build time: names must be string literals or constants (`AGH0050`), handlers
  lambdas or non-private methods, not local functions (`AGH0002`), and `MapNamespace` callbacks lambdas (`AGH0051`).
- `UseMiddleware` takes a type (`UseMiddleware<T>()`); an inline delegate is not emitted (`AGH0006`). In a
  `MapNamespace` callback it wraps only the commands of that namespace.
- Exit code `2` means a parse error (unknown command, missing or invalid value). Argh prints the error, the flag's
  help line and a "did you mean" suggestion itself, so do not catch it.
- `myapp __schema` prints a JSON description of the whole CLI; `myapp __completion bash|zsh|fish|powershell` prints a
  completion script.

Docs: https://argh.nullean.net
