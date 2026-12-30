using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nullean.Argh.Hosting;
using Nullean.Argh.Runtime;
using Nullean.Argh.Tests.HostedHost;
using Nullean.Argh.Validation;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<Audit>();
builder.Services.AddScoped<Connection>();
builder.Services.AddScoped<ConnectionMiddleware>();
builder.Services.AddArgh(args, app =>
{
	app.UseGlobalOptions<GlobalOptions>();
	app.UseMiddleware<AuditMiddleware>();
	app.MapScoped<RootCommands>();
	app.MapScoped<ConnectionCommands>();
	app.MapNamespace<StorageCommands>("storage", g => g.UseNamespaceOptions<StorageOptions>());
});

ArghValidation.Register<QueryArgs>(_ =>
{
	ArghServices.ServiceProvider!.GetRequiredService<Connection>().Use("validator");
	return [];
});

await builder.Build().RunAsync();
