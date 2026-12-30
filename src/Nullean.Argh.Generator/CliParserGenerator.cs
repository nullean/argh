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

[Generator]
public sealed partial class CliParserGenerator : IIncrementalGenerator
{
	private const string ArghAppMetadataName = "Nullean.Argh.ArghApp";
	private const string IArghBuilderMetadataName = "Nullean.Argh.Builder.IArghBuilder";
	private const string ArghBuilderMetadataName = "Nullean.Argh.Builder.ArghBuilder";
	private const string IArghNamespaceBuilderMetadataName = "Nullean.Argh.Builder.IArghNamespaceBuilder";
	private const string ArghNamespaceBuilderMetadataName = "Nullean.Argh.Builder.ArghNamespaceBuilder";

	/// <summary>
	/// Same as <see cref="SymbolDisplayFormat.FullyQualifiedFormat"/>, plus NRT modifiers so emitted collection locals match nullable annotations (e.g. <c>IReadOnlySet&lt;int&gt;?</c> for unset optional collections).
	/// </summary>
	private static readonly SymbolDisplayFormat FullyQualifiedFormatWithNullableRefAnnotations = SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
		SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
	);

	// ── Pre-compiled Regex patterns ── compiled once, reused for every handler method analyzed
	private static readonly Regex SummaryXmlPattern = new(@"<summary>\s*([\s\S]*?)\s*</summary>", RegexOptions.Compiled);
	private static readonly Regex RemarksXmlPattern = new(@"<remarks>\s*([\s\S]*?)\s*</remarks>", RegexOptions.Compiled);
	private static readonly Regex DocTriviaStripPattern = new(@"^\s*///\s?", RegexOptions.Compiled | RegexOptions.Multiline);
	private static readonly Regex WhitespaceCollapsePattern = new(@"\s+", RegexOptions.Compiled);
	private static readonly Regex IdentifierSegmentPattern = new(@"^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);

	/// <summary>Whether a node looks like a call that registers something, going by syntax alone.</summary>
	private static bool IsRegistration(SyntaxNode node)
	{
		if (node is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation)
			return false;
		return IsTrackedArghInvocation(invocation, member, member.Name.Identifier.Text);
	}

	/// <summary>Syntax-only filter for Argh builder invocations; <c>Map</c> is narrowed to generic or two-arg forms.</summary>
	private static bool IsTrackedArghInvocation(InvocationExpressionSyntax inv, MemberAccessExpressionSyntax ma, string methodName)
	{
		switch (methodName)
		{
			case "UseCliDescription":
			case "UseSchemaVersion":
			case "UseEnvironmentPrefix":
			case "DocumentEnvironmentVariables":
			case "MapNamespace":
			case "MapAlias":
			case "MapShortcut":
			case "MapRoot":
			case "UseGlobalOptions":
			case "UseNamespaceOptions":
			case "UseMiddleware":
				return true;
			case "MapTransient":
			case "MapScoped":
			case "MapSingleton":
				return ma.Name is GenericNameSyntax gnl && gnl.TypeArgumentList.Arguments.Count > 0;
			case "Map":
				if (ma.Name is GenericNameSyntax gn && gn.TypeArgumentList.Arguments.Count > 0)
					return true;
				return inv.ArgumentList.Arguments.Count >= 2;
			case "MapAndRootAlias":
				return ma.Name is GenericNameSyntax gna && gna.TypeArgumentList.Arguments.Count > 0;
			default:
				return false;
		}
	}

	private static string GetEntryAssemblyMajorVersion(Compilation compilation) =>
		(compilation.Assembly.Identity.Version?.Major ?? 0).ToString(CultureInfo.InvariantCulture);

	/// <summary>
	/// Version string for <c>--version</c> and CLI schema: prefer
	/// <see cref="AssemblyInformationalVersionAttribute"/> (semantic / MinVer output), then assembly identity version.
	/// </summary>
	private static string GetEntryAssemblyDisplayVersion(Compilation compilation)
	{
		var informationalAttr = compilation.GetTypeByMetadataName("System.Reflection.AssemblyInformationalVersionAttribute");
		foreach (var attribute in compilation.Assembly.GetAttributes())
		{
			if (attribute.AttributeClass is not { } attributeClass)
				continue;
			if (
				informationalAttr is not null && !SymbolEqualityComparer.Default.Equals(attributeClass, informationalAttr) &&
				attributeClass.Name is not ("AssemblyInformationalVersionAttribute" or "AssemblyInformationalVersion")
			)
				continue;
			if (informationalAttr is null && attributeClass.Name is not ("AssemblyInformationalVersionAttribute" or "AssemblyInformationalVersion"))
				continue;
			if (
				attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is string informational &&
				!string.IsNullOrWhiteSpace(informational)
			)
				return informational;
		}

		return compilation.Assembly.Identity.Version?.ToString() ?? "0.0.0.0";
	}

	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		// ── Compilation ── the last one whose declarations differ. An edit in the body of a handler, or any other edit that
		// can't change the CLI, stops here: nothing below looks at a symbol, except to place the diagnostics.
		var declarations = context.CompilationProvider.WithComparer(new DeclarationComparer(IsRegistration));

		RegisterPolyfills(context, declarations);

		var assemblyInfo = declarations.Select(
			static (c, _) => (Name: c.Assembly.Identity.Name ?? "app", Ver: GetEntryAssemblyDisplayVersion(c), SchemaVer: GetEntryAssemblyMajorVersion(c))
		).WithTrackingName(TrackingNames.AssemblyInfo);

		// ── Files with registrations ── from syntax alone. A syntax provider that asked for symbols would bind every
		// registration again on every keystroke, because Roslyn runs it for each new compilation.
		var registrationFiles = context
			.SyntaxProvider
			.CreateSyntaxProvider(static (node, _) => IsRegistration(node), static (ctx, _) => ctx.Node.SyntaxTree.FilePath)
			.Collect()
			.Select(static (paths, _) => new EquatableArray<string>(paths.Distinct(StringComparer.Ordinal).ToImmutableArray()))
			.WithTrackingName(TrackingNames.RegistrationFiles);

		// ── Semantic analysis ── one symbol-free AnalyzedInvocation per registration.
		var analyzed = declarations
			.Combine(registrationFiles)
			.SelectMany(static (input, ct) => AnalyzeRegistrations(input.Left, input.Right, ct))
			.WithTrackingName(TrackingNames.AnalyzedInvocation)
			.Collect()
			.WithTrackingName(TrackingNames.AnalyzedInvocations);

		// ── Diagnostics ── their positions are those of the compilation that was analyzed, so each is moved to where its
		// code is now. Without diagnostics there is nothing to run.
		var diagnostics = analyzed.SelectMany(static (invocations, _) => FindDiagnostics(invocations)).WithTrackingName(TrackingNames.Diagnostics);
		context.RegisterSourceOutput(diagnostics.Combine(declarations).Combine(context.CompilationProvider), static (spc, input) =>
		{
			var ((diagnostic, analyzedCompilation), compilation) = input;
			spc.ReportDiagnostic(diagnostic.ToDiagnostic(analyzedCompilation, compilation, spc.CancellationToken));
		});

		// ── Source ── takes the same records without positions, so an edit that only moves handlers or registrations
		// regenerates nothing.
		var positionFree = analyzed.Select(static (invocations, _) => RemovePositions(invocations)).WithTrackingName(TrackingNames.PositionFreeInvocations);

		var cli = positionFree
			.Combine(assemblyInfo)
			.Select(static (input, _) => BuildCli(input.Left, input.Right.Name, input.Right.Ver, input.Right.SchemaVer))
			.WithTrackingName(TrackingNames.Cli);

		// Every command and every bound type is a value of its own from here on, and only those that differ from the previous
		// run are generated again.
		context.RegisterSourceOutput(
			cli.SelectMany(static (cli, _) => cli.Commands).WithTrackingName(TrackingNames.Commands),
			static (spc, command) => AddSource(spc, command.HintName, GenerateCommand(command))
		);
		context.RegisterSourceOutput(
			cli.SelectMany(static (cli, _) => cli.BoundTypes).WithTrackingName(TrackingNames.BoundTypes),
			static (spc, type) => AddSource(spc, type.HintName, GenerateBoundType(type))
		);

		// The rest is about all commands at once. It is compared as text, so the IDE keeps the parsed tree of a file that
		// comes out the same.
		RegisterSharedFile("ArghGenerated.g.cs", static cli => GenerateEntryPoint(cli));
		RegisterSharedFile("ArghGenerated.Completion.g.cs", static cli => GenerateCompletion(cli));
		RegisterSharedFile("ArghGenerated.Help.g.cs", static cli => GenerateHelp(cli));
		RegisterSharedFile("ArghGenerated.PowerShell.g.cs", static cli => GeneratePowerShellModule(cli));
		RegisterSharedFile("ArghGenerated.Schema.g.cs", static cli => GenerateSchema(cli));
		RegisterSharedFile("ArghTypeBindingExtensions.g.cs", static cli => GenerateDtoTypeExtensions(cli));
		RegisterSharedFile("ArghNamespaceSegmentInitializer.g.cs", static cli => GenerateNamespaceSegments(cli));

		// A generator that returns null leaves the file out.
		void RegisterSharedFile(string hintName, Func<Cli, string?> generate) =>
			context.RegisterSourceOutput(cli.Select((cli, _) => generate(cli)).WithTrackingName(TrackingNames.SharedFile), (spc, source) =>
			{
				if (source is not null)
					AddSource(spc, hintName, source);
			});

		static void AddSource(SourceProductionContext spc, string hintName, string source) => spc.AddSource(hintName, SourceText.From(source, Encoding.UTF8));
	}

	private static ImmutableArray<AnalyzedInvocation> AnalyzeRegistrations(Compilation compilation, EquatableArray<string> files, CancellationToken ct)
	{
		var paths = new HashSet<string>(files, StringComparer.Ordinal);
		var result = ImmutableArray.CreateBuilder<AnalyzedInvocation>();
		foreach (var tree in compilation.SyntaxTrees)
		{
			if (!paths.Contains(tree.FilePath))
				continue;
			var model = compilation.GetSemanticModel(tree);
			foreach (var node in tree.GetRoot(ct).DescendantNodes().Where(IsRegistration))
			{
				ct.ThrowIfCancellationRequested();
				var invocation = (InvocationExpressionSyntax)node;
				var receiver = model.GetTypeInfo(((MemberAccessExpressionSyntax)invocation.Expression).Expression, ct).Type;
				if (IsArghType(receiver) && AnalyzeInvocation(invocation, model, ct) is { } registration)
					result.Add(registration);
			}
		}

		return result.ToImmutable();
	}

	/// <summary>Whether a type is one of Argh's, or implements one of its interfaces.</summary>
	private static bool IsArghType(ITypeSymbol? type)
	{
		return type is not null && (IsArghNamespace(type) || (type is INamedTypeSymbol named && named.AllInterfaces.Any(IsArghNamespace)));

		static bool IsArghNamespace(ITypeSymbol t) => t.ContainingNamespace?.ToDisplayString().StartsWith("Nullean.Argh", StringComparison.Ordinal) == true;
	}

	private static ImmutableArray<DiagnosticInfo> FindDiagnostics(ImmutableArray<AnalyzedInvocation> invocations)
	{
		if (invocations.IsDefaultOrEmpty)
			return ImmutableArray<DiagnosticInfo>.Empty;
		var found = ImmutableArray.CreateBuilder<DiagnosticInfo>();
		foreach (var invocation in invocations)
		{
			found.AddRange(invocation.SymbolUsages.Select(ToDiagnosticInfo));
			found.AddRange(
				invocation.Diagnostics.Select(static d => new DiagnosticInfo(GetDescriptorById(d.DescriptorId), d.Span, ImmutableArray.Create(d.Arg0, d.Arg1)))
			);
		}
		TryBuildAppEmitModel(new DiagnosticSink(found.Add), invocations, out _);
		return found.ToImmutable();
	}

	private static Cli BuildCli(ImmutableArray<AnalyzedInvocation> analyzed, string entryAsmName, string entryAsmVersion, string entrySchemaVersion)
	{
		AppEmitModel? app = null;
		var built = !analyzed.IsDefaultOrEmpty && TryBuildAppEmitModel(DiagnosticSink.None, analyzed, out app);
		return new Cli(app, built, entryAsmName, entryAsmVersion, entrySchemaVersion, GeneratedCodeSuppressionPragma(analyzed));
	}

	/// <summary>Legacy Execute — kept for reference / fallback; not wired into the pipeline.</summary>
	private static ITypeSymbol? GetReceiverType(SemanticModel model, InvocationExpressionSyntax invocation)
	{
		if (invocation.Expression is not MemberAccessExpressionSyntax member)
			return null;

		return model.GetTypeInfo(member.Expression).Type;
	}

	private static bool IsArghRegistrationReceiver(
		ITypeSymbol receiver,
		INamedTypeSymbol arghApp,
		INamedTypeSymbol? iArghBuilder,
		INamedTypeSymbol? arghBuilderType,
		INamedTypeSymbol? iArghNamespaceBuilder,
		INamedTypeSymbol? arghNamespaceBuilderType
	)
	{
		if (SymbolEqualityComparer.Default.Equals(receiver, arghApp))
			return true;

		if (iArghBuilder is not null && SymbolEqualityComparer.Default.Equals(receiver, iArghBuilder))
			return true;

		if (arghBuilderType is not null && SymbolEqualityComparer.Default.Equals(receiver, arghBuilderType))
			return true;

		if (iArghNamespaceBuilder is not null && SymbolEqualityComparer.Default.Equals(receiver, iArghNamespaceBuilder))
			return true;

		if (arghNamespaceBuilderType is not null && SymbolEqualityComparer.Default.Equals(receiver, arghNamespaceBuilderType))
			return true;

		if (receiver is INamedTypeSymbol named)
		{
			if (iArghBuilder is not null)
			{
				foreach (var iface in named.AllInterfaces)
				{
					if (SymbolEqualityComparer.Default.Equals(iface, iArghBuilder))
						return true;
				}
			}

			if (iArghNamespaceBuilder is not null)
			{
				foreach (var iface in named.AllInterfaces)
				{
					if (SymbolEqualityComparer.Default.Equals(iface, iArghNamespaceBuilder))
						return true;
				}
			}
		}

		return false;
	}
}
