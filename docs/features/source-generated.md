# Source-generated

Nullean.Argh uses a Roslyn incremental source generator that runs at build time. It analyzes your `Map`, `MapNamespace`, `UseGlobalOptions`, and `UseMiddleware` calls, then emits all parsing, dispatch, and help code directly into your assembly.

## What gets generated

The generator adds these files to your compilation:

- **`ArghGenerated.g.cs`** - dispatch switch tree, global and namespace option parsers, module initializer
- **`ArghGenerated.Run_<command>.g.cs`** - one per command: its option parser, runner, help printer, completion, schema and PowerShell description
- **`ArghGenerated.Help.g.cs`**, **`.Completion.g.cs`**, **`.Schema.g.cs`**, **`.PowerShell.g.cs`** - root and namespace help, namespace completion, schema document, PowerShell module
- **`ArghGenerated.Dto_<type>.g.cs`** - one per `[AsParameters]` type: its parser
- **`ArghTypeBindingExtensions.g.cs`** - static extension methods for DTO binding (`[AsParameters]`)
- **`ArghNamespaceSegmentInitializer.g.cs`** - module initializer for namespace segment registration

## Why source generation

:::{tip}
You can read, step through, and debug the generated code like any other C# in your project.
:::

Traditional CLI frameworks use reflection at runtime to discover commands and bind arguments. This has costs:

- Startup time to scan assemblies
- Incompatible with Native AOT and trimming
- Errors surface at runtime, not build time
- No way to inspect the generated dispatch logic

With source generation, all of that shifts to compile time:

- Zero startup cost from CLI plumbing
- Fully AOT-compatible, no trimmer warnings
- Diagnostic errors at build time (`AGH0002` to `AGH0054`; `AGH0035` is retired)
- Generated code is plain C# you can read in your IDE

## No runtime dependencies

The generated code targets `netstandard2.0` and uses no `System.Linq`, no dynamic dispatch, and no reflection. Lambda handlers (`UseMiddleware` with inline delegates) are the only exception and emit a warning (`AGH0006`).

## Obsolete and experimental APIs

The generated code can use `[Obsolete]` or `[Experimental]` APIs on your behalf: a command in a `Map<T>()` type, an `[AsParameters]` or options property, an enum member, a union case, or a parser. Generated files suppress the compiler's warnings for them. Instead, the generator reports each one at the registration call that needs it, so you see it in your own code:

| Attribute | Diagnostic at the registration |
|---|---|
| `[Obsolete]` | `AGH0045` warning |
| `[Obsolete(..., error: true)]` | `AGH0046` error |
| `[Obsolete(DiagnosticId = "X")]` | `X`, a warning or error like the attribute |
| `[Experimental("X")]` | `X` error, like the compiler's |

APIs that the registration names itself, such as the type in `Map<T>()` or a method-group handler, get the compiler's own warning there instead. A registration inside an `[Obsolete]` member reports no obsolete usages. Suppress a diagnostic the usual way, with `#pragma warning disable` around the registration or `<NoWarn>`:

```csharp
#pragma warning disable AGH0045 // OldName stays bindable for existing scripts
app.Map("deploy", DeployCommands.Deploy);
#pragma warning restore AGH0045
```

## Incremental pipeline

The generator uses Roslyn's incremental pipeline for performance:

1. **Filter** - identifies relevant invocations by receiver namespace
2. **Analyze** - produces symbol-free `AnalyzedInvocation` records that Roslyn can cache per invocation
3. **Build** - assembles an `AppEmitModel` tree from cached records
4. **Emit** - writes the three generated files

Changes to one command only re-analyze that invocation. The rest is served from cache.

## Viewing generated code

In most IDEs, you can navigate to the generated files under Dependencies > Analyzers > Nullean.Argh.CliParserGenerator. You can also find them in:

```
.artifacts/obj/<YourProject>/<config>/Nullean.Argh.Generator/Nullean.Argh.CliParserGenerator/
```
