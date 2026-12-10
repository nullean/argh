using Nullean.Argh;
using Nullean.Argh.Tests.AliasHost;

var app = new ArghApp();
app.UseCliDescription("Alias and shortcut test host.");
app.Map<StatusCommands>();
app.MapNamespace<ReleaseCommands>("release");
app.MapNamespace<ChangelogCommands>("changelog", g => g.MapNamespace<ChangelogAdminCommands>("admin"));
app.MapAlias("old-release", "release");
app.MapAlias("changelog upload", "changelog admin upload", notice: false);
app.MapAlias("changelog push", "changelog admin upload", Rewrites.PushToUpload, notice: false);
app.MapShortcut("rel", "release");
app.MapShortcut("ship", "release adhoc");

return await app.RunAsync(args);
