namespace Nullean.Argh;

/// <summary>
/// Registers an extra name for a command: a <b>hidden alias</b> meant for renamed or moved commands.
/// The old invocation keeps working and runs the same handler instance, is left out of <c>--help</c>, completions and
/// <c>__schema</c>, and by default prints a deprecation notice to <c>stderr</c> that names the new command.
/// </summary>
/// <remarks>
/// <para>
/// One segment (<c>[Alias("gh-release")]</c>) names a sibling of the command in its own namespace.
/// Several segments (<c>[Alias("changelog", "gh-release")]</c>, or one string <c>"changelog gh-release"</c>) are a full path
/// from the app root, so a command can answer to an old name in another namespace, or in a namespace that no longer exists.
/// </para>
/// <para>
/// The alias matches when its segments are the first tokens after any global options. A namespace-scoped option between
/// the segments (<c>changelog --opt x gh-release</c>) does not match an alias path.
/// </para>
/// Use <see cref="ShortcutAttribute"/> for a visible alternative name that is not deprecated.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class AliasAttribute : Attribute
{
	public AliasAttribute(params string[] path) => Path = path;

	/// <summary>The alias: one sibling segment, or a full path from the app root.</summary>
	public string[] Path { get; }

	/// <summary>When <c>true</c> (default) invoking the alias prints a deprecation notice to <c>stderr</c>.</summary>
	public bool Notice { get; set; } = true;
}

/// <summary>
/// Registers a <b>shortcut</b>: a visible alternative name for a command. It runs the same handler, is listed in
/// <c>--help</c> and completions, and prints nothing when used.
/// </summary>
/// <remarks>
/// One segment (<c>[Shortcut("ls")]</c>) names a sibling of the command in its own namespace. Several segments are a full
/// path from the app root (<c>[Shortcut("ls")]</c> on <c>storage list</c> gives <c>myapp storage ls</c>;
/// <c>[Shortcut("ls", "all")]</c> gives <c>myapp ls all</c>). To shortcut a whole namespace use
/// <see cref="ArghAliasExtensions.MapShortcut{T}"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class ShortcutAttribute : Attribute
{
	public ShortcutAttribute(params string[] path) => Path = path;

	/// <summary>The shortcut: one sibling segment, or a full path from the app root.</summary>
	public string[] Path { get; }
}

/// <summary>
/// <c>MapAlias</c> and <c>MapShortcut</c> register alternative paths for a command or a whole namespace without
/// touching its handler. They are read by the source generator and are no-ops at runtime, so every argument must be a string literal or constant.
/// </summary>
public static class ArghAliasExtensions
{
	/// <summary>
	/// Hidden alias: <paramref name="alias"/> (a space-separated path from the app root, e.g. <c>"changelog gh-release"</c>)
	/// resolves to the command or namespace at <paramref name="target"/> (e.g. <c>"release adhoc"</c>). It is left out of help,
	/// completions and <c>__schema</c>. Works in any scope; both paths are always absolute.
	/// </summary>
	/// <param name="builder">The builder.</param>
	/// <param name="alias">The old path.</param>
	/// <param name="target">The path that exists.</param>
	/// <param name="notice">When <c>true</c> (default) invoking the alias prints a deprecation notice to <c>stderr</c>.</param>
	public static T MapAlias<T>(this T builder, string alias, string target, bool notice = true) where T : Builder.IArghBuilder => builder;

	/// <summary>
	/// Hidden alias with a manual bridge from the old invocation to the new one. <paramref name="rewrite"/> receives every
	/// token after the alias path, exactly as typed, and returns the tokens for <paramref name="target"/>. Use it when the
	/// arguments changed shape, e.g. <c>--metadata X</c> became a positional.
	/// </summary>
	/// <param name="builder">The builder.</param>
	/// <param name="alias">The old path.</param>
	/// <param name="target">The path that exists.</param>
	/// <param name="rewrite">A method group of a static, non-private method <c>string[] Rewrite(string[] args)</c>; anything else is <c>AGH0040</c>.</param>
	/// <param name="notice">When <c>true</c> (default) invoking the alias prints a deprecation notice to <c>stderr</c>.</param>
	public static T MapAlias<T>(
		this T builder,
		string alias,
		string target,
		Func<string[], string[]> rewrite,
		bool notice = true
	) where T : Builder.IArghBuilder => builder;

	/// <summary>
	/// Visible shortcut: <paramref name="shortcut"/> (a space-separated path from the app root) resolves to the command or
	/// namespace at <paramref name="target"/>. It is listed in help and completions and prints nothing when used.
	/// </summary>
	/// <param name="builder">The builder.</param>
	/// <param name="shortcut">The alternative path.</param>
	/// <param name="target">The path that exists.</param>
	public static T MapShortcut<T>(this T builder, string shortcut, string target) where T : Builder.IArghBuilder => builder;
}
