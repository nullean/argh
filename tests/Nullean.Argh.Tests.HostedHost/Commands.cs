using Nullean.Argh.Middleware;
using Nullean.Argh.Tests.InterruptHost;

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

/// <summary>A scoped service that can only be disposed asynchronously.</summary>
public sealed class Connection : IAsyncDisposable
{
	private static int s_count;
	private readonly int _id = ++s_count;

	public void Use(string by) => Console.WriteLine($"{by}:connection {_id}");

	public async ValueTask DisposeAsync()
	{
		await Task.Yield();
		Use("disposed");
	}
}

public class ConnectionMiddleware(Connection connection) : ICommandMiddleware
{
	public async ValueTask InvokeAsync(CommandContext context, CommandMiddlewareDelegate next)
	{
		connection.Use("middleware");
		await next(context);
	}
}

public record QueryArgs(string Text);

[NoOptionsInjection]
public class ConnectionCommands(Connection connection)
{
	/// <summary>Uses the scoped connection.</summary>
	[Middleware<ConnectionMiddleware>]
	public void Query([AsParameters] QueryArgs args) => connection.Use(args.Text);

	/// <summary>Presses Ctrl+C on itself, then waits for the token.</summary>
	public async Task Wait(CancellationToken ct)
	{
		CtrlC.Press();
		await Task.Delay(TimeSpan.FromMinutes(1), ct);
	}
}

public class StorageCommands(Audit audit, StorageOptions options)
{
	/// <summary>Prints the namespace options.</summary>
	public void List() => Console.WriteLine($"constructor:{options.Config}/{options.Zone} service:{audit.Config}");
}
