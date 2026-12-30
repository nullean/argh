using Nullean.Argh;
using Nullean.Argh.Tests.BoolHost;

var app = new ArghApp();
app.UseGlobalOptions<GlobalOptions>();
app.Map("bool-flags", BoolHandlers.BoolFlags);
app.Map("bool-args", BoolHandlers.BoolArgs);
app.Map("bool-list", BoolHandlers.BoolList);
app.Map("bool-dto", BoolHandlers.BoolDto);
app.Map("bool-union", BoolHandlers.BoolUnion);
app.Map("bool-global", BoolHandlers.BoolGlobal);
app.MapNamespace("bool-ns", "Bool namespace options.", static g =>
{
	g.UseNamespaceOptions<NamespaceOptions>();
	g.Map("show", BoolHandlers.BoolNs);
});

return await app.RunAsync(args);
