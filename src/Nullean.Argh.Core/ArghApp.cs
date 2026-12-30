using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Nullean.Argh.Builder;
using Nullean.Argh.Documentation;
using Nullean.Argh.Help;
using Nullean.Argh.Parsing;
using Nullean.Argh.Runtime;

namespace Nullean.Argh;

/// <summary>
/// Fluent registration surface. Call sites are analyzed by the source generator; these methods are no-ops at runtime.
/// </summary>
public sealed partial class ArghApp : IArghRootBuilder
{
	private readonly string _commandNamespacePath;
	private static readonly Dictionary<string, Delegate> Lambdas = new(StringComparer.OrdinalIgnoreCase);

	public ArghApp() => _commandNamespacePath = "";
	private ArghApp(string commandNamespacePath) => _commandNamespacePath = commandNamespacePath;

	/// <summary>Parses typed options before routing; available to all commands (see namespace options).</summary>
	public ArghApp UseGlobalOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class => this;

	/// <summary>Registers a named command backed by a method group or lambda.</summary>
	public ArghApp Map(string name, Delegate handler)
	{
		var key = _commandNamespacePath.Length == 0 ? name : _commandNamespacePath + "/" + name;
		Lambdas[key] = handler;
		return this;
	}

	/// <summary>Registers every public method on <typeparamref name="T"/> as a command.</summary>
	public ArghApp Map<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class => this;

	/// <summary>Sets a one-line description shown in root <c>--help</c> output. Analyzed by the source generator; no-op at runtime.</summary>
	public ArghApp UseCliDescription(string description) => this;

	/// <summary>Documents environment variables and config files the program reads. Analyzed by the source generator; no-op at runtime.</summary>
	public ArghApp DocumentEnvironmentVariables(CliEnvVar[]? variables = null, CliConfigFile[]? configFiles = null) => this;

	/// <summary>Overrides the schema document's <c>version</c> field. Analyzed by the source generator; no-op at runtime.</summary>
	public ArghApp UseSchemaVersion(string version) => this;

	/// <summary>
	/// Sets the culture that argument and environment-variable values are parsed with, and that help and errors show numbers in.
	/// Defaults to <see cref="CultureInfo.InvariantCulture"/>. Keeps the styles set with <see cref="UseParserOptions"/>.
	/// Unlike the other builder methods this takes effect at runtime: it replaces <see cref="ArghRuntime.ParserOptions"/>.
	/// </summary>
	public ArghApp UseCulture(CultureInfo culture)
	{
		if (culture is null)
			throw new ArgumentNullException(nameof(culture));
		var current = ArghRuntime.ParserOptions;
		return UseParserOptions(new ParserOptions { Culture = culture, NumberStyles = current.NumberStyles, DateTimeStyles = current.DateTimeStyles });
	}

	/// <summary>
	/// Sets how argument and environment-variable values are parsed: the culture, number styles and date styles.
	/// Unlike the other builder methods this takes effect at runtime: it sets <see cref="ArghRuntime.ParserOptions"/>.
	/// </summary>
	public ArghApp UseParserOptions(ParserOptions options)
	{
		ArghRuntime.ParserOptions = options ?? throw new ArgumentNullException(nameof(options));
		return this;
	}

	/// <summary>Sets a prefix for environment variable fallback names. Analyzed by the source generator; no-op at runtime.</summary>
	public ArghApp UseEnvironmentPrefix(string prefix) => this;

	/// <summary>
	/// Registers a default handler when no subcommand or namespace segment applies at the current scope
	/// (app root or inside a <see cref="MapNamespace"/> block). Analyzed by the source generator.
	/// </summary>
	public ArghApp MapRoot(Delegate handler)
	{
		if (_commandNamespacePath.Length == 0)
			Lambdas["__argh_root"] = handler;
		else
			Lambdas[_commandNamespacePath + "/__argh_root"] = handler;
		return this;
	}

	/// <summary>
	/// Creates a nested command namespace (ASP.NET <c>MapGroup</c> style). The description is shown in root/namespace <c>--help</c> listings; use <see cref="string.Empty"/> when you want no prose.
	/// </summary>
	public ArghApp MapNamespace(string name, string description, Action<IArghBuilder> configure)
	{
		_ = description;
		configure(new ArghBuilder(CreateChildApp(name)));
		return this;
	}

	/// <summary>
	/// Creates a nested namespace with no configure callback; equivalent to <c>MapNamespace&lt;T&gt;(name, _ =&gt; { })</c>.
	/// </summary>
	public ArghApp MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(string name) where T : class =>
		MapNamespace<T>(name, static (IArghBuilder _) =>
		{ });

	/// <summary>
	/// Creates a nested namespace; the listing description is taken from the XML <c>&lt;summary&gt;</c> on <typeparamref name="T"/>.
	/// Public commands on <typeparamref name="T"/> (and nested handler classes) are registered automatically—do not call <c>Map&lt;T&gt;()</c> again inside the configure callback.
	/// </summary>
	public ArghApp MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
		string name,
		Action<IArghBuilder> configure
	) where T : class
	{
		configure(new ArghBuilder(CreateChildApp(name)));
		return this;
	}

	/// <summary>Like <see cref="MapNamespace{T}(string, Action{IArghBuilder})"/> but passes an <see cref="IArghNamespaceBuilder"/> that exposes <see cref="IArghNamespaceBuilder.Segment"/>.</summary>
	public ArghApp MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
		string name,
		Action<IArghNamespaceBuilder> configure
	) where T : class
	{
		configure(new ArghNamespaceBuilder(CreateChildApp(name), name));
		return this;
	}

	/// <summary>
	/// Nested namespace where the segment is resolved at compile time (see <see cref="ArghNamespaceSegmentCodegen"/>).
	/// Requires the source generator to emit registration for <typeparamref name="T"/>.
	/// </summary>
	public ArghApp MapNamespace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
		Action<IArghNamespaceBuilder> configure
	) where T : class
	{
		var seg = ArghNamespaceSegmentCodegen.Get<T>();
		if (seg is null)
		{
			throw new InvalidOperationException(
				"MapNamespace<" + typeof(T).Name +
					">(Action<IArghNamespaceBuilder>) requires the Argh source generator to emit a namespace segment for this type. Use MapNamespace<" + typeof(T).Name +
					">(string name, ...) with an explicit segment, or ensure the project references Nullean.Argh.Generator."
			);
		}

		configure(new ArghNamespaceBuilder(CreateChildApp(seg), seg));
		return this;
	}

	/// <summary>Creates an <see cref="ArghApp"/> for a child namespace segment (same path rules as <see cref="MapNamespace"/>).</summary>
	internal ArghApp CreateChildApp(string name)
	{
		var childPath = _commandNamespacePath.Length == 0 ? name : _commandNamespacePath + "/" + name;
		return new ArghApp(childPath);
	}

	/// <summary>
	/// Hoists every public method on <typeparamref name="T"/> as a named command and sets one as the scope's root alias.
	/// Analyzed by the source generator; no-op at runtime.
	/// </summary>
	public ArghApp MapAndRootAlias<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class => this;

	/// <summary>Typed options for the current namespace; <typeparamref name="T"/> must inherit the parent options type (enforced at compile time).</summary>
	public ArghApp UseNamespaceOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class => this;

	/// <summary>Runs the source-generated CLI for this application (see <see cref="ArghRuntime.RunAsync"/>).</summary>
	public Task<int> RunAsync(string[] args) => ArghRuntime.RunAsync(args);

	/// <summary>Gets the delegate stored for a lambda-registered command by its storage key.</summary>
	public static Delegate? GetRegisteredLambda(string key) => Lambdas.TryGetValue(key, out var h) ? h : null;

	/// <summary>
	/// Gets the delegate stored for a lambda-registered command as a <typeparamref name="T"/>. The compiler gives a lambda
	/// with default values, <c>params</c> or more than 16 parameters a delegate type of its own; it's converted.
	/// </summary>
	public static T GetRegisteredLambda<T>(string key) where T : Delegate
	{
		var handler = GetRegisteredLambda(key) ??
			throw new InvalidOperationException($"The handler of '{key}' isn't registered. Register commands before RunAsync.");
		return handler as T ?? (T)handler.Method.CreateDelegate(typeof(T), handler.Target);
	}

	/// <summary>
	/// Returns <see langword="true"/> if <paramref name="args"/> resolve to a built-in intrinsic command
	/// (<c>--help</c>, <c>-h</c>, <c>--version</c>, <c>__schema</c>, <c>__powershell-module</c>, <c>__completion</c>, <c>__complete</c>)
	/// or a user-defined command marked <c>[CommandIntrinsic]</c>.
	/// <para>
	/// This is the predicate used by <c>AddArgh</c> to suppress host startup logs for intrinsic invocations.
	/// For the pre-host fast-exit path, use <see cref="TryArghIntrinsicCommand"/>.
	/// </para>
	/// </summary>
	public static bool IsIntrinsicCommand(string[] args) => IsArghBuiltinIntrinsic(args) || ArghRuntime.IsUserIntrinsicCommand(args);

	/// <summary>
	/// Pre-host fast path for built-in intrinsic commands. If <paramref name="args"/> match a built-in
	/// (<c>--help</c>, <c>-h</c>, <c>--version</c>, <c>__schema</c>, <c>__powershell-module</c>, <c>__completion</c>, <c>__complete</c>),
	/// the command is executed and the process exits via <see cref="Environment.Exit(int)"/>.
	/// If <paramref name="args"/> do not match, this method returns normally and the caller should continue
	/// building and running the host.
	/// <para>
	/// <b>Expert API.</b> Useful when host startup is expensive and you want zero overhead for built-in
	/// intrinsic commands. Place this call before <c>Host.CreateApplicationBuilder</c>. When omitted,
	/// <c>AddArgh</c> still suppresses startup logs for intrinsic commands automatically.
	/// </para>
	/// </summary>
	/// <example>
	/// <code>
	/// await ArghApp.TryArghIntrinsicCommand(args); // exits here for --help, --version, __schema, etc.
	/// var builder = Host.CreateApplicationBuilder(args);
	/// builder.Services.AddArgh(args, b => { b.Map&lt;MyCommands&gt;(); });
	/// await builder.Build().RunAsync();
	/// </code>
	/// </example>
	public static async Task TryArghIntrinsicCommand(string[] args)
	{
		if (!IsArghBuiltinIntrinsic(args))
			return;
		var code = await ArghRuntime.RunAsync(args).ConfigureAwait(false);
		Environment.Exit(code);
	}

	private static bool IsArghBuiltinIntrinsic(string[] args) =>
		args is { Length: > 0 } && (CompletionProtocol.IsArghMetaCompletionInvocation(args) || AsksForHelpOrVersion(args));

	private static bool AsksForHelpOrVersion(string[] args)
	{
		foreach (var arg in args)
		{
			if (arg == "--")
				return false;
			if (arg is "--help" or "-h")
				return true;
			// Only in front of a command; a command that gets it has an option or argument with this value.
			if (arg == "--version")
				return !ArghRuntime.RoutesToCommand(args);
		}

		return false;
	}
}
