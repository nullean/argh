# Dependency injection

When using `Nullean.Argh.Hosting`, DI integration is fully transparent. Register your handler and middleware types in the service collection and the generated code resolves them automatically. No manual `ServiceProvider` wiring needed.

## Handler with injected service

```csharp
public class DeployCommands(IDeployService deployer)
{
    public async Task<int> Run(string environment)
    {
        await deployer.DeployAsync(environment);
        return 0;
    }
}
```

```csharp
builder.Services.AddScoped<IDeployService, DeployService>(); // <1>
builder.Services.AddArgh(args, b => b.Map<DeployCommands>()); // <2>
```
1. The service must be registered in the DI container
2. Handler type is registered and its public methods become commands

## Scope

Each command runs in a service scope of its own. The handler, middleware and `ArghServices.ServiceProvider` share its scoped services. When the command ends, the scope is disposed asynchronously, before the process exits.

## DI lifetime APIs

| API | Purpose |
|-----|---------|
| `Map<T>()` | Register `T` as transient and add all its public methods as commands. |
| `MapTransient<T>()` / `MapScoped<T>()` / `MapSingleton<T>()` | Same, with an explicit DI lifetime. |
| `UseGlobalOptions<T>()` | Register `T` as the global options type and add it to DI. |
| `UseNamespaceOptions<T>()` | Register `T` as the options type of a namespace and add it to DI. |
| `UseMiddleware<TMiddleware>()` | Register middleware as transient. |
| `UseMiddleware<TMiddleware>(lifetime)` | Register middleware with an explicit DI lifetime. |

## Example with lifetimes

```csharp
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddArgh(args, b =>
{
    b.MapScoped<DeployCommands>();       // <1>
    b.UseMiddleware<AuditMiddleware>(ServiceLifetime.Singleton);   // <2>
    b.Map("ping", PingHandlers.Run);    // <3>
    b.UseGlobalOptions<GlobalOptions>();
});
```
1. One instance per command, disposed when the command ends
2. Single instance for the process
3. Static method - no DI lifetime needed

## Options in a constructor

A handler, middleware or service that takes a global or namespace options type in its constructor gets the values from the command line. A service that is created before the command runs, such as one that a hosted service registered before `AddArgh` needs, gets a new instance with the defaults.

```csharp
public class DeployCommands(IDeployService deployer, GlobalOptions globals)
{
    public Task Run(string environment) => deployer.DeployAsync(environment, globals.Verbose);
}
```

## Without hosting

:::{dropdown} Advanced: using DI without Nullean.Argh.Hosting

For advanced use or when not using `Nullean.Argh.Hosting`: `ArghServices.ServiceProvider` is typed as `System.IServiceProvider` and set to the command's scope when running under a host.

For `Map<T>()` instance methods and `UseMiddleware<T>()` / `[MiddlewareAttribute<T>]`, generated code resolves via `GetService(typeof(T))` when a provider is present. Otherwise it falls back to `new T()`.
:::

## AOT considerations

:::{warning}
For native AOT / trimming, register handler and middleware types explicitly in DI so required constructors are preserved.
:::
