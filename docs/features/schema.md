# Schema JSON

`myapp __schema` writes a JSON document to stdout describing your entire CLI - commands, namespaces, global and namespace options, summaries, remarks, usage, and examples. The output is generated at build time from the same source the generator uses for routing and help, so it is always in sync with your code.

```bash
myapp __schema > cli-schema.json
```

## Use cases

- **LLM / agent tooling** - feed the schema to a language model to give it accurate, structured knowledge of your CLI's commands and options.
- **Generated documentation** - pipe into a docs generator or templating step to keep reference docs in sync without manual maintenance.
- **CI validation** - diff `cli-schema.json` across commits to catch unintentional breaking changes to the CLI surface.

## Schema shape

The shape is defined by `ArghCliSchemaDocument` and conforms to the [cli-schema v1 specification](https://github.com/cli-schema/cli-schema). Output is indented camelCase JSON. Reserved meta-commands (`__complete`, `__completion`, `__schema`, `__powershell-module`) appear under `reservedMetaCommands`.

`rootDefault` and a namespace's `defaultCommand` describe the command that runs when no name is given, also when it is an alias of a named command. Their `usage` leaves out the name.

An option is listed once, in the scope that declares it: `globalOptions`, or the `options` of a namespace. It applies to every command in that scope and isn't repeated in their `parameters`.

## Choices and constraints

A value in the schema is the value a user types, so a consumer can pass it on as it is. Help and error messages show the same text.

- An enum parameter has `type: "enum"` and `enumValues`, its CLI names in declaration order. A member renamed with `[EnumValue("fire-red")]` appears as `fire-red`, and so does an enum `defaultValue`.
- `[AllowedValues]` and `[DeniedValues]` are `validations` entries of kind `allowed` or `denied`, each with a `values` array of plain strings. `[AllowedValues("dev", "say \"hi\"")]` gives `"dev"` and `"say \"hi\""` as JSON strings, without the C# quotes and escapes. For an enum, the values are CLI names.
- A collection of enums has an `allowed` entry with the CLI names.
- `fileExtensions` values start with a dot: `.json`.
- `timeSpanRange` limits are ISO 8601 durations: `[TimeSpanRange("5m", "2h")]` gives `PT5M` and `PT2H`.

Before this, `values` held the C# literal, so `[AllowedValues("dev")]` came out as `"\"dev\""`. A consumer that strips the quotes itself now needs to stop.

## Schema enrichment attributes

Add `using Nullean.Argh.Documentation;` to access the attributes below. They have no effect on parsing or validation - they only enrich the `__schema` output for agent tooling and documentation consumers.

### Side-effect profile (`intent` object)

```csharp
[CommandIntent(Intent.Destructive | Intent.RequiresConfirmation)]
[MutationScope(MutationScope.Global)]
[RequiresAuth]
public static Task Delete([ConfirmationSkip] bool yes = false, ...) { }
```

`Intent` is a flags enum - combine values with `|`.

`MutationScope.Global` means the command reaches beyond the local filesystem (cloud resources, databases, registries, etc.). `[RequiresAuth]` signals that an authenticated session is required.

`[ConfirmationSkip]` on a flag parameter sets its schema `role` to `"confirmationSkip"` so agent consumers know to pass it automatically on destructive commands. `[DryRun]` sets `role` to `"dryRun"`.

:::{dropdown} MutationScope values
| Value | Meaning |
|-------|---------|
| `File` | Mutates individual files |
| `Directory` | Mutates directory structures |
| `Global` | Reaches beyond the local filesystem (cloud, databases, registries) |
:::

### Output formats (`output` object)

```csharp
// Enum parameter - formats and formatFlag inferred automatically
public static void Report([CommandOutput] OutputFormat? format = null) { }

// Explicit format list on a string parameter
public static void Export([CommandOutput("json", "table")] string? fmt = null) { }
```

Place `[CommandOutput]` on the parameter (or `[AsParameters]` DTO property, or GlobalOptions property) that selects the output format. The flag name and format list are derived from the parameter. No extra arguments are needed for enum types.

### Deprecated commands and parameters (`deprecated` object)

```csharp
[Obsolete("Use new-cmd instead.")]
public static void OldCmd(...) { }
```

`[Obsolete]` on a handler method or an `[AsParameters]` DTO property emits a `deprecated` object in the schema. The message, if provided, appears as `deprecated.message`. The generator also reports the property at the registration as `AGH0045`; see [Obsolete and experimental APIs](source-generated.md#obsolete-and-experimental-apis).

### Environment variables and config files (`environment` object)

```csharp
builder.DocumentEnvironmentVariables(
    variables:
    [
        new CliEnvVar("GITHUB_TOKEN", description: "GitHub API token", required: true),
        new CliEnvVar("XDG_CONFIG_HOME", description: "Config directory override"),
    ],
    configFiles:
    [
        new CliConfigFile("~/.config/myapp/config.json", description: "Main config"),
    ]);
```

:::{important}
Arguments must be `new CliEnvVar(...)` / `new CliConfigFile(...)` object creation expressions with constant values so the source generator can extract them statically.
:::

Variables read by [`[Env(…, Only = true)]` options](../parameters/flags.md#options-read-only-from-the-environment) are listed without documenting them. Such a variable is `required` when every command that reads it requires it.
