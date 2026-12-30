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
	}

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
				AIMapCommand map =>
					map with
					{
						Commands = RemovePositions(map.Commands),
						TypeSnapshot = RemovePositions(map.TypeSnapshot),
						EmbeddedDiagnostics = EquatableArray<PendingDiagnostic>.Empty
					},
				AIMapRootCommand root => root with { Cmd = RemovePosition(root.Cmd) },
				AIMapAndRootAlias alias =>
					alias with { TypeSnapshot = RemovePositions(alias.TypeSnapshot)!, EmbeddedDiagnostics = EquatableArray<PendingDiagnostic>.Empty },
				AIMapNamespace ns =>
					ns with
					{
						LambdaBodyStart = fileRanks.TryGetValue(ns.LambdaBodyStart, out var start) ? start : -1,
						LambdaBodyEnd = fileRanks.TryGetValue(ns.LambdaBodyEnd, out var end) ? end : -1,
						DiagnosticSpanInfo = SourceSpanInfo.None,
						EmbeddedDiagnostics = EquatableArray<PendingDiagnostic>.Empty,
						EntryTypeSnapshot = RemovePositions(ns.EntryTypeSnapshot)
					},
				_ => invocation
			};
			result.Add(positionFree with { SpanStart = fileRanks[invocation.SpanStart] });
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
