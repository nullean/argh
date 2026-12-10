using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	/// <summary>An alias or shortcut declared by an attribute on a command method. Single segment: a sibling; several: a path from the app root.</summary>
	private sealed record AliasSpec(ImmutableArray<string> Path, bool Visible, bool Notice);

	/// <summary><c>MapAlias</c> / <c>MapShortcut</c> call site; paths are absolute.</summary>
	private sealed record AIMapAlias(
		string FilePath,
		int SpanStart,
		ImmutableArray<string> From,
		ImmutableArray<string> To,
		bool Visible,
		bool Notice,
		string? RewriteFq = null,
		bool RewriteInvalid = false
	) : AnalyzedInvocation(FilePath, SpanStart);

	/// <summary>A resolved alias: invoking <see cref="From"/> runs the command or namespace at <see cref="To"/>.</summary>
	private sealed record AppAlias(
		ImmutableArray<string> From,
		ImmutableArray<string> To,
		bool Visible,
		bool Notice,
		bool TargetIsNamespace,
		string? RewriteFq = null
	);

	private static readonly DiagnosticDescriptor AliasRewriteInvalid = new(
		"AGH0040",
		"Alias rewrite must be a static method group",
		"The rewrite for alias '{0}' must be a method group of a static method with the signature string[] Rewrite(string[] args).",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor AliasTargetNotFound = new(
		"AGH0038",
		"Alias target not found",
		"'{0}' is registered as an alias or shortcut for '{1}', but no command or namespace has that path.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static readonly DiagnosticDescriptor AliasCollision = new(
		"AGH0039",
		"Alias collides with an existing path",
		"The alias or shortcut '{0}' is already a command, a namespace, passes through a command, or is registered twice.",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static ImmutableArray<string> SplitAliasPath(IEnumerable<string?> parts)
	{
		var b = ImmutableArray.CreateBuilder<string>();
		foreach (var part in parts)
		{
			if (part is null)
				continue;
			foreach (var seg in part.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries))
				b.Add(seg);
		}

		return b.ToImmutable();
	}

	private static ImmutableArray<string> ReadStringArrayArg(TypedConstant arg)
	{
		if (arg.Kind == TypedConstantKind.Array)
			return SplitAliasPath(arg.Values.Select(static v => v.Value as string));
		return arg.Value is string s ? SplitAliasPath(new[] { s }) : ImmutableArray<string>.Empty;
	}

	/// <summary>Reads <c>[Alias]</c>, <c>[Shortcut]</c> and the extra names of <c>[CommandName]</c> from a command method.</summary>
	private static ImmutableArray<AliasSpec> ReadAliasSpecs(IMethodSymbol method)
	{
		var b = ImmutableArray.CreateBuilder<AliasSpec>();
		foreach (var ad in method.GetAttributes())
		{
			if (ad.AttributeClass?.ContainingNamespace?.ToDisplayString() != "Nullean.Argh")
				continue;
			switch (ad.AttributeClass.Name)
			{
				case "AliasAttribute" when ad.ConstructorArguments.Length >= 1:
					{
						var path = ReadStringArrayArg(ad.ConstructorArguments[0]);
						var notice = true;
						foreach (var na in ad.NamedArguments)
						{
							if (na.Key == "Notice" && na.Value.Value is bool n)
								notice = n;
						}

						if (!path.IsDefaultOrEmpty)
							b.Add(new AliasSpec(path, false, notice));
						break;
					}
				case "ShortcutAttribute" when ad.ConstructorArguments.Length >= 1:
					{
						var path = ReadStringArrayArg(ad.ConstructorArguments[0]);
						if (!path.IsDefaultOrEmpty)
							b.Add(new AliasSpec(path, true, false));
						break;
					}
				case "CommandNameAttribute" when ad.ConstructorArguments.Length >= 2:
					{
						foreach (var extra in ad.ConstructorArguments[1].Values)
						{
							if (extra.Value is string s && !string.IsNullOrWhiteSpace(s))
								b.Add(new AliasSpec(SplitAliasPath(new[] { s }), true, false));
						}

						break;
					}
			}
		}

		return b.ToImmutable();
	}

	/// <summary>Analyzes a <c>MapAlias</c> / <c>MapShortcut</c> call; both paths must be string literals.</summary>
	private static AnalyzedInvocation? AnalyzeMapAliasInvocation(
		InvocationExpressionSyntax invocation,
		IMethodSymbol method,
		SemanticModel semanticModel,
		string filePath,
		int spanStart
	)
	{
		if (method.ContainingType?.Name != "ArghAliasExtensions" || method.ContainingType.ContainingNamespace?.ToDisplayString() != "Nullean.Argh")
			return null;
		var args = invocation.ArgumentList.Arguments;
		if (args.Count < 2)
			return null;
		var from = TryGetStringLiteral(args[0].Expression);
		var to = TryGetStringLiteral(args[1].Expression);
		if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
			return null;
		var visible = method.Name == "MapShortcut";
		var notice = !visible;
		string? rewriteFq = null;
		var rewriteInvalid = false;
		if (!visible)
		{
			for (var i = 2; i < args.Count; i++)
			{
				var expr = args[i].Expression;
				if (expr is LiteralExpressionSyntax { Token.Value: bool n })
				{
					notice = n;
					continue;
				}

				var info = semanticModel.GetSymbolInfo(expr);
				var target = info.Symbol as IMethodSymbol ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] as IMethodSymbol : null);
				if (
					target is { IsStatic: true, Parameters.Length: 1 } &&
					target.Parameters[0].Type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_String } &&
					target.ReturnType is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_String } && !target.IsGenericMethod
				)
					rewriteFq = target.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + target.Name;
				else
					rewriteInvalid = true;
			}
		}

		return new AIMapAlias(filePath, spanStart, SplitAliasPath(new[] { from }), SplitAliasPath(new[] { to }), visible, notice, rewriteFq, rewriteInvalid);
	}

	private static string AliasKey(IEnumerable<string> path) => string.Join(" ", path).ToLowerInvariant();

	/// <summary>Resolves attribute and call-site aliases against the registry tree into <see cref="AppEmitModel.Aliases"/>.</summary>
	private static void BuildAliases(SourceProductionContext context, AppEmitModel app, List<AnalyzedInvocation> sorted)
	{
		var commandPaths = new HashSet<string>();
		var namespacePaths = new HashSet<string>();
		var raw = new List<(ImmutableArray<string> From, ImmutableArray<string> To, bool Visible, bool Notice, Location Loc, string? Rewrite)>();

		void Walk(RegistryNode node, ImmutableArray<string> path)
		{
			foreach (var cmd in node.Commands)
			{
				var cmdPath = AppendSegment(path, cmd.CommandName);
				commandPaths.Add(AliasKey(cmdPath));
			}

			foreach (var ch in node.Children)
			{
				var childPath = AppendSegment(path, ch.Segment);
				namespacePaths.Add(AliasKey(childPath));
				Walk(ch.Node, childPath);
			}
		}

		Walk(app.Root, ImmutableArray<string>.Empty);

		void CollectSpecs(RegistryNode node, ImmutableArray<string> path)
		{
			foreach (var cmd in node.Commands)
			{
				if (cmd.AliasSpecs.IsDefaultOrEmpty)
					continue;
				var target = AppendSegment(path, cmd.CommandName);
				foreach (var spec in cmd.AliasSpecs)
				{
					var from = spec.Path.Length == 1 ? AppendSegment(path, spec.Path[0]) : spec.Path;
					raw.Add((from, target, spec.Visible, spec.Notice, cmd.HandlerSpanInfo.ToLocation(), null));
				}
			}

			foreach (var ch in node.Children)
				CollectSpecs(ch.Node, AppendSegment(path, ch.Segment));
		}

		CollectSpecs(app.Root, ImmutableArray<string>.Empty);

		foreach (var ai in sorted)
		{
			if (ai is not AIMapAlias m)
				continue;
			if (m.RewriteInvalid)
				context.ReportDiagnostic(Diagnostic.Create(AliasRewriteInvalid, Location.None, string.Join(" ", m.From)));
			else
				raw.Add((m.From, m.To, m.Visible, m.Notice, Location.None, m.RewriteFq));
		}

		var seen = new HashSet<string>();
		foreach (var (from, to, visible, notice, loc, rewrite) in raw)
		{
			var fromKey = AliasKey(from);
			var toKey = AliasKey(to);
			var isCmd = commandPaths.Contains(toKey);
			var isNs = namespacePaths.Contains(toKey);
			if (!isCmd && !isNs)
			{
				context.ReportDiagnostic(Diagnostic.Create(AliasTargetNotFound, loc, string.Join(" ", from), string.Join(" ", to)));
				continue;
			}

			var collides = commandPaths.Contains(fromKey) || namespacePaths.Contains(fromKey) || !seen.Add(fromKey);
			for (var i = 1; !collides && i < from.Length; i++)
			{
				if (commandPaths.Contains(AliasKey(from.Take(i))))
					collides = true;
			}

			if (collides)
			{
				context.ReportDiagnostic(Diagnostic.Create(AliasCollision, loc, string.Join(" ", from)));
				continue;
			}

			app.Aliases.Add(new AppAlias(from, to, visible, notice && !visible, isNs && !isCmd, rewrite));
		}
	}

	/// <summary>Visible shortcuts that sit directly under <paramref name="path"/>: <c>(Name, TargetIsNamespace, Summary)</c> help rows.</summary>
	private static List<(string Name, string Summary, bool IsNamespace)> ShortcutRowsAt(AppEmitModel app, ImmutableArray<string> path, bool qualified)
	{
		var rows = new List<(string, string, bool)>();
		foreach (var a in app.Aliases)
		{
			if (!a.Visible || a.From.Length != path.Length + 1)
				continue;
			var under = true;
			for (var i = 0; i < path.Length && under; i++)
				under = string.Equals(a.From[i], path[i], System.StringComparison.OrdinalIgnoreCase);
			if (!under)
				continue;
			var seg = a.From[a.From.Length - 1];
			rows.Add((qualified ? FormatQualifiedCliPath(path, seg) : seg, "Shortcut for '" + string.Join(" ", a.To) + "'.", a.TargetIsNamespace));
		}

		return rows;
	}

	/// <summary>Visible shortcut names under a scope, for completion candidates.</summary>
	private static IEnumerable<string> ShortcutNamesAt(AppEmitModel app, ImmutableArray<string> path) =>
		ShortcutRowsAt(app, path, qualified: false).Select(static r => r.Name);

	/// <summary>Emits <c>ApplyAliases</c>: rewrites a leading alias path in <c>args</c> to its target.</summary>
	private static void EmitApplyAliases(StringBuilder sb, AppEmitModel app, string entryAssemblyName)
	{
		sb.AppendLine("\t\tprivate static bool AliasAt(string[] args, int start, params string[] path)");
		sb.AppendLine("\t\t{");
		sb.AppendLine("\t\t\tif (args.Length - start < path.Length) return false;");
		sb.AppendLine("\t\t\tfor (var i = 0; i < path.Length; i++)");
		sb.AppendLine("\t\t\t\tif (!string.Equals(args[start + i], path[i], StringComparison.OrdinalIgnoreCase)) return false;");
		sb.AppendLine("\t\t\treturn true;");
		sb.AppendLine("\t\t}");
		sb.AppendLine();
		sb.AppendLine("\t\tprivate static string[] AliasSplice(string[] args, int start, int removed, params string[] replacement)");
		sb.AppendLine("\t\t{");
		sb.AppendLine("\t\t\tvar r = new string[args.Length - removed + replacement.Length];");
		sb.AppendLine("\t\t\tArray.Copy(args, 0, r, 0, start);");
		sb.AppendLine("\t\t\tArray.Copy(replacement, 0, r, start, replacement.Length);");
		sb.AppendLine("\t\t\tArray.Copy(args, start + removed, r, start + replacement.Length, args.Length - start - removed);");
		sb.AppendLine("\t\t\treturn r;");
		sb.AppendLine("\t\t}");
		sb.AppendLine();
		sb.AppendLine("\t\tprivate static string[] AliasRewrite(string[] args, int start, int removed, string[] newTail, params string[] replacement)");
		sb.AppendLine("\t\t{");
		sb.AppendLine("\t\t\tvar r = new string[start + replacement.Length + newTail.Length];");
		sb.AppendLine("\t\t\tArray.Copy(args, 0, r, 0, start);");
		sb.AppendLine("\t\t\tArray.Copy(replacement, 0, r, start, replacement.Length);");
		sb.AppendLine("\t\t\tArray.Copy(newTail, 0, r, start + replacement.Length, newTail.Length);");
		sb.AppendLine("\t\t\treturn r;");
		sb.AppendLine("\t\t}");
		sb.AppendLine();
		sb.AppendLine(
			"\t\t/// <summary>Rewrites an alias path at <paramref name=\"start\"/> to its target. <paramref name=\"visibleOnly\"/> (completion) skips hidden aliases and notices.</summary>"
		);
		sb.AppendLine("\t\tprivate static string[] ApplyAliases(string[] args, int start, bool visibleOnly)");
		sb.AppendLine("\t\t{");
		foreach (var a in app.Aliases.OrderByDescending(static a => a.From.Length).ThenBy(static a => string.Join(" ", a.From), System.StringComparer.Ordinal))
		{
			var from = string.Join(", ", a.From.Select(s => $"\"{Escape(s)}\""));
			var to = string.Join(", ", a.To.Select(s => $"\"{Escape(s)}\""));
			var guard = a.Visible ? "" : "!visibleOnly && ";
			sb.AppendLine($"\t\t\tif ({guard}AliasAt(args, start, {from}))");
			sb.AppendLine("\t\t\t{");
			if (a.Notice)
			{
				var msg =
					$"warning: '{entryAssemblyName} {string.Join(" ", a.From)}' is deprecated; use '{entryAssemblyName} {string.Join(" ", a.To)}' instead.";
				sb.AppendLine($"\t\t\t\tif (!visibleOnly) Console.Error.WriteLine(\"{Escape(msg)}\");");
			}

			if (a.RewriteFq is { } rewriteFq)
				sb.AppendLine($"\t\t\t\treturn AliasRewrite(args, start, {a.From.Length}, {rewriteFq}(TailFrom(args, start + {a.From.Length})), {to});");
			else
				sb.AppendLine($"\t\t\t\treturn AliasSplice(args, start, {a.From.Length}, {to});");
			sb.AppendLine("\t\t\t}");
		}

		sb.AppendLine("\t\t\treturn args;");
		sb.AppendLine("\t\t}");
		sb.AppendLine();
	}

	/// <summary>Merges real help rows with shortcut rows, ordered by name like the existing listings.</summary>
	private static List<(string Name, string Summary)> MergeListingRows(
		IEnumerable<(string Name, string Summary)> real,
		IEnumerable<(string Name, string Summary)> shortcuts
	) =>
		real
			.Concat(shortcuts)
			.OrderBy(static r => r.Name, System.StringComparer.OrdinalIgnoreCase)
			.ThenBy(static r => r.Name, System.StringComparer.Ordinal)
			.ToList();
}
