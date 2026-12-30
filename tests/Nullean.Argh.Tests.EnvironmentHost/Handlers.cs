using System.ComponentModel.DataAnnotations;
using Nullean.Argh;

namespace Nullean.Argh.Tests.EnvironmentHost;

public class GlobalOptions
{
	/// <summary>The API key.</summary>
	[Env("ENVHOST_KEY", Only = true)]
	public required string Key { get; init; }

	/// <summary>Print more.</summary>
	public bool Verbose { get; init; }
}

public sealed class NamespaceOptions : GlobalOptions
{
	/// <summary>Seconds to wait.</summary>
	[Env("ENVHOST_WAIT", Only = true)]
	[Range(1, 60)]
	public int Wait { get; init; } = 5;
}

public sealed record Credentials
{
	/// <summary>The access token.</summary>
	[Env("ENVHOST_TOKEN", Only = true)]
	public required string Token { get; init; }

	/// <summary>The user name.</summary>
	public string? User { get; init; }
}

public enum Level
{
	Low,
	High
}

[NoOptionsInjection]
public static class Handlers
{
	/// <summary>Migrates the database. Reads <paramref name="password"/>.</summary>
	/// <param name="server">The database server.</param>
	/// <param name="password">-p,--db-password, The database password.</param>
	public static void Migrate(string server, [Env("ENVHOST_PASSWORD", Only = true)] string password) =>
		Console.WriteLine($"server={server} password={password}");

	/// <summary>The default command.</summary>
	/// <param name="secret">The default command's secret.</param>
	public static void Root([Env("ENVHOST_SECRET", Only = true)] string? secret = null) => Console.WriteLine($"root={secret}");

	/// <summary>Binds the DTO outside a command.</summary>
	public static void Parse() => Console.WriteLine(Credentials.TryParseArgh(["--user", "u"], out var c) ? $"token={c!.Token} user={c.User}" : "not parsed");

	/// <summary>Values of other types.</summary>
	public static void Typed(
		[Env("ENVHOST_PORT", Only = true), Range(1, 100)] int port,
		[Env("ENVHOST_LEVEL", Only = true)] Level? level = null,
		[Env("ENVHOST_ON", Only = true)] bool on = false,
		[Env("ENVHOST_CODE", Only = true), StringLength(4)] string? code = null
	) => Console.WriteLine($"port={port} level={level} on={on} code={code}");

	/// <summary>Members of a DTO.</summary>
	public static void Dto([AsParameters] Credentials credentials) => Console.WriteLine($"token={credentials.Token} user={credentials.User}");

	/// <summary>The same variable, not required here.</summary>
	public static void Optional([Env("ENVHOST_PASSWORD", Only = true)] string? password = null) => Console.WriteLine($"password={password}");

	/// <summary>Shows the namespace options.</summary>
	public static void Show(NamespaceOptions options) => Console.WriteLine($"key={options.Key} wait={options.Wait} verbose={options.Verbose}");
}
