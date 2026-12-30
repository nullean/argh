using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	/// <summary>Names of the pipeline steps, so a test can check which ones an edit re-runs.</summary>
	internal static class TrackingNames
	{
		public const string AssemblyInfo = "Argh." + nameof(AssemblyInfo);
		public const string RegistrationFiles = "Argh." + nameof(RegistrationFiles);
		public const string AnalyzedInvocation = "Argh." + nameof(AnalyzedInvocation);
		public const string AnalyzedInvocations = "Argh." + nameof(AnalyzedInvocations);
		public const string Diagnostics = "Argh." + nameof(Diagnostics);
		public const string PositionFreeInvocations = "Argh." + nameof(PositionFreeInvocations);
		public const string Cli = "Argh." + nameof(Cli);
		public const string Commands = "Argh." + nameof(Commands);
		public const string BoundTypes = "Argh." + nameof(BoundTypes);
		public const string SharedFile = "Argh." + nameof(SharedFile);
	}

	/// <summary>
	/// The CLI that one run generates. It is built again whenever a registration or a handler changes and never equals the
	/// previous one, so the pipeline goes on with the parts it is split into, which do compare by content.
	/// </summary>
	private sealed class Cli
	{
		public Cli(AppEmitModel? app, bool isComplete, string assemblyName, string version, string schemaVersion, string warningPragma)
		{
			(App, IsComplete, AssemblyName, Version, SchemaVersion, WarningPragma) = (app, isComplete, assemblyName, version, schemaVersion, warningPragma);
			RootTypeName = GetArghGeneratedRootTypeName(assemblyName);
			if (app is null || !isComplete)
				return;

			var hintNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			DtoTargets = CollectDtoBindingTargets(app);
			BoundTypes = DtoTargets.Select(
				t => new BoundTypeInput(HintName("Dto_" + DtoMethodSuffix(t.TypeFq)), RootTypeName, WarningPragma, t)
			).ToImmutableArray();
			Commands = app
				.AllCommands
				.Select(
					command => new CommandInput(
						HintName(command.RunMethodName),
						RootTypeName,
						WarningPragma,
						AssemblyName,
						command,
						app.GlobalOptionsModel,
						GetNamespaceOptions(app, command.RoutePrefix).ToImmutableArray(),
						GetMiddleware(app, command.RoutePrefix),
						app.EnvironmentPrefix,
						TransformRemarksInnerXmlForHelp(command.RemarksInnerXml, command, app.AllCommands, AssemblyName)
					)
				)
				.ToImmutableArray();

			// Roslyn rejects hint names that differ only in case, so a clash gets a number.
			string HintName(string part)
			{
				var name = "ArghGenerated." + part;
				for (var i = 2; !hintNames.Add(name); i++)
					name = "ArghGenerated." + part + "." + i;
				return name + ".g.cs";
			}
		}

		/// <summary>Null without registrations.</summary>
		public AppEmitModel? App { get; }

		/// <summary>False when there are no commands or an error prevents generating them. An empty CLI is generated then.</summary>
		public bool IsComplete { get; }

		public string AssemblyName { get; }
		public string Version { get; }
		public string SchemaVersion { get; }
		public string RootTypeName { get; }
		public string WarningPragma { get; }
		public ImmutableArray<DtoBindingTarget> DtoTargets { get; } = ImmutableArray<DtoBindingTarget>.Empty;
		public ImmutableArray<CommandInput> Commands { get; } = ImmutableArray<CommandInput>.Empty;
		public ImmutableArray<BoundTypeInput> BoundTypes { get; } = ImmutableArray<BoundTypeInput>.Empty;
	}

	/// <summary>The middleware of the app and of the namespaces along a route, outermost first.</summary>
	private static ImmutableArray<MiddlewareRegistration> GetMiddleware(AppEmitModel app, ImmutableArray<string> routePrefix) =>
		[.. app.Root.Middleware, .. GetNamespaces(app, routePrefix).SelectMany(static n => n.Node.Middleware)];

	/// <summary>Everything the code of one command is generated from. Anything added here regenerates the command when it changes.</summary>
	private sealed record CommandInput(
		string HintName,
		string RootTypeName,
		string WarningPragma,
		string AssemblyName,
		CommandModel Command,
		OptionsTypeModel? GlobalOptions,
		/// <summary>The options of the namespaces along the command's route.</summary>
		EquatableArray<NamespaceOptions> NamespaceOptions,
		/// <summary>The middleware of the app and of the namespaces along the command's route, outermost first.</summary>
		EquatableArray<MiddlewareRegistration> Middleware,
		string? EnvironmentPrefix,
		/// <summary>The remarks with references to other commands resolved.</summary>
		string? HelpRemarksXml
	);

	/// <summary>The options type of the namespace at <paramref name="Path"/>.</summary>
	private readonly record struct NamespaceOptions(EquatableArray<string> Path, OptionsTypeModel Model);

	/// <summary>Everything the parser of an options or <c>[AsParameters]</c> type is generated from.</summary>
	private sealed record BoundTypeInput(string HintName, string RootTypeName, string WarningPragma, DtoBindingTarget Target);

	/// <summary>
	/// Rewrites the records so they no longer change when code moves: offsets become ranks within their file, which keeps
	/// the order of registrations and the nesting of <c>MapNamespace</c> bodies, and everything that is only used to locate
	/// a diagnostic is dropped.
	/// </summary>
	private static EquatableArray<AnalyzedInvocation> RemovePositions(ImmutableArray<AnalyzedInvocation> invocations)
	{
		if (invocations.IsDefaultOrEmpty)
			return EquatableArray<AnalyzedInvocation>.Empty;

		var ranks = new Dictionary<string, Dictionary<int, int>>(StringComparer.Ordinal);
		foreach (var file in invocations.GroupBy(static i => i.FilePath, StringComparer.Ordinal))
		{
			var offsets = new SortedSet<int>();
			foreach (var invocation in file)
			{
				offsets.Add(invocation.SpanStart);
				if (invocation is AIMapNamespace { LambdaBodyStart: >= 0, LambdaBodyEnd: >= 0 } ns)
				{
					offsets.Add(ns.LambdaBodyStart);
					offsets.Add(ns.LambdaBodyEnd);
				}
			}

			var fileRanks = new Dictionary<int, int>(offsets.Count);
			foreach (var offset in offsets)
				fileRanks.Add(offset, fileRanks.Count);
			ranks.Add(file.Key, fileRanks);
		}

		var result = ImmutableArray.CreateBuilder<AnalyzedInvocation>(invocations.Length);
		foreach (var invocation in invocations)
		{
			var fileRanks = ranks[invocation.FilePath];
			var positionFree = invocation switch
			{
				AIMapCommand map => map with { Commands = RemovePositions(map.Commands), TypeSnapshot = RemovePositions(map.TypeSnapshot) },
				AIMapRootCommand root => root with { Cmd = RemovePosition(root.Cmd) },
				AIMapAndRootAlias alias => alias with { TypeSnapshot = RemovePositions(alias.TypeSnapshot)! },
				AIMapNamespace ns =>
					ns with
					{
						LambdaBodyStart = fileRanks.TryGetValue(ns.LambdaBodyStart, out var start) ? start : -1,
						LambdaBodyEnd = fileRanks.TryGetValue(ns.LambdaBodyEnd, out var end) ? end : -1,
						EntryTypeSnapshot = RemovePositions(ns.EntryTypeSnapshot)
					},
				_ => invocation
			};
			result.Add(positionFree with
			{
				SpanStart = fileRanks[invocation.SpanStart],
				Span = SourceSpanInfo.None,
				Diagnostics = EquatableArray<PendingDiagnostic>.Empty,
				// only the ID to suppress ends up in the generated code
				SymbolUsages = invocation
					.SymbolUsages
					.Where(static u => u.GeneratedCodeSuppressionId is not null)
					.Select(static u => new SymbolUsage("", false, "", "", u.GeneratedCodeSuppressionId, SourceSpanInfo.None))
					.Distinct()
					.ToImmutableArray()
			});
		}

		return result.MoveToImmutable();
	}

	private static CommandModel RemovePosition(CommandModel command) => command with { HandlerSpanInfo = SourceSpanInfo.None };

	private static EquatableArray<CommandModel> RemovePositions(EquatableArray<CommandModel> commands) =>
		commands.IsDefaultOrEmpty ? commands : commands.Select(RemovePosition).ToImmutableArray();

	private static RegistryNodeSnapshot? RemovePositions(RegistryNodeSnapshot? node) =>
		node is null
			? null
			: node with
			{
				RootCommand = node.RootCommand is { } root ? RemovePosition(root) : null,
				Commands = RemovePositions(node.Commands),
				Children = node.Children.Select(static child => child with { Node = RemovePositions(child.Node)! }).ToImmutableArray(),
				AliasCommand = node.AliasCommand is { } alias ? RemovePosition(alias) : null
			};
}
