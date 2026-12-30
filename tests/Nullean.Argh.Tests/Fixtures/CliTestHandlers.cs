using System.Collections.Generic;
using System.Linq;
using System.Threading;
using External.Ns.Options;
using Nullean.Argh;
using Nullean.Argh.Parsing;
using Nullean.Argh.Tests.ReferencedDtos;

namespace Nullean.Argh.Tests.Fixtures;

internal enum TestColor
{
	/// <summary>The color red.</summary>
	Red,
	/// <summary>The color blue.</summary>
	Blue
}

internal enum TestPalette
{
	/// <summary>A warm red hue.</summary>
	[EnumValue("fire-red")]
	FireRed,
	/// <summary>A deep ocean blue.</summary>
	[EnumValue("ocean-blue")]
	OceanBlue,
	/// <summary>Lush green.</summary>
	Green
}

/// <summary>Sample record bound via <see cref="AsParametersAttribute"/>.</summary>
/// <param name="Env">Deployment environment name.</param>
/// <param name="Port">Listen port.</param>
internal sealed record DeployCliArgs(string Env, int Port);

/// <summary><see cref="AsParametersAttribute"/> record with injected <see cref="CancellationToken"/> (must follow all CLI-bound members).</summary>
internal sealed record AsParamsWithCtArgs(string Env, int Port, CancellationToken Ct);

/// <summary>Record with nullable value types for <see cref="AsParametersAttribute"/> binding coverage.</summary>
internal sealed record NullableNumericAsParamsArgs(int? Rps, int? MaxPages);

/// <summary>AsParameters: <see cref="FixtureSeverity"/> with default + <see cref="FixtureConfigSource"/>? (CS0136: one <c>out</c> per enum, not a shared <c>__ev</c>).</summary>
internal sealed class MultiEnumAsParamsArgs
{
	public FixtureSeverity Severity { get; set; } = FixtureSeverity.Information;
	public FixtureConfigSource? ConfigSource { get; set; }
}

/// <summary>Record with optional <see cref="Uri"/> for <see cref="AsParametersAttribute"/> binding coverage.</summary>
internal sealed record OptionalUriAsParamsArgs(Uri? Endpoint);

/// <summary>Record with <see cref="IReadOnlySet{T}"/> for set-binding coverage.</summary>
/// <param name="TagIds">Set of integer tag IDs.</param>
internal sealed record TagSetArgs(IReadOnlySet<int> TagIds);

/// <summary>Record with property-targeted <see cref="CollectionSyntaxAttribute"/> on supported collection members.</summary>
internal sealed record CollectionSyntaxAsParamsArgs(
	[property: CollectionSyntax(Separator = ",")] IReadOnlySet<int> TagIds,
	[property: CollectionSyntax(Separator = "|")] List<string> Labels,
	[property: CollectionSyntax(Separator = ";")] int[] Ports
);

/// <summary>Init-property [AsParameters] DTO with optional collection syntax separator.</summary>
internal sealed class OptionalCollectionSyntaxAsParamsArgs
{
	[CollectionSyntax(Separator = ",")]
	public IReadOnlySet<int>? TagIds { get; init; }

	public string? Output { get; init; }
}

/// <summary>Init-property [AsParameters] DTO with a property-level custom parser.</summary>
internal sealed class PointAsParamsArgs
{
	[ArgumentParser(typeof(CliTestHandlers.PointParser))]
	public CliTestHandlers.Point Point { get; init; }
}

/// <summary>[AsParameters] DTO with two members that use the same custom parser.</summary>
internal sealed class TwoPointsArgs
{
	[ArgumentParser(typeof(CliTestHandlers.PointParser))]
	public CliTestHandlers.Point From { get; init; }

	[ArgumentParser(typeof(CliTestHandlers.PointParser))]
	public CliTestHandlers.Point To { get; init; }
}

/// <summary>Init-property [AsParameters] DTO with each special scalar type, plain (required) and nullable.</summary>
internal sealed class ScalarAsParamsArgs
{
	public TimeSpan Span { get; init; }
	public TimeSpan? SpanOpt { get; init; }
	public DateTime Stamp { get; init; }
	public DateTime? StampOpt { get; init; }
	public DateTimeOffset Offset { get; init; }
	public DateTimeOffset? OffsetOpt { get; init; }
	public DateOnly Day { get; init; }
	public DateOnly? DayOpt { get; init; }
	public TimeOnly Clock { get; init; }
	public TimeOnly? ClockOpt { get; init; }
	public Uri Link { get; init; } = null!;
	public Uri? LinkOpt { get; init; }
	public FileInfo Doc { get; init; } = null!;
	public FileInfo? DocOpt { get; init; }
	public DirectoryInfo Folder { get; init; } = null!;
	public DirectoryInfo? FolderOpt { get; init; }
}

/// <summary>Init-only bound object for XML documentation in help output.</summary>
internal sealed class PropDocBoundArgs
{
	/// <summary>Argh_help_doc_alpha_unique.</summary>
	public string Alpha { get; init; } = "";

	/// <summary>Argh_help_doc_beta_unique.</summary>
	public int Beta { get; init; }
}

internal sealed class ParamCommentRecord
{
	/// <summary>Argh_help_doc_gamma_unique.</summary>
	public string Gamma { get; init; } = "";
}

internal static class CliTestHandlers
{
	/// <summary>Greet someone by name.</summary>
	/// <remarks>See <see cref="CliRegistrationModule.DocLambdaEcho"/>; set <paramref name="name"/>.</remarks>
	/// <example>hello --name world</example>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="name">The name to greet.</param>
	[MiddlewareAttribute<TestsPerCommandMiddleware>]
	public static void Hello(TestGlobalCliOptions g, string name)
	{
		var mode = string.IsNullOrEmpty(g.Mode) ? "" : ":" + g.Mode;
		Console.Out.WriteLine($"ok:{name}{mode}");
	}

	/// <summary>Greet by name without a global-options handler parameter (-m still parses).</summary>
	/// <param name="name">The name.</param>
	[NoOptionsInjection]
	[CommandIntrinsic]
	public static void NinHello(string name) => Console.Out.WriteLine($"nin:{name}");

	/// <summary>Enum and short options.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="color">-c,--colour, Pick a color.</param>
	/// <param name="name">-n,--name, Display name</param>
	public static void EnumCmd(TestGlobalCliOptions g, TestColor color, string name) => Console.Out.WriteLine($"ok:{color}:{name}");

	/// <summary>Enum with custom CLI value strings via EnumValueAttribute.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="palette">Pick a palette color using kebab-case CLI values.</param>
	public static void EnumValueCmd(TestGlobalCliOptions g, TestPalette palette) => Console.Out.WriteLine($"enum-value:{palette}");

	public static void Deploy(TestGlobalCliOptions g, [AsParameters("app")] DeployCliArgs args) => Console.Out.WriteLine($"deploy:{args.Env}:{args.Port}");

	public static void AsParamsWithCt(TestGlobalCliOptions g, [AsParameters("run")] AsParamsWithCtArgs args) =>
		Console.Out.WriteLine($"as-params-ct:{args.Env}:{args.Port}:{args.Ct.CanBeCanceled}");

	public static void NullableNumericAsParams(TestGlobalCliOptions g, [AsParameters("labs")] NullableNumericAsParamsArgs args) =>
		Console.Out.WriteLine($"nullable-numeric:{args.Rps?.ToString() ?? "null"}:{args.MaxPages?.ToString() ?? "null"}");

	public static void MultiEnumAsParams(TestGlobalCliOptions g, [AsParameters("mix")] MultiEnumAsParamsArgs args) =>
		Console.Out.WriteLine($"multi-enum:{args.Severity}:{args.ConfigSource?.ToString() ?? "null"}");

	public static void OptionalUriAsParams(TestGlobalCliOptions g, [AsParameters] OptionalUriAsParamsArgs args) =>
		Console.Out.WriteLine($"optional-uri:{args.Endpoint?.ToString() ?? "null"}");

	public static void PropDocAsParams(TestGlobalCliOptions g, [AsParameters] PropDocBoundArgs args) =>
		Console.Out.WriteLine($"prop-doc:{args.Alpha}:{args.Beta}");

	public static void ParamCommentRecordCmd(TestGlobalCliOptions g, [AsParameters] ParamCommentRecord r) => Console.Out.WriteLine($"param-comment:{r.Gamma}");

	public static void Tags(TestGlobalCliOptions g, List<string> tags) => Console.Out.WriteLine("tags:" + string.Join(",", tags));

	/// <summary>Regression: braces in XML docs must not become C# interpolation in generated help.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="description">Supports {version} and {owner} placeholders.</param>
	public static void BraceDoc(TestGlobalCliOptions g, string? description = null) => Console.Out.WriteLine("brace-doc:" + (description ?? ""));

	/// <summary>XML docs with non-ASCII text in the remarks and parameters.</summary>
	/// <remarks>Remarks: naïve café, 日本語, 😀. Entities: &#233; &#x1F680;.</remarks>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="speed">Speed — fast or slow, 速い, 🚀.</param>
	public static void NonAsciiDocs(TestGlobalCliOptions g, string speed) => Console.Out.WriteLine($"speed:{speed}");

	// For global enum re-parse after command test
	public static void SeverityCmd(TestGlobalCliOptions g) => Console.Out.WriteLine($"severity:{g.Severity}");

	// For bool? test
	public static void DryRunCmd(TestGlobalCliOptions g, bool? dryRun = null) => Console.Out.WriteLine($"dry-run:{dryRun?.ToString().ToLower() ?? "null"}");

	// For int parsing test
	public static void CountCmd(TestGlobalCliOptions g, int count) => Console.Out.WriteLine($"count:{count}");

	// For FileInfo test
	public static void FileCmd(TestGlobalCliOptions g, FileInfo file) => Console.Out.WriteLine($"file:{file.Name}");

	// For DirectoryInfo test
	public static void DirCmd(TestGlobalCliOptions g, DirectoryInfo dir) => Console.Out.WriteLine($"dir:{dir.Name}");

	// For Uri test
	public static void UriCmd(TestGlobalCliOptions g, Uri uri) => Console.Out.WriteLine($"uri:{uri.Host}");

	/// <param name="g">Injected global CLI options.</param>
	/// <param name="duration">Duration flag.</param>
	/// <param name="on">A calendar date.</param>
	public static void TemporalCmd(TestGlobalCliOptions g, TimeSpan duration, DateOnly on) =>
		Console.Out.WriteLine($"temporal:{duration.TotalSeconds}:{on:yyyy-MM-dd}");

	/// <param name="g">Injected global CLI options.</param>
	/// <param name="at">A time of day.</param>
	/// <param name="until">An optional time of day.</param>
	public static void TimeOnlyCmd(TestGlobalCliOptions g, TimeOnly at, TimeOnly? until = null) =>
		Console.Out.WriteLine($"time-only:{at:HH:mm:ss}:{(until is { } u ? u.ToString("HH:mm:ss") : "none")}");

	public static void AsParamsScalars(TestGlobalCliOptions g, [AsParameters] ScalarAsParamsArgs a) =>
		WriteScalars(
			a.Span,
			a.SpanOpt,
			a.Stamp,
			a.StampOpt,
			a.Offset,
			a.OffsetOpt,
			a.Day,
			a.DayOpt,
			a.Clock,
			a.ClockOpt,
			a.Link,
			a.LinkOpt,
			a.Doc,
			a.DocOpt,
			a.Folder,
			a.FolderOpt
		);

	public static void ScalarsNsShow(ScalarNamespaceOptions o) =>
		WriteScalars(
			o.Span,
			o.SpanOpt,
			o.Stamp,
			o.StampOpt,
			o.Offset,
			o.OffsetOpt,
			o.Day,
			o.DayOpt,
			o.Clock,
			o.ClockOpt,
			o.Link,
			o.LinkOpt,
			o.Doc,
			o.DocOpt,
			o.Folder,
			o.FolderOpt
		);

	// One "name=value" line per member, in a culture-independent form; null prints "none".
	private static void WriteScalars(params object?[] values)
	{
		string[] names =
		[
			"span",
			"span-opt",
			"stamp",
			"stamp-opt",
			"offset",
			"offset-opt",
			"day",
			"day-opt",
			"clock",
			"clock-opt",
			"link",
			"link-opt",
			"doc",
			"doc-opt",
			"folder",
			"folder-opt"
		];
		for (var i = 0; i < names.Length; i++)
		{
			var text = values[i] switch
			{
				null => "none",
				TimeSpan t => t.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
				DateTime d => d.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
				DateTimeOffset d => d.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
				DateOnly d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
				TimeOnly t => t.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
				FileSystemInfo f => f.Name,
				var v => v.ToString(),
			};
			Console.Out.WriteLine($"{names[i]}={text}");
		}
	}

	// For custom parser test
	public static void PointCmd(TestGlobalCliOptions g, [ArgumentParser(typeof(PointParser))] Point point) =>
		Console.Out.WriteLine($"point:{point.X},{point.Y}");

	/// <summary>Parameters named like generated locals, and two of each parse kind in one method.</summary>
	public static void LocalNames(
		TestGlobalCliOptions g,
		[ArgumentParser(typeof(PointParser))] Point start,
		[ArgumentParser(typeof(PointParser))] Point end,
		string? args = null,
		string? flags = null,
		string? positionals = null,
		string? i = null,
		string? a = null,
		string? eq = null,
		string? ct = null,
		string? fooBar = null,
		string? foo_bar = null,
		TimeSpan? wait = null,
		TimeSpan? delay = null,
		Uri? home = null,
		Uri? mirror = null
	) =>
		Console.Out.WriteLine(
			string.Join(
				"|",
				$"{start.X},{start.Y}",
				$"{end.X},{end.Y}",
				args,
				flags,
				positionals,
				i,
				a,
				eq,
				ct,
				fooBar,
				foo_bar,
				wait?.TotalSeconds,
				delay?.TotalSeconds,
				home?.Host,
				mirror?.Host
			)
		);

	/// <summary>Two members of one DTO that use the same custom parser.</summary>
	public static void LocalNamesDto(TestGlobalCliOptions g, [AsParameters] TwoPointsArgs args) =>
		Console.Out.WriteLine($"{args.From.X},{args.From.Y}|{args.To.X},{args.To.Y}");

	/// <summary>Parameters named like another parameter plus a parse temporary's name.</summary>
	public static void LocalNamesTemps(
		TestGlobalCliOptions g,
		string? name = null,
		string? nameText = null,
		string? name_text = null,
		bool? on = null,
		string? on_yesVal = null,
		string[]? tags = null,
		string? tags_acc = null
	) => Console.Out.WriteLine(string.Join("|", name, nameText, name_text, on, on_yesVal, string.Join("+", tags ?? []), tags_acc));

	public static void PointAsParamsCmd(TestGlobalCliOptions g, [AsParameters] PointAsParamsArgs args) =>
		Console.Out.WriteLine($"point-as-params:{args.Point.X},{args.Point.Y}");

	// Whole-collection [ArgumentParser] on IReadOnlySet<T> (parser returns the whole set)
	public static void TagSetParser(TestGlobalCliOptions g, [ArgumentParser(typeof(StringSetParser))] IReadOnlySet<string> tags) =>
		Console.Out.WriteLine("tag-set-parser:" + string.Join(",", tags.OrderBy(x => x)));

	public static void TagSetParserOpt(TestGlobalCliOptions g, [ArgumentParser(typeof(StringSetParser))] IReadOnlySet<string>? tags) =>
		Console.Out.WriteLine("tag-set-parser-opt:" + (tags is null ? "null" : string.Join(",", tags.OrderBy(x => x))));

	// IReadOnlySet<T> handlers
	public static void TagSet(TestGlobalCliOptions g, IReadOnlySet<int> tagIds) => Console.Out.WriteLine("tag-set:" + string.Join(",", tagIds.OrderBy(x => x)));

	public static void ColorSet(TestGlobalCliOptions g, IReadOnlySet<TestColor> colors) =>
		Console.Out.WriteLine("color-set:" + string.Join(",", colors.OrderBy(x => (int)x)));

	public static void OptTagSet(TestGlobalCliOptions g, IReadOnlySet<int>? tagIds) =>
		Console.Out.WriteLine("opt-tag-set:" + (tagIds is null ? "null" : tagIds.Count == 0 ? "empty" : string.Join(",", tagIds.OrderBy(x => x))));

	public static void AsParamsTagSet(TestGlobalCliOptions g, [AsParameters] TagSetArgs args) =>
		Console.Out.WriteLine("as-params-tag-set:" + string.Join(",", args.TagIds.OrderBy(x => x)));

	public static void AsParamsCollectionSyntax(TestGlobalCliOptions g, [AsParameters("cs")] CollectionSyntaxAsParamsArgs args) =>
		Console.Out.WriteLine(
			"as-params-collection-syntax:" + string.Join(",", args.TagIds.OrderBy(x => x)) + ":" + string.Join(",", args.Labels) + ":" + string.Join(
				",",
				args.Ports
			)
		);

	public static void AsParamsOptionalCollectionSyntax(TestGlobalCliOptions g, [AsParameters("ocs")] OptionalCollectionSyntaxAsParamsArgs args) =>
		Console.Out.WriteLine(
			"as-params-optional-collection-syntax:" +
				(args.TagIds is null ? "null" : args.TagIds.Count == 0 ? "empty" : string.Join(",", args.TagIds.OrderBy(x => x))) + ":" +
				(args.Output ?? "null")
		);

	public static void AsParamsReferencedDto(TestGlobalCliOptions g, [AsParameters] IsolatedBuildOptions options) =>
		Console.Out.WriteLine($"as-params-referenced:{options.Path ?? "null"}:{options.Output ?? "null"}:{options.Source?.ToString() ?? "null"}");

	// Regression: a synchronous handler returning int must propagate that value as the process exit code.
	[NoOptionsInjection]
	public static int ExitCodeCmd(int code)
	{
		Console.Out.WriteLine($"exit-code:{code}");
		return code;
	}

	internal readonly record struct Point(int X, int Y);

	internal sealed class PointParser : IArgumentParser<Point>
	{
		public bool TryParse(string raw, ParserOptions options, out Point value)
		{
			value = default;
			var parts = raw.Split(',');
			if (parts.Length == 2 && int.TryParse(parts[0], out var x) && int.TryParse(parts[1], out var y))
			{
				value = new Point(x, y);
				return true;
			}
			return false;
		}
	}

	internal sealed class StringSetParser : IArgumentParser<IReadOnlySet<string>>
	{
		public bool TryParse(string raw, ParserOptions options, out IReadOnlySet<string> value)
		{
			value = new HashSet<string>(raw.Split(',', StringSplitOptions.RemoveEmptyEntries));
			return true;
		}
	}
}

/// <summary>Handlers under <c>billing tools</c> for AGH0022 nested-namespace regression.</summary>
internal static class BillingToolsHandlers
{
	public static void Status(TestGlobalCliOptions g) => Console.Out.WriteLine("billing-tools-status");
}

/// <summary>Handlers under <c>support tools</c> for AGH0022 nested-namespace regression.</summary>
internal static class SupportToolsHandlers
{
	public static void Status(TestGlobalCliOptions g) => Console.Out.WriteLine("support-tools-status");
}

/// <summary>Release stage with an <c>[Experimental]</c> member, which the generated parse switch references.</summary>
internal enum FixtureStage
{
	Stable,

	[System.Diagnostics.CodeAnalysis.Experimental("ARGHTEST001")]
	Preview
}

/// <summary>Handlers for obsolete and experimental APIs used by generated code.</summary>
internal static class ExperimentalApiHandlers
{
	/// <summary>Uses an experimental enum member through the generated code.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="stage">Release stage.</param>
	public static void ExperimentalApi(TestGlobalCliOptions g, FixtureStage stage = FixtureStage.Stable) => Console.Out.WriteLine($"stage:{stage}");
}

/// <summary>Handlers for environment variable binding tests.</summary>
internal static class EnvBindingHandlers
{
	/// <summary>Echo a token from either the flag or an env var fallback.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="token">-t, --token, The token value.</param>
	public static void EnvCmd(TestGlobalCliOptions g, [Env("MY_APP_TOKEN")] string? token = null) => Console.Out.WriteLine($"env-token:{token}");

	/// <summary>Echo a required value that can come from an env var.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="secret">The required secret value.</param>
	public static void EnvRequired(TestGlobalCliOptions g, [Env("MY_APP_SECRET")] string secret) => Console.Out.WriteLine($"env-secret:{secret}");

	/// <summary>Echo a boolean flag that supports env var fallback.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="verbose">--verbose, Enable verbose mode.</param>
	public static void EnvBool(TestGlobalCliOptions g, [Env("MY_APP_VERBOSE")] bool verbose = false) => Console.Out.WriteLine($"env-verbose:{verbose}");

	/// <summary>Echo global option api-url which is env-bound to TEST_API_URL.</summary>
	/// <param name="g">Injected global CLI options.</param>
	public static void EnvGlobal(TestGlobalCliOptions g) => Console.Out.WriteLine($"env-global-api-url:{g.ApiUrl}");

	/// <summary>Echo namespace option key which is env-bound to TEST_NS_KEY.</summary>
	/// <param name="o">Namespace-scoped options with env binding.</param>
	public static void EnvNs(EnvTestNamespaceOptions o) => Console.Out.WriteLine($"env-ns-key:{o.Key}");
}

/// <summary>
/// Cross-assembly [AsParameters] handler.
/// Tests that non-nullable init properties with C# initializers are not required when the
/// [AsParameters] DTO type comes from a referenced assembly.
/// </summary>
internal static class CrossAssemblyHandlers
{
	public static void Echo(TestGlobalCliOptions g, [AsParameters] CrossAssemblyAsParamsDto o) => Console.Out.WriteLine($"cross-assembly:{o.Level}:{o.Tag}");

	/// <summary>Echo verbose and tag from an [AsParameters] DTO in an unrelated external namespace.</summary>
	/// <param name="g">Injected global CLI options.</param>
	/// <param name="opts">External-namespace [AsParameters] DTO (External.Ns.Options.ExternalNsGlobalOptions).</param>
	public static void ExternalNsEcho(TestGlobalCliOptions g, [AsParameters] ExternalNsGlobalOptions opts) =>
		Console.Out.WriteLine($"ext-ns-as-params:{opts.Verbose}:{opts.Tag}");
}
