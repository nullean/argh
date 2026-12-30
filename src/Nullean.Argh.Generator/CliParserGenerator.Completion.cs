using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static void EmitRootCompleteBlock(CodeWriter w, AppEmitModel app)
	{
		using (w.If("CompletionProtocol.IsCompleteInvocation(args)"))
		{
			using (w.If("!CompletionProtocol.TryParseCompleteInvocation(args, out _, out var __words)"))
			{
				w.Line("Console.Error.WriteLine(\"Error: expected '__complete <bash|zsh|fish|powershell> -- [words...]'\");");
				w.Return("2");
			}

			var aliases = app.Aliases.Count > 0 ? ", static (words, start) => ApplyAliases(words, start, true)" : "";
			w.Line($"CommandCompletion.Write(__words, {CompletionScopeMethodName(ImmutableArray<string>.Empty)}(){aliases});");
			w.Return("0");
		}

		w.Line();
	}

	/// <summary>
	/// What <c>CommandCompletion</c> offers at the root and in each namespace. A command's own scope is in its file. They are
	/// methods, so nothing is built until <c>__complete</c> asks for it.
	/// </summary>
	private static void EmitCompletionForApp(CodeWriter w, AppEmitModel app)
	{
		EmitCompletionScope(w, app, app.Root, ImmutableArray<string>.Empty, app.GlobalOptionsModel);
		foreach ((var node, var path) in EnumerateCommandNamespaceNodesWithPath(app.Root, ImmutableArray<string>.Empty))
			EmitCompletionScope(w, app, node, path, node.CommandNamespaceOptionsModel);
	}

	private static string CompletionScopeMethodName(ImmutableArray<string> path) => "CompletionScope_" + CommandNamespacePathKey(path);

	private static string CompletionScopeMethodName(CommandModel cmd) => "CompletionScope_" + cmd.RunMethodName;

	private static void EmitCompletionScope(CodeWriter w, AppEmitModel app, RegistryNode node, ImmutableArray<string> path, OptionsTypeModel? options)
	{
		// The names of [Hidden] commands and namespaces are not suggested, as they are not in --help; what follows them is.
		static string Name(string name, string scope, bool hidden) => $"new CompletionName({Quote(name)}, {scope}{(hidden ? ", hidden: true" : "")})";

		var names = ShortcutNamesAt(app, path)
			.Select(static name => $"new CompletionName({Quote(name)})")
			.Concat(node.Children.Select(ch => Name(ch.Segment, CompletionScopeMethodName(AppendSegment(path, ch.Segment)), ch.IsHidden)))
			.Concat(node.Commands.Where(static c => !c.IsRootDefault).Select(static c => Name(c.CommandName, CompletionScopeMethodName(c), c.IsHidden)))
			.ToList();
		var args = new List<string> { CompletionFlagsExpression(OptionsMembers(options)), CodeWriter.NewArray("CompletionName", names) };
		if ((node.RootCommand ?? node.RootAlias) is { } defaultCommand)
			args.Add(CompletionScopeMethodName(defaultCommand));
		w.Arrow($"private static CompletionScope {CompletionScopeMethodName(path)}()", CodeWriter.New("CompletionScope", args));
		w.Line();
	}

	private static void EmitCommandCompletion(CodeWriter w, CommandModel cmd)
	{
		var args = new List<string> { CompletionFlagsExpression(ExpandUnionHelpRows(cmd.Parameters, cmd.Parameters)) };
		if (TakesPositional(cmd))
			args.Add("takesArguments: true");
		w.Arrow($"private static CompletionScope {CompletionScopeMethodName(cmd)}()", CodeWriter.New("CompletionScope", args));
		w.Line();
	}

	/// <summary>The flags declared by <paramref name="members"/>; a command's options in scope come from the scopes around it.</summary>
	private static string CompletionFlagsExpression(IEnumerable<ParameterModel> members) =>
		CodeWriter.NewArray(
			"CompletionFlag",
			members
				.Where(static p => p.Kind == ParameterKind.Flag)
				.Select(static p =>
				{
					var values = FixedValuesFor(p);
					return $"new CompletionFlag({InlineStringArray(ExpandFlagStrings(p))}, {BoolLiteral(p.Special == BoolSpecialKind.None)}" +
						(values.Count > 0 ? ", " + InlineStringArray(values) : "") + (p.IsHidden ? ", hidden: true)" : ")");
				})
				.ToList()
		);

	/// <summary>The fixed set of values a flag accepts, as the user types them; empty when any value may do.</summary>
	private static List<string> FixedValuesFor(ParameterModel p)
	{
		var values = new List<string>();
		if (p.ScalarKind == CliScalarKind.Union && !p.UnionCases.IsDefaultOrEmpty)
			values.AddRange(p.UnionCases.Select(static c => c.CliName));
		else if (p.ScalarKind == CliScalarKind.Enum && !p.EnumMemberNames.IsDefaultOrEmpty)
			values.AddRange(p.EnumMemberNames.Select((m, i) => ResolveEnumMemberCliName(p.EnumMemberCliNames, i, m)));
		else if (p.IsCollection)
			values.AddRange(ElementEnumValues(p));

		// On an enum, [AllowedValues] narrows the members.
		if (!p.Validations.IsDefaultOrEmpty && p.Validations.OfType<AllowedValuesConstraint>().FirstOrDefault() is { } allowed)
			return ConstantsAsTyped(p, allowed.Values.Where(static v => v != "null")).ToList();
		return values;
	}

	/// <summary>The values of the enum a collection holds, as the user types them; empty for any other collection.</summary>
	private static IEnumerable<string> ElementEnumValues(ParameterModel p) =>
		p.ElementScalarKind == CliScalarKind.Enum && !p.ElementEnumMemberNames.IsDefaultOrEmpty
			? p.ElementEnumMemberNames.Select((m, i) => ResolveEnumMemberCliName(p.ElementEnumMemberCliNames, i, m))
			: Enumerable.Empty<string>();

	private static IEnumerable<string> ExpandFlagStrings(ParameterModel p)
	{
		yield return "--" + p.CliLongName;
		foreach (var al in p.Aliases)
		{
			if (string.IsNullOrEmpty(al) || string.Equals(al, p.CliLongName, StringComparison.OrdinalIgnoreCase))
				continue;
			yield return al.StartsWith("-", StringComparison.Ordinal) ? al : "--" + al;
		}

		if (p.ShortOpt is char c)
			yield return "-" + c;
		if (p.Special == BoolSpecialKind.NullableBool)
			yield return "--no-" + p.CliLongName;
	}
}
