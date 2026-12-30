using Nullean.Argh;
using Nullean.Argh.Tests.PowerShellHost;

// what arrives is what the tests look at
if (args is not [['_', '_', ..], ..] and not ["--version"])
	Console.WriteLine("args: " + string.Join("|", args));

var app = new ArghApp();
app.UseCliDescription("The app of the PowerShell tests.");
app.UseGlobalOptions<Globals>();
app.Map<RootCommands>();
app.MapNamespace<StorageCommands>("storage");
return await app.RunAsync(args);
