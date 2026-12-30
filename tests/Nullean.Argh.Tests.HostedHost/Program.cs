using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nullean.Argh.Hosting;
using Nullean.Argh.Tests.HostedHost;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<Audit>();
builder.Services.AddArgh(args, app =>
{
	app.UseGlobalOptions<GlobalOptions>();
	app.UseMiddleware<AuditMiddleware>();
	app.MapScoped<RootCommands>();
	app.MapNamespace<StorageCommands>("storage", g => g.UseNamespaceOptions<StorageOptions>());
});

await builder.Build().RunAsync();
