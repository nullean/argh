using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Nullean.Argh;
using Nullean.Argh.Documentation;
using Nullean.Argh.Middleware;
using Nullean.Argh.Parsing;
using Nullean.Argh.Runtime;

namespace Nullean.Argh.Builder;

/// <summary>
/// Default <see cref="IArghBuilder"/> implementation; holds an <see cref="ArghApp"/> for source generator analysis.
/// </summary>
public sealed class ArghBuilder : IArghRootBuilder
{
	private readonly ArghApp _app;

	/// <summary>Initializes a new <see cref="ArghBuilder"/> with a fresh <see cref="ArghApp"/>.</summary>
	public ArghBuilder() : this(new ArghApp())
	{ }

	internal ArghBuilder(ArghApp app) => _app = app ?? throw new ArgumentNullException(nameof(app));

	internal ArghApp App => _app;

	/// <inheritdoc />
	public IArghBuilder UseGlobalOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class
	{
		_ = _app.UseGlobalOptions<T>();
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder Map(string name, Delegate handler)
	{
		_ = _app.Map(name, handler);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder Map<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class
	{
		_ = _app.Map<T>();
		return this;
	}

	/// <inheritdoc />
	public IArghRootBuilder UseCliDescription(string description)
	{
		_ = _app.UseCliDescription(description);
		return this;
	}

	/// <inheritdoc />
	public IArghRootBuilder DocumentEnvironmentVariables(CliEnvVar[]? variables = null, CliConfigFile[]? configFiles = null)
	{
		_ = _app.DocumentEnvironmentVariables(variables, configFiles);
		return this;
	}

	/// <inheritdoc />
	public IArghRootBuilder UseSchemaVersion(string version)
	{
		_ = _app.UseSchemaVersion(version);
		return this;
	}

	/// <inheritdoc />
	public IArghRootBuilder UseCulture(CultureInfo culture)
	{
		_ = _app.UseCulture(culture);
		return this;
	}

	/// <inheritdoc />
	public IArghRootBuilder UseParserOptions(ParserOptions options)
	{
		_ = _app.UseParserOptions(options);
		return this;
	}

	/// <inheritdoc />
	public IArghRootBuilder UseEnvironmentPrefix(string prefix)
	{
		_ = _app.UseEnvironmentPrefix(prefix);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder MapRoot(Delegate handler)
	{
		_ = _app.MapRoot(handler);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder MapNamespace(string name, string description, Action<IArghBuilder> configure)
	{
		_ = _app.MapNamespace(name, description, configure);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(string name) where T : class
	{
		_ = _app.MapNamespace<T>(name);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
		string name,
		Action<IArghBuilder> configure
	) where T : class
	{
		_ = _app.MapNamespace<T>(name, configure);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
		string name,
		Action<IArghNamespaceBuilder> configure
	) where T : class
	{
		_ = _app.MapNamespace<T>(name, configure);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
		Action<IArghNamespaceBuilder> configure
	) where T : class
	{
		_ = _app.MapNamespace<T>(configure);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder MapAndRootAlias<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class
	{
		_ = _app.MapAndRootAlias<T>();
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder UseNamespaceOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class
	{
		_ = _app.UseNamespaceOptions<T>();
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder UseMiddleware(Func<CommandContext, CommandMiddlewareDelegate, ValueTask> middleware)
	{
		_ = _app.UseMiddleware(middleware);
		return this;
	}

	/// <inheritdoc />
	public IArghBuilder UseMiddleware<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TMiddleware>() where TMiddleware : ICommandMiddleware
	{
		_ = _app.UseMiddleware<TMiddleware>();
		return this;
	}

	/// <inheritdoc />
	public Task<int> RunAsync(string[] args) => ArghRuntime.RunAsync(args);
}
