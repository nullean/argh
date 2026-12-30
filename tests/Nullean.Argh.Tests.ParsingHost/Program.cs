using Nullean.Argh;
using Nullean.Argh.Tests.ParsingHost;
using Nullean.Argh.Validation;

ArghValidation.Register<Target>(static t => t.Name == "bad" ? [new ArghValidationError("must not be bad.", nameof(Target.Name))] : []);

var app = new ArghApp();
app.UseGlobalOptions<GlobalOptions>();
app.Map("count", Handlers.Count);
app.Map("rest", Handlers.Rest);
app.Map("flags", Handlers.Flags);
app.Map("tags", Handlers.Tags);
app.Map("need-tags", Handlers.NeedTags);
app.Map("items", Handlers.Items);
app.Map("secrets", Handlers.Secrets);
app.Map("file", Handlers.File);
app.Map("folder", Handlers.Folder);
app.Map("switch", Handlers.Switch);
app.Map("any-path", Handlers.AnyPath);
app.Map("files", Handlers.Files);
app.Map("target", Handlers.Validated);
app.Map("size", Handlers.Sized);
app.Map("letters", Handlers.Letters);
app.Map("noise", Handlers.Noise);
app.Map("convert", Handlers.Convert);
app.Map("convert-arg", Handlers.ConvertArgument);
app.MapNamespace("plain", "No options.", static ns => ns.Map("run", Handlers.Run));
app.MapNamespace("own", "Options of its own.", static ns =>
{
	ns.UseNamespaceOptions<ZoneOptions>();
	ns.Map("run", Handlers.RunZone);
	ns.Map("copy", Handlers.Copy);
	ns.MapNamespace("inner", "Takes the options of its parent.", static inner => inner.Map("run", Handlers.RunZone));
});

return await app.RunAsync(args);
