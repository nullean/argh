using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static void EmitRootCompleteBlock(CodeWriter w)
	{
		using (w.If("CompletionProtocol.IsCompleteInvocation(args)"))
		{
			using (w.If("!CompletionProtocol.TryParseCompleteInvocation(args, out var __shell, out var __words)"))
			{
				w.Line("Console.Error.WriteLine(\"Error: expected '__complete <bash|zsh|fish|powershell> -- [words...]'\");");
				w.Return("2");
			}

			w.Line("Complete(__shell, __words);");
			w.Return("0");
		}

		w.Line();
	}

	private static void EmitCompletionForApp(CodeWriter w, AppEmitModel app)
	{
		EmitCompletionHierarchical(w, app);
	}

	private static void EmitCompletionHierarchical(CodeWriter w, AppEmitModel app)
	{
		var globalMembers = app.GlobalOptionsModel is { FlattenedMembers.Length: > 0 }
			? app.GlobalOptionsModel.FlattenedMembers.AsImmutableArray()
			: ImmutableArray<ParameterModel>.Empty;

		w.Line("private static readonly string[] __c_meta_root = new string[] { \"--help\", \"-h\", \"--version\" };");
		EmitCompletionStringArray(w, "__c_flags_global", CollectCompletionFlagStrings(globalMembers).ToList());
		EmitNextSegmentsArray(w, "__c_next_Root", app.Root, ShortcutNamesAt(app, ImmutableArray<string>.Empty));

		foreach ((var node, var path) in EnumerateCommandNamespaceNodesWithPath(app.Root, ImmutableArray<string>.Empty))
		{
			var key = CommandNamespacePathKey(path);
			EmitNextSegmentsArray(w, $"__c_next_{key}", node, ShortcutNamesAt(app, path));
			var mergedNs = MergeCompletionFlags(globalMembers, OptionsParserAt(app, path)?.Members ?? ImmutableArray<ParameterModel>.Empty);
			mergedNs.AddRange(s_helpFlags);
			mergedNs.Sort(StringComparer.OrdinalIgnoreCase);
			EmitCompletionStringArray(w, $"__c_flags_ns_{key}", mergedNs);
		}

		EmitCompleteHierarchicalBody(w, app, globalMembers);
		EmitTryWriteFlagValues(w, app, globalMembers);
	}

	private static readonly string[] s_helpFlags = { "--help", "-h" };

	private static string CommandFlagValuesName(CommandModel cmd) => "__c_values_cmd_" + cmd.RunMethodName;

	/// <summary>Whether <see cref="EmitFlagValuesTable"/> writes a table. A hidden flag isn't suggested, but once typed its values complete like any other.</summary>
	private static bool HasFlagValues(IEnumerable<ParameterModel> members) => members.Any(static p => FixedValuesFor(p).Count > 0);

	/// <summary>A <c>FlagChoices</c> table of the flags with a fixed set of values, or nothing when there are none.</summary>
	private static void EmitFlagValuesTable(CodeWriter w, string name, IReadOnlyCollection<ParameterModel> members)
	{
		var rows = members
			.Select(static p => (Flag: p, Values: FixedValuesFor(p)))
			.Where(static r => r.Values.Count > 0)
			.Select(static r => $"new FlagChoices({InlineStringArray(ExpandFlagStrings(r.Flag))}, {InlineStringArray(r.Values)})")
			.ToList();
		if (rows.Count > 0)
			w.Line($"private static readonly FlagChoices[] {name} = {CodeWriter.NewArray("FlagChoices", rows)};");
	}

	/// <summary>
	/// Emits the tables of the global and namespace options, and <c>TryWriteFlagValues</c>, which hands a scope's tables to
	/// <c>FlagValueCompletion</c>. A command's own table is in its file.
	/// </summary>
	private static void EmitTryWriteFlagValues(CodeWriter w, AppEmitModel app, ImmutableArray<ParameterModel> globalMembers)
	{
		var scopes = new List<(string Scope, List<string> Tables)>();
		var namespaceTables = new Dictionary<string, string>(StringComparer.Ordinal);

		// Innermost scope first, so its flag wins over an outer one spelled the same.
		IEnumerable<string> TablesAt(ImmutableArray<string> path) =>
			Enumerable
				.Range(0, path.Length)
				.Select(i => CommandNamespacePathKey(path.Take(path.Length - i).ToImmutableArray()))
				.Where(namespaceTables.ContainsKey)
				.Select(key => namespaceTables[key]);

		var global = new List<string>();
		if (HasFlagValues(globalMembers))
			global.Add("__c_values_global");
		EmitFlagValuesTable(w, "__c_values_global", globalMembers);
		scopes.Add(("Root", global));

		foreach ((var node, var path) in EnumerateCommandNamespaceNodesWithPath(app.Root, ImmutableArray<string>.Empty))
		{
			var key = CommandNamespacePathKey(path);
			if (NamespaceOptionMembers(node) is var members && HasFlagValues(members))
			{
				EmitFlagValuesTable(w, $"__c_values_ns_{key}", members);
				namespaceTables[key] = $"__c_values_ns_{key}";
			}

			scopes.Add((key, TablesAt(path).Concat(global).ToList()));
		}

		foreach (var cmd in app.AllCommands.Where(static c => !c.IsRootDefault))
		{
			var tables = new List<string>();
			if (HasFlagValues(ExpandUnionHelpRows(cmd.Parameters, cmd.Parameters)))
				tables.Add(CommandFlagValuesName(cmd));
			scopes.Add(("cmd:" + cmd.RunMethodName, tables.Concat(TablesAt(cmd.RoutePrefix)).Concat(global).ToList()));
		}

		using (w.Block("private static bool TryWriteFlagValues(string scope, string[] committed, string partial)"))
		{
			using (w.Switch("scope"))
			{
				foreach (var (scope, tables) in scopes.Where(static s => s.Tables.Count > 0))
					w.Line($"case {Quote(scope)}: return FlagValueCompletion.TryWrite(committed, partial, {string.Join(", ", tables)});");
				w.Line("default: return false;");
			}
		}

		w.Line();
	}

	/// <summary>The fixed set of values a flag accepts, as the user types them; empty when any value may do.</summary>
	private static List<string> FixedValuesFor(ParameterModel p)
	{
		var values = new List<string>();
		if (p.Kind != ParameterKind.Flag && p.Kind != ParameterKind.OptionsInjected)
			return values;

		if (p.ScalarKind == CliScalarKind.Union && !p.UnionCases.IsDefaultOrEmpty)
			values.AddRange(p.UnionCases.Select(static c => c.CliName));
		else if (p.ScalarKind == CliScalarKind.Enum && !p.EnumMemberNames.IsDefaultOrEmpty)
			values.AddRange(p.EnumMemberNames.Select((m, i) => ResolveEnumMemberCliName(p.EnumMemberCliNames, i, m)));
		else if (p.IsCollection && p.ElementScalarKind == CliScalarKind.Enum && !p.ElementEnumMemberNames.IsDefaultOrEmpty)
			values.AddRange(p.ElementEnumMemberNames.Select((m, i) => ResolveEnumMemberCliName(p.ElementEnumMemberCliNames, i, m)));

		// On an enum, [AllowedValues] narrows the members.
		if (!p.Validations.IsDefaultOrEmpty && p.Validations.OfType<AllowedValuesConstraint>().FirstOrDefault() is { } allowed)
			return ConstantsAsTyped(p, allowed.Values.Where(static v => v != "null")).ToList();
		return values;
	}

	private static void EmitCommandCompletion(CodeWriter w, CommandInput input)
	{
		var cmd = input.Command;
		var flags = new List<string>(s_helpFlags);
		foreach (var (_, _, _, _, flat, _) in BuildOptionsInjectionChain(input.GlobalOptions, input.NamespaceOptions))
			flags.AddRange(CollectCompletionFlagStrings(flat));
		flags.AddRange(CollectCompletionFlagStrings(cmd.Parameters));
		foreach (var p in cmd.Parameters.Where(static p => p.ScalarKind == CliScalarKind.Union))
		{
			var caseRows = new List<ParameterModel>();
			AddUnionCasePropRows(caseRows, p);
			flags.AddRange(CollectCompletionFlagStrings(caseRows.ToImmutableArray()));
		}

		var distinct = flags.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.Ordinal).ToList();
		EmitCompletionStringArray(w, $"__c_flags_cmd_{cmd.RunMethodName}", distinct);
		EmitFlagValuesTable(w, CommandFlagValuesName(cmd), ExpandUnionHelpRows(cmd.Parameters, cmd.Parameters).ToList());
		EmitOptionsConsumeForComplete(w, $"ConsumeForComplete_Command_{cmd.RunMethodName}", cmd.Parameters);
	}

	/// <summary>A namespace's flattened options members, or none.</summary>
	private static ImmutableArray<ParameterModel> NamespaceOptionMembers(RegistryNode node) =>
		node.CommandNamespaceOptionsModel is { FlattenedMembers.Length: > 0 }
			? node.CommandNamespaceOptionsModel.FlattenedMembers
			: ImmutableArray<ParameterModel>.Empty;

	private static void EmitCompleteHierarchicalBody(CodeWriter w, AppEmitModel app, ImmutableArray<ParameterModel> globalMembers)
	{
		using (w.Block("private static void Complete(CompletionShell shell, ReadOnlySpan<string> words)"))
		{
			w.Line("_ = shell;");
			using (w.If("words.Length == 0"))
			{
				w.Line("CompletionWriter.WriteFiltered(__c_next_Root, \"\");");
				w.Line("return;");
			}

			// Not words[..^1] and words[^1]: netstandard2.0 has no System.Index or System.Range.
			w.Line("var committed = words.Length > 1 ? words.Slice(0, words.Length - 1).ToArray() : Array.Empty<string>();");
			w.Line("var partial = words[words.Length - 1];");
			w.Line("var pos = 0;");
			if (globalMembers.Length > 0)
				w.Line("pos = ConsumeForComplete_Global(committed, pos, committed.Length);");

			using (w.If("pos == committed.Length"))
			{
				w.If("TryWriteFlagValues(\"Root\", committed, partial)", "return;");
				w.If("partial.Length > 0 && partial[0] == '-'", "CompletionWriter.WriteFiltered(MergeSpans(__c_flags_global, __c_meta_root), partial);");
				w.Else("CompletionWriter.WriteFiltered(__c_next_Root, partial);");
				w.Line("return;");
			}

			if (app.Aliases.Count > 0)
				w.Line("committed = ApplyAliases(committed, pos, true);");
			w.Line("var current = \"Root\";");
			using (w.While("pos < committed.Length"))
			{
				w.Line("var tok = committed[pos];");
				using (w.If("tok.Length > 0 && tok[0] == '-'"))
				{
					w.Line("TryWriteFlagValues(current, committed, partial);");
					w.Line("return;");
				}

				using (w.If("TryDescendNamespace(ref current, tok)"))
				{
					w.Line("pos++;");
					w.Line("pos = ConsumeForNamespace(current, committed, pos, committed.Length);");
					using (w.If("pos == committed.Length"))
					{
						w.If("!TryWriteFlagValues(current, committed, partial)", "WriteAtNamespace(current, partial);");
						w.Line("return;");
					}

					w.Line("continue;");
				}

				using (w.If("TryMatchCommand(current, tok, out var runName)"))
				{
					w.If("TryWriteFlagValues(\"cmd:\" + runName, committed, partial)", "return;");
					w.Line("pos++;");
					w.Line("pos = ConsumeCommandTail(runName, committed, pos, committed.Length);");
					w.If("partial.Length > 0 && partial[0] == '-'", "CompletionWriter.WriteFiltered(FlagsForCommand(runName), partial);");
					w.Line("return;");
				}

				w.Line("return;");
			}
		}

		w.Line();

		EmitConsumeForCompleteGlobal(w, globalMembers);
		EmitMergeSpansHelper(w);
		EmitFlagsForCommandSwitch(w, app);
		EmitConsumeCommandTailSwitch(w, app);
		EmitNamespaceConsumeAndDescend(w, app);
		EmitTryDescendNamespace(w, app);
		EmitTryMatchCommandMethod(w, app);
		EmitWriteAtNamespace(w, app);
	}

	private static void EmitMergeSpansHelper(CodeWriter w)
	{
		using (w.Block("private static ReadOnlySpan<string> MergeSpans(ReadOnlySpan<string> a, ReadOnlySpan<string> b)"))
		{
			w.Line("if (a.Length == 0) return b;");
			w.Line("if (b.Length == 0) return a;");
			w.Line("var r = new string[a.Length + b.Length];");
			w.Line("a.CopyTo(r.AsSpan(0, a.Length));");
			w.Line("b.CopyTo(r.AsSpan(a.Length));");
			w.Return("r");
		}

		w.Line();
	}

	/// <summary>A method that switches over command run-method names, one <c>case "Run…": return …;</c> line per command.</summary>
	private static void EmitRunMethodSwitch(CodeWriter w, string signature, AppEmitModel app, Func<CommandModel, string> result, string defaultResult)
	{
		using (w.Block(signature))
		{
			using (w.Switch("runMethodName"))
			{
				foreach (var cmd in app.AllCommands.Where(c => !c.IsRootDefault))
					w.Line($"case {Quote(cmd.RunMethodName)}: return {result(cmd)};");

				w.Line($"default: return {defaultResult};");
			}
		}

		w.Line();
	}

	private static void EmitFlagsForCommandSwitch(CodeWriter w, AppEmitModel app) =>
		EmitRunMethodSwitch(
			w,
			"private static ReadOnlySpan<string> FlagsForCommand(string runMethodName)",
			app,
			static cmd => $"__c_flags_cmd_{cmd.RunMethodName}",
			"default"
		);

	private static void EmitConsumeCommandTailSwitch(CodeWriter w, AppEmitModel app) =>
		EmitRunMethodSwitch(
			w,
			"private static int ConsumeCommandTail(string runMethodName, string[] committed, int pos, int end)",
			app,
			static cmd => $"ConsumeForComplete_Command_{cmd.RunMethodName}(committed, pos, end)",
			"pos"
		);

	private static void EmitWriteAtNamespace(CodeWriter w, AppEmitModel app)
	{
		var keys = EnumerateCommandNamespaceNodesWithPath(app.Root, ImmutableArray<string>.Empty).Select(static n => CommandNamespacePathKey(n.path)).ToList();

		// One case per namespace, writing the completions in that namespace's table.
		void WriteForNamespace(string rootTable, string tablePrefix)
		{
			using (w.Switch("current"))
			{
				using (w.Case("\"Root\""))
				{
					w.Line($"CompletionWriter.WriteFiltered({rootTable}, partial);");
					w.Line("break;");
				}

				foreach (var key in keys)
				{
					using (w.Case(Quote(key)))
					{
						w.Line($"CompletionWriter.WriteFiltered({tablePrefix}{key}, partial);");
						w.Line("break;");
					}
				}

				w.Case("default", "break;");
			}
		}

		using (w.Block("private static void WriteAtNamespace(string current, string partial)"))
		{
			using (w.If("partial.Length > 0 && partial[0] == '-'"))
				WriteForNamespace("MergeSpans(__c_flags_global, __c_meta_root)", "__c_flags_ns_");
			using (w.Else())
				WriteForNamespace("__c_next_Root", "__c_next_");
		}

		w.Line();
	}

	/// <summary>
	/// A <c>switch (current)</c> over namespace keys: per namespace, one single-line <c>if</c> per child that matches
	/// <c>tok</c>, then <c>return false;</c>. Namespaces with no children are left to <c>default</c>.
	/// </summary>
	private static void EmitNamespaceTokenSwitch(CodeWriter w, AppEmitModel app, Func<RegistryNode, ImmutableArray<string>, IEnumerable<string>> matches)
	{
		using (w.Switch("current"))
		{
			var namespaces = new List<(string Key, List<string> Matches)> { ("Root", matches(app.Root, ImmutableArray<string>.Empty).ToList()), };
			foreach ((var node, var path) in EnumerateCommandNamespaceNodesWithPath(app.Root, ImmutableArray<string>.Empty))
			{
				var lines = matches(node, path).ToList();
				if (lines.Count > 0)
					namespaces.Add((CommandNamespacePathKey(path), lines));
			}

			foreach ((var key, var lines) in namespaces)
			{
				using (w.Case(Quote(key)))
				{
					w.Lines(lines);
					w.Return("false");
				}
			}

			w.Case("default", "return false;");
		}
	}

	private static void EmitTryDescendNamespace(CodeWriter w, AppEmitModel app)
	{
		using (w.Block("private static bool TryDescendNamespace(ref string current, string tok)"))
		{
			EmitNamespaceTokenSwitch(
				w,
				app,
				static (node, path) => node.Children.Select(
					ch =>
						$"if (string.Equals(tok, {Quote(ch.Segment)}, StringComparison.OrdinalIgnoreCase)) {{ current = {Quote(CommandNamespacePathKey(AppendSegment(path, ch.Segment)))}; return true; }}"
				)
			);
		}

		w.Line();
	}

	private static void EmitTryMatchCommandMethod(CodeWriter w, AppEmitModel app)
	{
		using (w.Block("private static bool TryMatchCommand(string current, string tok, out string runMethodName)"))
		{
			w.Line("runMethodName = \"\";");
			EmitNamespaceTokenSwitch(
				w,
				app,
				(node, path) => (path.IsDefaultOrEmpty
					? app.AllCommands.Where(static c => !c.IsRootDefault && c.RoutePrefix.IsDefaultOrEmpty)
					: node.Commands).Select(
					cmd =>
						$"if (string.Equals(tok, {Quote(cmd.CommandName)}, StringComparison.OrdinalIgnoreCase)) {{ runMethodName = {Quote(cmd.RunMethodName)}; return true; }}"
				)
			);
		}

		w.Line();
	}

	private static void EmitNamespaceConsumeAndDescend(CodeWriter w, AppEmitModel app)
	{
		var namespaces = new List<(string Key, ImmutableArray<ParameterModel> Members, string Method)>();
		foreach ((var node, var path) in EnumerateCommandNamespaceNodesWithPath(app.Root, ImmutableArray<string>.Empty))
		{
			// Without options of its own, a namespace takes those of the enclosing scope: its parent is already in the list.
			var key = CommandNamespacePathKey(path);
			var members = NamespaceOptionMembers(node);
			var parentKey = CommandNamespacePathKey(path.RemoveAt(path.Length - 1));
			var enclosing = path.Length == 1 ? "ConsumeForComplete_Global" : namespaces.First(n => n.Key == parentKey).Method;
			namespaces.Add((key, members, members.IsEmpty ? enclosing : $"ConsumeForComplete_Namespace_{key}"));
		}

		using (w.Block("private static int ConsumeForNamespace(string current, string[] committed, int pos, int end)"))
		{
			using (w.Switch("current"))
			{
				w.Case("\"Root\"", "return pos;");
				foreach (var (key, _, method) in namespaces)
					w.Case(Quote(key), $"return {method}(committed, pos, end);");
				w.Case("default", "return pos;");
			}
		}

		w.Line();
		foreach (var (_, members, method) in namespaces)
		{
			if (!members.IsEmpty)
				EmitOptionsConsumeForComplete(w, method, members);
		}
	}

	private static void EmitConsumeForCompleteGlobal(CodeWriter w, ImmutableArray<ParameterModel> globalMembers)
	{
		if (globalMembers.IsEmpty)
		{
			w.Line("private static int ConsumeForComplete_Global(string[] committed, int pos, int end) => pos;");
			w.Line();
			return;
		}

		EmitOptionsConsumeForComplete(w, "ConsumeForComplete_Global", globalMembers);
	}

	private static void EmitOptionsConsumeForComplete(CodeWriter w, string methodName, ImmutableArray<ParameterModel> members)
	{
		var syn = SyntheticOptionsCommand(members, methodName);
		using (w.Block($"private static int {methodName}(string[] args, int pos, int end)"))
		{
			w.Line("var flags = new System.Collections.Generic.Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);");
			w.Line("var idx = new int[] { pos };");
			EmitBoolSwitchNames(w, syn);
			EmitCanonFlagNameMethod(w, syn);
			EmitShortFlagMethods(w, syn, multiFlagsAvailable: false);
			EmitAllowedFlagPredicate(w, members);
			using (w.While("idx[0] < end && idx[0] < args.Length && args[idx[0]].Length > 0 && args[idx[0]][0] == '-'"))
			{
				w.If("args[idx[0]] == \"--help\" || args[idx[0]] == \"-h\" || args[idx[0]] == \"--version\"", "break;");
				w.Line("var a = args[idx[0]];");
				using (w.If("a.StartsWith(\"--\", StringComparison.Ordinal)"))
				{
					w.Line("var eq = a.IndexOf('=');");
					using (w.If("eq >= 0"))
					{
						w.Line("var flagName = CanonFlagName(a.Substring(2, eq - 2));");
						w.If("!IsAllowedFlag(flagName)", "break;");
						w.Line("idx[0]++;");
					}

					using (w.Else())
					{
						w.Line("var flagName = CanonFlagName(a.Substring(2));");
						w.If("!IsAllowedFlag(flagName)", "break;");
						using (w.If("IsBoolSwitchName(flagName)"))
							w.Line("idx[0]++;");
						using (w.Else())
						{
							w.If("idx[0] + 1 >= end || idx[0] + 1 >= args.Length", "break;");
							w.Line("idx[0] += 2;");
						}
					}

					w.Line("continue;");
				}

				using (w.If("a.Length >= 2 && a[0] == '-' && a[1] != '-'"))
				{
					w.Line("var eqs = a.IndexOf('=');");
					using (w.If("eqs >= 0"))
					{
						w.Line("var shortKey = a.Substring(1, eqs - 1);");
						w.If("shortKey.Length != 1", "break;");
						w.If("!TryApplyShortFlag(shortKey[0], a.Substring(eqs + 1))", "break;");
						w.Line("idx[0]++;");
						w.Line("continue;");
					}

					using (w.If("a.Length == 2"))
					{
						w.Line("var sc = a[1];");
						using (w.If("IsShortBoolChar(sc)"))
						{
							w.If("!TryApplyShortFlag(sc, \"true\")", "break;");
							w.Line("idx[0]++;");
							w.Line("continue;");
						}

						w.If("idx[0] + 1 >= end || idx[0] + 1 >= args.Length", "break;");
						w.If("!TryApplyShortFlag(sc, args[idx[0] + 1])", "break;");
						w.Line("idx[0] += 2;");
						w.Line("continue;");
					}

					w.Line("break;");
				}

				w.Line("break;");
			}

			w.Return("idx[0]");
		}

		w.Line();
	}

	private static void EmitCompletionStringArray(CodeWriter w, string name, List<string> values)
	{
		using (w.Block($"private static readonly string[] {name} = new string[]", ";"))
			w.CommaSeparatedLines(values.Select(Quote).ToList());
	}

	private static void EmitNextSegmentsArray(CodeWriter w, string name, RegistryNode node, IEnumerable<string> shortcutNames)
	{
		var names = new List<string>();
		names.AddRange(shortcutNames);
		// [Hidden] commands and namespaces are not suggested, as they are not in --help; they still run.
		foreach (var ch in node.Children.Where(static c => !c.IsHidden))
			names.Add(ch.Segment);
		foreach (var cmd in node.Commands.Where(c => !c.IsRootDefault && !c.IsHidden))
			names.Add(cmd.CommandName);
		names.Sort(StringComparer.OrdinalIgnoreCase);
		EmitCompletionStringArray(w, name, names);
	}

	private static IEnumerable<string> CollectCompletionFlagStrings(ImmutableArray<ParameterModel> members)
	{
		foreach (var p in members)
		{
			if (p.Kind != ParameterKind.Flag && p.Kind != ParameterKind.OptionsInjected)
				continue;
			// [Hidden] leaves the flag out of suggestions, as it does out of --help; it still parses.
			if (p.IsHidden)
				continue;
			foreach (var s in ExpandFlagStrings(p))
				yield return s;
		}
	}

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

	private static List<string> MergeCompletionFlags(ImmutableArray<ParameterModel> global, ImmutableArray<ParameterModel> ns)
	{
		var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var list = new List<string>();
		foreach (var s in CollectCompletionFlagStrings(global))
		{
			if (set.Add(s))
				list.Add(s);
		}

		foreach (var s in CollectCompletionFlagStrings(ns))
		{
			if (set.Add(s))
				list.Add(s);
		}

		list.Sort(StringComparer.OrdinalIgnoreCase);
		return list;
	}
}
