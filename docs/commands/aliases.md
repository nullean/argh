# Aliases and shortcuts

A command or namespace can answer to more than one name. Argh has two kinds, and both resolve to the same handler and the same DI-constructed instance.

| | Alias | Shortcut |
|---|---|---|
| For | A renamed or moved command | A shorter or alternative name |
| In `--help` and completions | No | Yes |
| Prints a notice | Yes, to `stderr` (unless turned off) | No |
| Method attribute | `[Alias]` | `[Shortcut]`, and the extra names of `[CommandName]` |
| Builder call | `MapAlias(alias, target)` | `MapShortcut(shortcut, target)` |

Neither kind appears in `__schema`.

## Renamed commands: `[Alias]`

Leave the old name working when a command is renamed or moved to another namespace:

```csharp
public sealed class ReleaseCommands
{
	/// <summary>Releases outside the normal flow.</summary>
	[Alias("changelog", "gh-release")]   // myapp changelog gh-release → myapp release adhoc
	[Alias("legacy-adhoc", Notice = false)] // myapp release legacy-adhoc, silently
	public void Adhoc(string? tag = null) { … }
}

app.MapNamespace<ReleaseCommands>("release");
```

```bash
myapp changelog gh-release --tag v1
# stderr: warning: 'myapp changelog gh-release' is deprecated; use 'myapp release adhoc' instead.
```

One segment names a sibling of the command in its own namespace. Several segments (or one string with spaces, `"changelog gh-release"`) are a full path from the app root, so the old namespace does not have to exist any more.

An alias is hidden from `--help`, completions and `__schema`. Set `Notice = false` to drop the notice. Because the alias is rewritten to the new path before dispatch, `myapp changelog gh-release --help` prints the help of `release adhoc`.

## Shortcuts: `[Shortcut]`

```csharp
public sealed class StorageCommands
{
	/// <summary>Lists objects.</summary>
	[Shortcut("ls")]            // myapp storage ls
	[CommandName("list", "l")]  // myapp storage l: the extra names of [CommandName] are shortcuts too
	public void List() { … }
}
```

Shortcuts are listed in the help of the scope they sit in, as `Shortcut for 'storage list'.`, and offered by completions.

## Namespaces and cross-scope names: `MapAlias` and `MapShortcut`

Attributes live on methods. To alias or shortcut a whole namespace, or a command that is not yours to annotate, use the builder:

```csharp
app.MapShortcut("st", "storage");                 // myapp st list
app.MapShortcut("ship", "release adhoc");         // myapp ship --tag v1
app.MapAlias("old-release", "release");           // myapp old-release adhoc, with a notice
app.MapAlias("changelog upload", "changelog admin upload", notice: false);
```

Both paths are always full paths from the app root, whatever scope the call sits in. The arguments must be string literals or constants (`AGH0050` otherwise): the generator reads them at build time, and the calls do nothing at runtime.

## Changed arguments: a rewrite

When the arguments changed shape too, give `MapAlias` a static method. It receives every token after the alias path, as typed, and returns the tokens for the target:

```csharp
app.MapAlias("changelog upload", "changelog admin upload", Rewrites.Upload);

static class Rewrites
{
	// changelog upload --artifact-type docs  →  changelog admin upload docs
	public static string[] Upload(string[] old)
	{
		var i = Array.IndexOf(old, "--artifact-type");
		return i >= 0 && i + 1 < old.Length ? [old[i + 1]] : old;
	}
}
```

The result is dispatched like any other invocation, so parsing, validation and help come from the target. The rewrite must be a method group of a static method that isn't private (`AGH0040` otherwise); lambdas are not emitted.

## Rules

- The alias path matches the first tokens after the global options. A namespace option between the segments (`changelog --opt x gh-release`) does not match.
- A path that is already a command or a namespace, that passes through a command, or that is registered twice is an error (`AGH0039`). A target that does not exist is an error (`AGH0038`).
- A shortcut is listed in help only when it sits one segment below a scope that exists (`myapp ls`, `myapp storage ls`). A longer path still works and still resolves.
- The notice goes to `stderr` as plain text, so it does not use the command's logger.
