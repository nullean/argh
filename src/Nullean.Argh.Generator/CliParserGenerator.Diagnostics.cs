using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static readonly DiagnosticDescriptor CommandNamespaceOptionsMustExtendParent = new(
		"AGH0004",
		"Command namespace options type must extend the parent options type",
		"'{0}' must inherit or implement '{1}' for this UseNamespaceOptions<> registration.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor CommandNamespaceOptionsRequiresParent = new(
		"AGH0005",
		"Command namespace options require a parent options type",
		"Register UseGlobalOptions<T>() before UseNamespaceOptions<{0}>(), or ensure the parent namespace declares a compatible base options type.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor HandlerMustBeMethod = new(
		"AGH0002",
		"Handler can't be called by the generated code",
		"The handler must be a lambda, or the name of a method that the generated code can call: not a local function, a private method, a delegate variable or a 'delegate { }'.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor ArgumentOrder = new(
		"AGH0003",
		"Invalid [Argument] parameter order",
		"Parameters marked with [Argument] must start at position 0 and be consecutive.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UseMiddlewareDelegateNotSupported = new(
		"AGH0006",
		"Inline UseMiddleware delegate not emitted",
		"UseMiddleware requires a type argument (UseMiddleware<T>()) for source-generated middleware; inline delegates are not emitted.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor DuplicateCliNames = new(
		"AGH0007",
		"Duplicate CLI names",
		"Multiple parameters map to the same CLI name '{0}' (conflicts when binding or generating help).",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor CollectionPositionalNotSupported = new(
		"AGH0008",
		"Collection parameters must be flags",
		"Collection types are only supported for option flags, not for [Argument] positionals. Use a T[] type for a variadic positional.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor VariadicMustBeLastPositional = new(
		"AGH0031",
		"Variadic positional must be last",
		"A variadic positional (T[] with [Argument]) must be the last positional parameter; no [Argument] parameter may follow it.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor VariadicCollectionMustBeArray = new(
		"AGH0034",
		"Variadic positional must be a T[] array",
		"A variadic positional ([Argument] on a collection) must be declared as a T[] array type. List<T> and other collection interfaces are not supported.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor AsParametersEmptyType = new(
		"AGH0009",
		"AsParameters type has no bindable members",
		"Type '{0}' must expose public primary constructor parameters and/or public settable properties (including inherited) for [AsParameters] binding.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor DuplicateRootCommand = new(
		"AGH0010",
		"Duplicate default command",
		"Only one default handler per scope: MapRoot, or [DefaultCommand].",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor AddRootCommandOnlyAtAppRoot = new(
		"AGH0011",
		"MapRoot only on the root app",
		"Use MapRoot on the root ArghApp only (not inside MapNamespace). For a namespace default handler, call MapRoot inside the MapNamespace configure callback.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor AddNamespaceRootCommandOnlyInNamespace = new(
		"AGH0012",
		"MapRoot only inside a namespace",
		"Use MapRoot inside MapNamespace configuration. For the top-level default, use MapRoot at the app root.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor ReservedCommandName = new(
		"AGH0013",
		"Reserved command name",
		"'{0}' is reserved: Argh handles it before any command, namespace or alias. Choose a different name.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor AddNamespaceRequiresExplicitDescriptionOrType = new(
		"AGH0014",
		"MapNamespace requires a description or entry type",
		"Use MapNamespace(string name, string description, Action<IArghBuilder> configure) with an explicit description (may be empty), or MapNamespace<T>(string name, Action<IArghBuilder> configure) to use type T's XML summary for the namespace listing.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor TextNotConstant = new(
		"AGH0015",
		"Text not known at build time",
		"'{0}' has no effect: it must be a string literal or constant, because it is read at build time.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor RedundantAddInsideAddNamespaceT = new(
		"AGH0016",
		"Redundant Map<T> inside MapNamespace<T>",
		"MapNamespace<{0}> already registers public commands from that type; remove the inner Map<{0}> call.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor NamespaceSegmentUnresolved = new(
		"AGH0017",
		"Namespace segment could not be resolved",
		"MapNamespace<{0}>() without a name requires [NamespaceSegment] with a string argument on the type and/or a single <c>segment</c> in the type XML <summary>.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor NamespaceSegmentConflict = new(
		"AGH0018",
		"Conflicting namespace segment",
		"[NamespaceSegment(\"{0}\")] on the type has no effect, because this call names the namespace '{1}'. Use one name, or leave out the argument.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor MultipleDefaultCommandAttributes = new(
		"AGH0019",
		"Multiple [DefaultCommand] attributes",
		"Type '{0}' has more than one method marked [DefaultCommand]; keep at most one.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor VacuousNamespace = new(
		"AGH0020",
		"Namespace registers no commands",
		"This MapNamespace block does not register any commands, nested namespaces, or default handlers.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor CommandMustInjectOptions = new(
		"AGH0021",
		"Command does not inject required options type",
		"'{0}' must inject '{1}' as a method parameter or constructor parameter.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor NamespaceSegmentSanitizationCollision = new(
		"AGH0022",
		"Namespace segment names collide after identifier sanitization",
		"Namespace segment names '{0}' and '{1}' collide after identifier sanitization (both become '{2}').",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UseCliDescriptionConflictsWithMapRoot = new(
		"AGH0023",
		"UseCliDescription conflicts with MapRoot",
		"UseCliDescription cannot be combined with MapRoot: the root command handler's XML summary is already shown as the description. Remove one or the other.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UriSchemeOnNonUriParam = new(
		"AGH0024",
		"[UriScheme] applied to non-Uri parameter",
		"'{0}' has [UriScheme] but its type is not Uri or Uri?; [UriScheme] only constrains Uri-typed parameters.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor TimeSpanRangeOnNonTimeSpanParam = new(
		"AGH0025",
		"[TimeSpanRange] applied to non-TimeSpan parameter",
		"'{0}' has [TimeSpanRange] but its type is not TimeSpan or TimeSpan?; [TimeSpanRange] only constrains TimeSpan-typed parameters.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor BoolFlagCollidesWithNullableNegation = new(
		"AGH0026",
		"Bool flag collides with nullable bool negation",
		"Parameter '{0}' maps to '--{1}', which duplicates the negation flag generated for a nullable bool on the same command. Rename one of the parameters.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor DuplicateCommandName = new(
		"AGH0027",
		"Duplicate command name in scope",
		"The command name '{0}' is registered more than once in the same scope. Only the first registration is used; rename one command or use [CommandName] to assign a unique name.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor ReadOnlySetInvalidElementType = new(
		"AGH0028",
		"Set element type is not supported",
		"IReadOnlySet<T>, ISet<T> and HashSet<T> only support value-type or enum element types; '{0}' is not allowed",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor MapAndRootAliasAmbiguousTarget = new(
		"AGH0029",
		"MapAndRootAlias<T> requires a [DefaultCommand] target",
		"MapAndRootAlias<{0}> exposes multiple commands but none is marked [DefaultCommand]. Annotate exactly one method with [DefaultCommand] to designate the root alias target.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor PathExistenceAttributesConflict = new(
		"AGH0030",
		"[Existing] and [NonExisting] conflict",
		"Parameter '{0}' cannot declare both [Existing] and [NonExisting].",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor GlobAttributeMisuse = new(
		"AGH0043",
		"Glob attribute incompatible with parameter type or other attributes",
		"'{0}': {1}",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor FilesystemPathAttributeTypeMismatch = new(
		"AGH0032",
		"Filesystem path attribute incompatible with parameter type",
		"'{0}': {1}",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor DuplicateShortOption = new(
		"AGH0033",
		"Duplicate short option letter",
		"The short option '-{0}' is used for more than one flag in the same parse scope: '--{1}' and '--{2}' ({3}).",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UnionFlagCollision = new(
		"AGH0036",
		"Union case flag name collision",
		"Union parameter '{0}': {1} is claimed more than once. Rename the case type or property, or the other flag, so every case name and case flag of the command is unique.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UnionCasePropTypeNotSupported = new(
		"AGH0037",
		"Union case property type not supported",
		"Union parameter '{0}': case property {1} cannot bind from the command line. Union case properties support bool, string, int, long, float, double, decimal and enums.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UnsupportedParameterType = new(
		"AGH0041",
		"Parameter type is not supported",
		"Parameter '{0}' has type '{1}', which cannot be bound from the command line. Use a supported scalar (string, bool, byte, char, int, long, float, double, decimal, Guid, DateTime, DateTimeOffset, TimeSpan, DateOnly, an enum, FileInfo, DirectoryInfo or Uri), a type that implements IParsable<T>, a collection of one, or add [ArgumentParser]. A union binds only as a parameter of its own that isn't nullable.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UnionCaseTypeNotSupported = new(
		"AGH0042",
		"Union case type not supported",
		"Union parameter '{0}': case type '{1}' is a framework type. Union cases are records or classes whose constructor parameters become flags, so a framework type such as FileInfo binds nothing. For a path that is a file or a directory, bind System.IO.FileSystemInfo.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor InvalidRangeBounds = new(
		"AGH0047",
		"[Range] bounds can't be checked",
		"[Range] on '{0}' can't be checked: {1}",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor EnvironmentOnlyNotSupported = new(
		"AGH0048",
		"[Env(Only = true)] can't bind this parameter",
		"[Env(Only = true)] can't bind '{0}': {1}",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor EnvironmentOnlyWithoutName = new(
		"AGH0049",
		"[Env(Only = true)] needs a variable name",
		"[Env(Only = true)] on '{0}' needs the name of an environment variable",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor NameNotConstant = new(
		"AGH0050",
		"Name not known at build time",
		"Nothing is registered: '{0}' must be a string literal or constant that isn't empty, because it is read at build time.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor NamespaceCallbackNotLambda = new(
		"AGH0051",
		"MapNamespace callback must be a lambda",
		"The callback of MapNamespace must be a lambda, because the generator reads the commands of the namespace from it.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor CommandAndNamespaceSameName = new(
		"AGH0052",
		"Command and namespace with the same name",
		"'{0}' is both a command and a namespace in the same scope. Rename one, or make the command the default of the namespace with MapRoot.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor UnusualName = new(
		"AGH0053",
		"Name is hard to type",
		"The name '{0}' {1}.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor FlagShowsHelp = new(
		"AGH0054",
		"Flag shows help",
		"'{0}' always shows help, so it never sets '{1}'. Give the flag another name.",
		"Argh",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	private sealed class DiagnosticAccumulator
	{
		private List<PendingDiagnostic>? _diagnostics;

		public void Add(DiagnosticDescriptor descriptor, Location location, params string[] args) =>
			(_diagnostics ??= new()).Add(
				new PendingDiagnostic(descriptor.Id, SourceSpanInfo.From(location), args.Length > 0 ? args[0] : "", args.Length > 1 ? args[1] : "")
			);

		public ImmutableArray<PendingDiagnostic> ToImmutable() =>
			_diagnostics is null ? ImmutableArray<PendingDiagnostic>.Empty : _diagnostics.ToImmutableArray();
	}

	private static readonly DiagnosticDescriptor DuplicateEnumValue = new(
		"AGH0055",
		"Enum members have the same command-line value",
		"Enum '{0}' has more than one member with the command-line value '{1}', which ignores case. Rename one, or give it another name with [EnumValue].",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	/// <summary>
	/// Receives the diagnostics found while the app model is built. The emit pass passes <see cref="None"/>: its input has
	/// no source positions, and the diagnostics output reports the same diagnostics with their locations.
	/// </summary>
	private readonly struct DiagnosticSink(Action<DiagnosticInfo>? report)
	{
		public static readonly DiagnosticSink None = new(null);

		public void ReportDiagnostic(DiagnosticInfo diagnostic) => report?.Invoke(diagnostic);
	}

	/// <summary>A <see cref="Diagnostic"/> as a value, so it can go through the pipeline and move with the code it is about.</summary>
	private readonly record struct DiagnosticInfo(DiagnosticDescriptor Descriptor, SourceSpanInfo Span, EquatableArray<string> Args)
	{
		public static DiagnosticInfo Create(DiagnosticDescriptor descriptor, Location location, params string[] args) =>
			new(descriptor, SourceSpanInfo.From(location), args.ToImmutableArray());

		/// <param name="analyzed">The compilation the diagnostic was found in.</param>
		/// <param name="current">The compilation to report it for. Its declarations and registrations are the same.</param>
		/// <param name="ct">Cancels the search.</param>
		public Diagnostic ToDiagnostic(Compilation analyzed, Compilation current, CancellationToken ct) =>
			Diagnostic.Create(Descriptor, Span.MoveTo(analyzed, current, ct).ToLocation(current), Args.Cast<object>().ToArray());
	}

	private static DiagnosticDescriptor GetDescriptorById(string id) => id switch
	{
		"AGH0044" => PowerShellFunctionNameInvalid,
		"AGH0002" => HandlerMustBeMethod,
		"AGH0003" => ArgumentOrder,
		"AGH0004" => CommandNamespaceOptionsMustExtendParent,
		"AGH0005" => CommandNamespaceOptionsRequiresParent,
		"AGH0006" => UseMiddlewareDelegateNotSupported,
		"AGH0007" => DuplicateCliNames,
		"AGH0008" => CollectionPositionalNotSupported,
		"AGH0009" => AsParametersEmptyType,
		"AGH0010" => DuplicateRootCommand,
		"AGH0011" => AddRootCommandOnlyAtAppRoot,
		"AGH0012" => AddNamespaceRootCommandOnlyInNamespace,
		"AGH0013" => ReservedCommandName,
		"AGH0014" => AddNamespaceRequiresExplicitDescriptionOrType,
		"AGH0015" => TextNotConstant,
		"AGH0016" => RedundantAddInsideAddNamespaceT,
		"AGH0017" => NamespaceSegmentUnresolved,
		"AGH0018" => NamespaceSegmentConflict,
		"AGH0019" => MultipleDefaultCommandAttributes,
		"AGH0020" => VacuousNamespace,
		"AGH0021" => CommandMustInjectOptions,
		"AGH0022" => NamespaceSegmentSanitizationCollision,
		"AGH0023" => UseCliDescriptionConflictsWithMapRoot,
		"AGH0024" => UriSchemeOnNonUriParam,
		"AGH0025" => TimeSpanRangeOnNonTimeSpanParam,
		"AGH0026" => BoolFlagCollidesWithNullableNegation,
		"AGH0027" => DuplicateCommandName,
		"AGH0028" => ReadOnlySetInvalidElementType,
		"AGH0029" => MapAndRootAliasAmbiguousTarget,
		"AGH0030" => PathExistenceAttributesConflict,
		"AGH0031" => VariadicMustBeLastPositional,
		"AGH0032" => FilesystemPathAttributeTypeMismatch,
		"AGH0033" => DuplicateShortOption,
		"AGH0034" => VariadicCollectionMustBeArray,
		"AGH0036" => UnionFlagCollision,
		"AGH0037" => UnionCasePropTypeNotSupported,
		"AGH0038" => AliasTargetNotFound,
		"AGH0039" => AliasCollision,
		"AGH0040" => AliasRewriteInvalid,
		"AGH0041" => UnsupportedParameterType,
		"AGH0042" => UnionCaseTypeNotSupported,
		"AGH0043" => GlobAttributeMisuse,
		"AGH0045" => ObsoleteApiInGeneratedCode,
		"AGH0046" => ObsoleteApiErrorInGeneratedCode,
		"AGH0047" => InvalidRangeBounds,
		"AGH0048" => EnvironmentOnlyNotSupported,
		"AGH0049" => EnvironmentOnlyWithoutName,
		"AGH0050" => NameNotConstant,
		"AGH0051" => NamespaceCallbackNotLambda,
		"AGH0052" => CommandAndNamespaceSameName,
		"AGH0053" => UnusualName,
		"AGH0054" => FlagShowsHelp,
		"AGH0055" => DuplicateEnumValue,
		_ => throw new ArgumentException($"Unknown diagnostic id: {id}")
	};

	/// <summary>
	/// Per-invocation semantic analysis, intended for the CreateSyntaxProvider Select step.
	/// Runs with a <see cref="SemanticModel"/> but produces a fully symbol-free <see cref="AnalyzedInvocation"/>
	/// so the pipeline boundary data is stable across unrelated edits.
	/// Diagnostics that cannot be reported here (no SourceProductionContext in Select step) are embedded
	/// in <see cref="AnalyzedInvocation.Diagnostics"/> of the returned record and reported later by FindDiagnostics.
	/// </summary>
}
