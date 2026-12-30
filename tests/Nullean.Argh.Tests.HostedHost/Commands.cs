using Nullean.Argh.Middleware;

namespace Nullean.Argh.Tests.HostedHost;

public class GlobalOptions
{
	public string Config { get; set; } = "default";
}

public class StorageOptions : GlobalOptions
{
	public string Zone { get; set; } = "none";
}

/// <summary>A service that isn't created by Argh.</summary>
public class Audit(GlobalOptions options)
{
	public string Config => options.Config;
}

public class AuditMiddleware(Audit audit) : ICommandMiddleware
{
	public async ValueTask InvokeAsync(CommandContext context, CommandMiddlewareDelegate next)
	{
		Console.WriteLine($"audit:{audit.Config}");
		await next(context);
	}
}

public class RootCommands(Audit audit, GlobalOptions options)
{
	/// <summary>Prints the config each source has.</summary>
	public void Show(GlobalOptions parameter) => Console.WriteLine($"constructor:{options.Config} parameter:{parameter.Config} service:{audit.Config}");
}

public class StorageCommands(Audit audit, StorageOptions options)
{
	/// <summary>Prints the namespace options.</summary>
	public void List() => Console.WriteLine($"constructor:{options.Config}/{options.Zone} service:{audit.Config}");
}
