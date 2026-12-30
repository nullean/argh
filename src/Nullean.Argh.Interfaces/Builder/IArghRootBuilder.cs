using System.Globalization;
using Nullean.Argh.Documentation;
using Nullean.Argh.Parsing;

namespace Nullean.Argh.Builder;

/// <summary>
/// Extends <see cref="IArghBuilder"/> with methods that are only meaningful at the application root (not inside a namespace configure callback).
/// </summary>
public interface IArghRootBuilder : IArghBuilder
{
	/// <summary>
	/// Sets a one-line description shown in root <c>--help</c> output, beneath the Usage line.
	/// Cannot be combined with <c>MapRoot</c>; the generator reports <c>AGH0023</c> if both are present.
	/// </summary>
	IArghRootBuilder UseCliDescription(string description);

	/// <summary>
	/// Documents environment variables and optional configuration files the program reads.
	/// Analyzed by the source generator and emitted as the <c>environment</c> object in <c>__schema</c> output.
	/// Arguments must be <c>new CliEnvVar(...)</c> or <c>new CliConfigFile(...)</c> object creation
	/// expressions with string/bool literals so the generator can extract them statically.
	/// </summary>
	IArghRootBuilder DocumentEnvironmentVariables(CliEnvVar[]? variables = null, CliConfigFile[]? configFiles = null);

	/// <summary>
	/// Sets a prefix prepended to every flag name to derive an environment variable fallback.
	/// For example, <c>UseEnvironmentPrefix("MY_APP_")</c> maps <c>--output-dir</c> to <c>MY_APP_OUTPUT_DIR</c>.
	/// Individual parameters can override with <c>[Env("EXPLICIT_NAME")]</c>.
	/// The argument MUST be a string literal or constant — the source generator reads it at compile time.
	/// </summary>
	IArghRootBuilder UseEnvironmentPrefix(string prefix);

	/// <summary>
	/// Overrides the <c>version</c> string written into the <c>__schema</c> document.
	/// The argument MUST be a string literal or constant — the source generator reads it at compile time
	/// and bakes it into the emitted schema factory. If unset, the schema version defaults to
	/// the major component of the entry assembly's identity version (e.g. <c>"1"</c>),
	/// so the generated source stays stable across patch/preview bumps.
	/// Does not affect the <c>--version</c> CLI flag, which always shows the full informational version.
	/// </summary>
	IArghRootBuilder UseSchemaVersion(string version);

	/// <summary>
	/// Sets the culture that argument and environment-variable values are parsed with, and that help and errors show numbers in.
	/// Defaults to <see cref="CultureInfo.InvariantCulture"/>. Keeps the styles set with <see cref="UseParserOptions"/>.
	/// Unlike the other root options this is a runtime setting: it applies to every parse after the call.
	/// </summary>
	IArghRootBuilder UseCulture(CultureInfo culture);

	/// <summary>
	/// Sets how argument and environment-variable values are parsed: the culture, number styles and date styles.
	/// Custom <see cref="IArgumentParser{T}"/> implementations receive the same options.
	/// Unlike the other root options this is a runtime setting: it applies to every parse after the call.
	/// </summary>
	IArghRootBuilder UseParserOptions(ParserOptions options);
}
