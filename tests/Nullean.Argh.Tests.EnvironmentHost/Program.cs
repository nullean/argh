using Nullean.Argh;
using Nullean.Argh.Documentation;
using Nullean.Argh.Tests.EnvironmentHost;
using Nullean.Argh.Validation;

ArghValidation.Register<Credentials>(static c => c.Token == "expired" ? [new ArghValidationError("must not be expired.", nameof(Credentials.Token))] : []);

var app = new ArghApp();
app.UseGlobalOptions<GlobalOptions>();
app.DocumentEnvironmentVariables(
	variables: [new CliEnvVar("ENVHOST_KEY", description: "Signs requests", required: true), new CliEnvVar("ENVHOST_REGION", defaultValue: "eu")],
	configFiles: [new CliConfigFile("~/.envhost.json", description: "Settings", required: true)]
);
app.MapRoot(Handlers.Root);
app.Map("migrate", Handlers.Migrate);
app.Map("typed", Handlers.Typed);
app.Map("dto", Handlers.Dto);
app.Map("optional", Handlers.Optional);
app.Map("parse", Handlers.Parse);
app.Map("lambda", ([Env("ENVHOST_PASSWORD", Only = true)] string password) => Console.WriteLine($"password={password}"));
app.MapNamespace("ns", "Namespace options.", static ns =>
{
	ns.UseNamespaceOptions<NamespaceOptions>();
	ns.Map("show", Handlers.Show);
});

return await app.RunAsync(args);
