using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Nullean.Argh.Help;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static string GetCommandRoutePath(CommandModel cmd)
	{
		if (cmd.IsRootDefault)
		{
			if (cmd.RoutePrefix.IsDefaultOrEmpty)
				return "<root>";
			return string.Join("/", cmd.RoutePrefix) + "/<root>";
		}

		if (cmd.RoutePrefix.IsDefaultOrEmpty)
			return cmd.CommandName;
		return string.Join("/", cmd.RoutePrefix) + "/" + cmd.CommandName;
	}

	/// <summary>Help printer invoked from generated command runners for default/root handlers (overview lives in root or namespace overview).</summary>
	private static string HelpPrinterMethodForCommand(CommandModel cmd)
	{
		if (cmd.IsRootDefault)
		{
			if (cmd.RoutePrefix.IsDefaultOrEmpty)
				return "PrintRootHelp";
			return "PrintHelp_CommandNamespace_" + CommandNamespacePathKey(cmd.RoutePrefix);
		}

		return "PrintHelp_" + cmd.RunMethodName;
	}

	private const string HelpBlankLine = "Console.Out.WriteLine();";

	private static string HelpSection(string title) => $"Console.Out.WriteLine(CliHelpFormatting.Section({Quote(title)}));";

	private static string HelpUsageLine(string entryAssemblyName, string tail) =>
		$"Console.Out.WriteLine(CliHelpFormatting.Section(\"Usage: \") + CliHelpFormatting.Accent({Quote(entryAssemblyName)}) + {Quote(tail)});";

	/// <summary>A built-in option row such as <c>-h, --help</c>: the name padded to the option column, then its description.</summary>
	private static string HelpBuiltInRow(string name, int maxOptWidth, string description) =>
		$"Console.Out.WriteLine(\"  \" + CliHelpFormatting.Placeholder({Quote(TextWidth.PadRight(name, maxOptWidth))}) + \"  {description}\");";

	/// <summary>The widest column of names or options in help; a longer one doesn't widen it.</summary>
	private const int MaxHelpColumnWidth = 40;

	/// <summary>The rows of a <c>Namespaces:</c> or <c>Commands:</c> listing, names padded to the longest that fits the column.</summary>
	private static void EmitHelpListing(CodeWriter w, bool namespaces, IReadOnlyList<(string Name, string Summary)> rows)
	{
		var width = rows.Select(static r => TextWidth.Of(r.Name)).Where(static l => l <= MaxHelpColumnWidth).DefaultIfEmpty().Max();
		foreach ((var name, var summary) in rows)
			w.Line($"CliHelpFormatting.WriteHelpListNameAndDescription({BoolLiteral(namespaces)}, {Quote(name)}, {QuoteOrNull(summary)}, {width});");
	}

	/// <summary>A call rendering XML documentation at runtime, indented by <paramref name="indent"/>.</summary>
	private static string WriteIndentedDocCall(string indent, string innerXml, bool remarks) =>
		// Concatenate (do not use $"..." interpolation): inner XML can contain `{`/`}` from generic cref text.
		"global::Nullean.Argh.Help.XmlDocumentationRenderer.WriteIndentedDoc(Console.Out, \"" + indent + "\", \"" + EscapeDocXml(innerXml) +
			"\", " + BoolLiteral(remarks) + ");";

	/// <summary>Plain documentation text split into lines, each trimmed; a blank line comes back empty.</summary>
	private static IEnumerable<string> PlainDocLines(string text) =>
		text
			.Replace("\r\n", "\n")
			.Split('\n')
			.Select(static part =>
			{
				var line = part.TrimEnd('\r');
				return string.IsNullOrWhiteSpace(line) ? "" : line.Trim();
			});

	/// <summary>
	/// Summary or remarks under a usage line, three spaces in: the XML documentation when there is some, the plain text
	/// otherwise. Plain lines are styled (white summary, gray remarks) unless <paramref name="styled"/> is false, as for a
	/// default handler's overview.
	/// </summary>
	private static void EmitHelpDocLines(CodeWriter w, string? innerXml, string? plainFallback, bool remarks, bool styled = true)
	{
		if (!string.IsNullOrWhiteSpace(innerXml))
		{
			w.Line(WriteIndentedDocCall("   ", innerXml!, remarks));
			return;
		}

		if (string.IsNullOrWhiteSpace(plainFallback))
			return;
		var styler = remarks ? "CliHelpFormatting.DocRemarksLine" : "CliHelpFormatting.DocSummaryLine";
		foreach (var line in PlainDocLines(plainFallback!))
		{
			if (line.Length == 0)
				w.Line(HelpBlankLine);
			else if (styled)
				w.Line($"Console.Out.WriteLine(\"   \" + {styler}({Quote(line)}));");
			else
				w.Line($"Console.Out.WriteLine(\"   \" + {Quote(line)});");
		}
	}

	/// <summary>Flatten remarks inner XML to plain text at generation time (used for single-line detection).</summary>
	private static string FlattenRemarksXml(string? innerXml)
	{
		if (string.IsNullOrWhiteSpace(innerXml))
			return "";
		try
		{
			var el = XElement.Parse("<x>" + innerXml + "</x>", LoadOptions.PreserveWhitespace);
			return Documentation.FlattenBlockPublic(el).Replace("\r\n", "\n").Trim();
		}
		catch
		{
			return "";
		}
	}

	/// <summary>
	/// Emits the Notes: section for command/namespace help.
	/// Single-line remarks are inlined on the same line as "Notes:", unless they are an example, which has a title;
	/// multi-line remarks follow on the next line with 2-space indent to align with Commands/Options above.
	/// </summary>
	private static void EmitNotesSection(CodeWriter w, string? innerXml, string plainRendered)
	{
		var hasXml = !string.IsNullOrWhiteSpace(innerXml);
		var flat = hasXml ? FlattenRemarksXml(innerXml) : plainRendered.Replace("\r\n", "\n").Trim();
		if (string.IsNullOrWhiteSpace(flat))
			return;

		if (!flat.Contains('\n') && !(hasXml && innerXml!.Contains("<example")))
		{
			if (hasXml)
			{
				w.Line("Console.Out.Write(CliHelpFormatting.Section(\"Notes:\") + \"  \");");
				w.Line(WriteIndentedDocCall("", innerXml!, remarks: true));
			}
			else
				w.Line($"Console.Out.WriteLine(CliHelpFormatting.Section(\"Notes:\") + \"  \" + CliHelpFormatting.DocRemarksLine({Quote(flat)}));");
			return;
		}

		w.Line(HelpSection("Notes:"));
		if (hasXml)
		{
			w.Line(WriteIndentedDocCall("  ", innerXml!, remarks: true));
			return;
		}

		foreach (var line in PlainDocLines(flat))
			w.Line(line.Length == 0 ? HelpBlankLine : $"Console.Out.WriteLine(\"  \" + CliHelpFormatting.DocRemarksLine({Quote(line)}));");
	}

	private static void EmitRootCommandHelpOverview(
		CodeWriter w,
		CommandModel rootCmd,
		AppEmitModel app,
		string entryAssemblyName,
		bool includeScopedDefaultHelpOptions = true
	)
	{
		// "(default command)" is not an argv token — labels the opt-in default handler; summary/remarks from XML on the handler.
		w.Line("Console.Out.WriteLine(\" \" + CliHelpFormatting.DefaultCommandLabel(\"(default command)\"));");
		EmitHelpDocLines(w, rootCmd.SummaryInnerXml, rootCmd.SummaryOneLiner, remarks: false, styled: false);
		var remarksXml = TransformRemarksInnerXmlForHelp(rootCmd.RemarksInnerXml, rootCmd, app.AllCommands, entryAssemblyName);
		EmitHelpDocLines(w, remarksXml, rootCmd.RemarksRendered, remarks: true, styled: false);
		var rootFlags = rootCmd.Parameters.Where(static p => p.Kind == ParameterKind.Flag).ToList();
		if (includeScopedDefaultHelpOptions && rootFlags.Count > 0)
		{
			var mw = OptionColumnWidth(rootFlags);
			w.Line(HelpBlankLine);
			w.Line(HelpSection("Options for this default:"));
			foreach (var p in rootFlags)
			{
				var desc = BuildDescriptionSuffix(p, forPositional: false, app.EnvironmentPrefix);
				w.Lines(HelpRowStatements("Out", new HelpNameCell("Accent", HelpLayout.FormatOptionLeftCell(p), mw), desc, null, null));
			}
		}

		w.Line(HelpBlankLine);
	}

	private static void EmitRootAliasHelpOverview(CodeWriter w, CommandModel aliasCmd, ImmutableArray<string> path, string entryAssemblyName)
	{
		var fullCommandPath = path.IsDefaultOrEmpty
			? $"{entryAssemblyName} {aliasCmd.CommandName}"
			: $"{entryAssemblyName} {string.Join(" ", path)} {aliasCmd.CommandName}";
		w.Line($"Console.Out.WriteLine(\" \" + CliHelpFormatting.DefaultCommandLabel({Quote($"(default: {aliasCmd.CommandName})")}));");
		if (!string.IsNullOrWhiteSpace(aliasCmd.SummaryOneLiner))
			w.Line($"Console.Out.WriteLine({Quote("    " + aliasCmd.SummaryOneLiner)});");
		w.Line($"Console.Out.WriteLine({Quote($"    Alias for '{fullCommandPath}'. Run '{fullCommandPath} --help' for details.")});");
		w.Line(HelpBlankLine);
	}

	/// <summary>Space-separated CLI path for help listings (e.g. <c>storage blob upload</c>).</summary>
	private static string FormatQualifiedCliPath(ImmutableArray<string> prefix, string segment)
	{
		if (prefix.IsDefaultOrEmpty)
			return segment;
		return string.Join(" ", prefix) + " " + segment;
	}

	private static void EmitArghGeneratedRouteArgsMethod(CodeWriter w)
	{
		using (w.Block("public static RouteMatch? Route(string[] args)"))
		{
			w.If("args is null", "throw new ArgumentNullException(nameof(args));");
			w.If("!TryParseRoute(args, out var m)", "return null;");
			w.Return("m");
		}

		w.Line();
	}

	private static void EmitIsIntrinsicCommand(CodeWriter w, AppEmitModel app)
	{
		var intrinsicCommands = app.AllCommands.Where(static c => c.IsIntrinsic).ToList();
		using (w.Block("internal static bool IsIntrinsicCommand(string[] args)"))
		{
			w.Line("if (args is null || args.Length == 0) return false;");
			if (intrinsicCommands.Count == 0)
				w.Return("false");
			else
			{
				w.Line("var match = Route(args);");
				w.Line("if (match is null) return false;");
				using (w.Switch("match.Value.CommandPath"))
				{
					foreach (var cmd in intrinsicCommands)
						w.Line($"case {Quote(GetCommandRoutePath(cmd))}: return true;");
					w.Line("default: return false;");
				}
			}
		}

		w.Line();
	}

	/// <summary><c>match = new RouteMatch(…); return true;</c> for a command that takes the rest of the arguments.</summary>
	private static void EmitRouteMatch(CodeWriter w, CommandModel cmd)
	{
		w.Line($"match = new RouteMatch({Quote(GetCommandRoutePath(cmd))}, TailFrom(args, idx[0]));");
		w.Return("true");
	}

	private static void EmitTryParseRouteHierarchical(CodeWriter w, AppEmitModel app)
	{
		using (w.Block("public static bool TryParseRoute(string[] args, out RouteMatch match)"))
		{
			w.Line("match = default;");
			w.Line("if (CompletionProtocol.IsArghMetaCompletionInvocation(args)) return false;");
			w.Line("var idx = new int[1];");
			if (HasLeadingOptions(app))
				w.Line($"if (!{GlobalOptionsParseMethodName}(args, idx, \"\")) return false;");
			w.Line("if (args.Length == 0) return false;");
			if (app.Aliases.Count > 0)
				w.Line("args = ApplyAliases(args, idx[0], visibleOnly: false, silent: true);");
			w.Line("if (idx[0] < args.Length && (args[idx[0]] == \"--help\" || args[idx[0]] == \"-h\")) return false;");
			w.Line("if (idx[0] < args.Length && args[idx[0]] == \"--version\") return false;");
			using (w.If("idx[0] >= args.Length"))
			{
				if ((app.Root.RootCommand ?? app.Root.RootAlias) is { } routeRoot)
					EmitRouteMatch(w, routeRoot);
				else
					w.Return("false");
			}

			w.Return("TryParseRouteRoot(args, idx, out match)");
		}

		w.Line();
		EmitTryParseRouteForNode(w, app, app.Root, ImmutableArray<string>.Empty, "TryParseRouteRoot", isRoot: true);
		EmitArghGeneratedRouteArgsMethod(w);
	}

	private static void EmitTryParseRouteForNode(CodeWriter w, AppEmitModel app, RegistryNode node, ImmutableArray<string> path, string methodName, bool isRoot)
	{
		using (w.Block($"private static bool {methodName}(string[] args, int[] idx, out RouteMatch match)"))
		{
			w.Line("match = default;");
			if (!isRoot && OptionsParserAt(app, path) is { } optionsParser)
				w.Line($"if (!{optionsParser.MethodName}(args, idx, {Quote(string.Join(" ", path) + " ")})) return false;");
			using (w.If("idx[0] >= args.Length"))
			{
				if ((node.RootCommand ?? node.RootAlias) is { } routeNsRoot)
					EmitRouteMatch(w, routeNsRoot);
				else
					w.Return("false");
			}

			w.Line("if (args[idx[0]] == \"--help\" || args[idx[0]] == \"-h\") return false;");
			w.Line("var tokKey = args[idx[0]].ToLowerInvariant();");
			using (w.Switch("tokKey"))
			{
				foreach (var cmd in node.Commands)
				{
					using (w.CaseBlock(Quote(cmd.CommandName.ToLowerInvariant())))
					{
						w.Line("idx[0]++;");
						EmitRouteMatch(w, cmd);
					}
				}

				foreach (var ch in node.Children)
				{
					var childMethod = "TryParseRouteCommandNamespace_" + CommandNamespacePathKey(AppendSegment(path, ch.Segment));
					using (w.CaseBlock(Quote(ch.Segment.ToLowerInvariant())))
					{
						w.Line("idx[0]++;");
						w.Return($"{childMethod}(args, idx, out match)");
					}
				}

				w.Case("default", "return false;");
			}
		}

		w.Line();
		foreach (var ch in node.Children)
		{
			var childPath = AppendSegment(path, ch.Segment);
			EmitTryParseRouteForNode(w, app, ch.Node, childPath, "TryParseRouteCommandNamespace_" + CommandNamespacePathKey(childPath), isRoot: false);
		}
	}

	private static ImmutableArray<ParameterModel> CollectRootPrefetchGlobalMembers(AppEmitModel app) =>
		app.GlobalOptionsModel?.FlattenedMembers ?? ImmutableArray<ParameterModel>.Empty;

	/// <summary>
	/// The flags of a scope's default handler that aren't options of the scope. The scope's options parser stops at one of
	/// them, and dispatch then runs the handler, which binds it.
	/// </summary>
	private static ImmutableArray<ParameterModel> DefaultHandlerFlags(RegistryNode node, ImmutableArray<ParameterModel> options)
	{
		if ((node.RootCommand ?? node.RootAlias) is not { } handler)
			return ImmutableArray<ParameterModel>.Empty;

		var names = new HashSet<string>(
			options.Where(static p => ParticipatesInOptionPrefetch(p.Kind)).Select(static p => p.CliLongName),
			StringComparer.OrdinalIgnoreCase
		);
		return handler.Parameters.Where(p => ParticipatesInOptionPrefetch(p.Kind) && names.Add(p.CliLongName)).ToImmutableArray();
	}

	/// <summary>Whether the app reads options before the first command or namespace.</summary>
	private static bool HasLeadingOptions(AppEmitModel app)
	{
		var globals = CollectRootPrefetchGlobalMembers(app);
		return globals.Length > 0 || (app.Root.RootAlias is not null && DefaultHandlerFlags(app.Root, globals).Length > 0);
	}

	/// <summary>Environment-only options count, so that the default handler itself reports their flag.</summary>
	private static bool ParticipatesInOptionPrefetch(ParameterKind kind) => IsEmittedFlagLike(kind) || kind == ParameterKind.EnvironmentOnly;

	private static CommandModel SyntheticOptionsCommand(ImmutableArray<ParameterModel> members, string runMethodName) =>
		new(
			ImmutableArray<string>.Empty,
			"__opt__",
			runMethodName,
			"object",
			"__noop",
			false,
			false,
			"global::System.Void",
			false,
			true,
			members,
			false,
			ImmutableArray<HandlerParam>.Empty,
			SourceSpanInfo.None,
			ImmutableArray<(string, string)>.Empty,
			"", // HandlerDocCommentId
			"", // SummaryOneLiner
			"", // RemarksRendered
			"", // SummaryInnerXml
			"", // RemarksInnerXml
			"", // ExamplesRendered
			"", // UsageHints
			ImmutableArray<(string, bool)>.Empty
		);

	/// <summary>A flag's long name and aliases, plus their <c>no-</c> forms for a nullable bool.</summary>
	private static void AddFlagNames(HashSet<string> names, ParameterModel p)
	{
		var aliases = p.Aliases.Where(al => !string.Equals(al, p.CliLongName, StringComparison.OrdinalIgnoreCase)).ToList();
		names.Add(p.CliLongName);
		foreach (var al in aliases)
			names.Add(al);
		if (p.Special != BoolSpecialKind.NullableBool)
			return;
		names.Add("no-" + p.CliLongName);
		foreach (var al in aliases)
			names.Add("no-" + al);
	}

	/// <summary>A local function <c>F(x) =&gt; x switch { pattern =&gt; result, …, _ =&gt; default };</c>.</summary>
	private static void EmitSwitchExpression(
		CodeWriter w,
		string signature,
		string subject,
		IEnumerable<(string Pattern, string Result)> arms,
		string defaultResult
	)
	{
		using (w.Block($"{signature} => {subject} switch", ";"))
		{
			foreach ((var pattern, var result) in arms)
				w.Line($"{pattern} => {result},");
			w.Line("_ => " + defaultResult);
		}
	}

	/// <summary>A local function <c>bool F(x) =&gt; x switch { … =&gt; true, _ =&gt; false };</c> over <paramref name="literals"/>.</summary>
	private static void EmitSwitchPredicate(CodeWriter w, string signature, string subject, IEnumerable<string> literals) =>
		EmitSwitchExpression(w, signature, subject, literals.Select(static l => (l, "true")), "false");

	/// <summary>Like <see cref="EmitSwitchPredicate"/> over string names, or <c>=&gt; false;</c> when there are none.</summary>
	private static void EmitNamePredicate(CodeWriter w, string signature, IReadOnlyCollection<string> names)
	{
		if (names.Count == 0)
			w.Line(signature + " => false;");
		else
			EmitSwitchPredicate(w, signature, "name", names.OrderBy(static x => x, StringComparer.OrdinalIgnoreCase).Select(Quote));
	}

	private static void EmitAllowedFlagPredicate(CodeWriter w, ImmutableArray<ParameterModel> members)
	{
		var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var p in members)
		{
			if (p.Kind == ParameterKind.Flag)
				AddFlagNames(allowed, p);
		}

		EmitSwitchPredicate(w, "bool IsAllowedFlag(string name)", "name", allowed.OrderBy(static x => x, StringComparer.OrdinalIgnoreCase).Select(Quote));
	}

	/// <summary>Local functions that recognise a flag to leave for the default handler. A short letter in <paramref name="options"/> belongs to the scope.</summary>
	private static void EmitDefaultHandlerFlagPredicates(CodeWriter w, ImmutableArray<ParameterModel> handlerFlags, ImmutableArray<ParameterModel> options)
	{
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var letters = new SortedSet<char>();
		foreach (var p in handlerFlags)
		{
			AddFlagNames(names, p);
			if (p.ShortOpt is char letter)
				letters.Add(letter);
			if (p.ScalarKind != CliScalarKind.Union || p.UnionCases.IsDefaultOrEmpty)
				continue;
			foreach (var property in p.UnionCases.SelectMany(static c => c.Properties))
			{
				names.Add(UnionCasePropFlagName(p, property));
				if (UnionBoolDefaultsTrue(property))
					names.Add("no-" + UnionCasePropFlagName(p, property));
			}
		}

		letters.ExceptWith(options.Where(static p => IsEmittedFlagLike(p.Kind) && p.ShortOpt is not null).Select(static p => p.ShortOpt!.Value));

		EmitNamePredicate(w, "bool IsDefaultHandlerFlag(string name)", names);
		const string shortSignature = "bool IsDefaultHandlerShortFlag(char c)";
		if (letters.Count == 0)
			w.Line(shortSignature + " => false;");
		else
			EmitSwitchPredicate(w, shortSignature, "c", letters.Select(static c => $"'{c}'"));
	}

	private static bool HelpUsesEnumChoiceContinuationLayout(ParameterModel p) =>
		p.ScalarKind == CliScalarKind.Enum || (p.ScalarKind == CliScalarKind.Union && p.Kind == ParameterKind.Flag) ||
			(p.IsCollection && p.ElementScalarKind == CliScalarKind.Enum && !p.ElementEnumMemberNames.IsDefaultOrEmpty);

	/// <summary>The width of the option column: that of <c>-h, --help</c> or the widest of <paramref name="flags"/>, up to <see cref="MaxHelpColumnWidth"/>.</summary>
	private static int OptionColumnWidth(IEnumerable<ParameterModel> flags) =>
		Math.Min(
			Math.Max("-h, --help".Length, flags.Select(static p => TextWidth.Of(HelpLayout.FormatOptionLeftCell(p))).DefaultIfEmpty().Max()),
			MaxHelpColumnWidth
		);

	/// <summary>The start of a help row: two spaces, then the styled name.</summary>
	private sealed record HelpNameCell(string Style, string Name, int Width)
	{
		/// <summary>As interpolated-string text, padded and with two more spaces when something follows it.</summary>
		public string Text(bool isAlone) =>
			$"  {{CliHelpFormatting.{Style}({Quote(isAlone ? Name : TextWidth.PadRight(Name, Width))})}}" + (isAlone ? "" : "  ");
	}

	/// <summary>
	/// Statements writing one help row to <c>Console.{stream}</c>: <paramref name="nameCell"/>, the description, then the
	/// validation summary in gray. With a <paramref name="continuationIndent"/> the validation summary goes on a line of its own.
	/// </summary>
	private static IEnumerable<string> HelpRowStatements(string stream, HelpNameCell name, string desc, string? validationLine, string? continuationIndent)
	{
		string WriteLine(string interpolated) => $"Console.{stream}.WriteLine($\"{interpolated}\");";

		var text = EscapeForHelpInterpolation(desc);
		var nameCell = name.Text(isAlone: desc.Length == 0 && (validationLine is null || continuationIndent is not null));
		if (validationLine is null)
		{
			yield return WriteLine(nameCell + text);
			yield break;
		}

		var remarks = $"{{CliHelpFormatting.DocRemarksLine({HelpTextLiteral(validationLine)})}}";
		if (continuationIndent is not null)
		{
			yield return WriteLine(nameCell + text);
			yield return WriteLine(continuationIndent + remarks);
		}
		else if (desc.Length == 0)
			yield return WriteLine(nameCell + remarks);
		else
			yield return WriteLine(nameCell + text + " " + remarks);
	}

	/// <summary>A flag's help row, as <c>--help</c> lists it; enum choices continue on the next line.</summary>
	private static IEnumerable<string> HelpOptionRowStatements(string stream, ParameterModel p, int maxOptWidth, string? environmentPrefix)
	{
		var validationLine = BuildValidationLine(p);
		var continuationIndent = validationLine != null && HelpUsesEnumChoiceContinuationLayout(p) ? new string(' ', maxOptWidth + 4) : null;
		return HelpRowStatements(
			stream,
			new HelpNameCell("Accent", HelpLayout.FormatOptionLeftCell(p), maxOptWidth),
			BuildDescriptionSuffix(p, forPositional: false, environmentPrefix),
			validationLine,
			continuationIndent
		);
	}

	private static void EmitHelpOptionRows(CodeWriter w, IReadOnlyList<ParameterModel> rows, int maxOptWidth, string? environmentPrefix = null)
	{
		// [Hidden] keeps the flag out of --help; it still parses and shows in __schema unless Schema is hidden too.
		foreach (var p in rows.Where(static p => !p.IsHidden))
			w.Lines(HelpOptionRowStatements("Out", p, maxOptWidth, environmentPrefix));
	}

	/// <summary><c>switch (canonFlagName)</c> printing one flag's help row to stderr after a parse error.</summary>
	private static void EmitFlagHelpSwitch(CodeWriter w, IEnumerable<ParameterModel> flags, int maxOptWidth, string? environmentPrefix)
	{
		using (w.Switch("canonFlagName"))
		{
			foreach (var p in flags.OrderBy(static x => x.CliLongName, StringComparer.OrdinalIgnoreCase))
			{
				using (w.Case(Quote(p.CliLongName)))
				{
					w.Lines(HelpOptionRowStatements("Error", p, maxOptWidth, environmentPrefix));
					w.Line("break;");
				}
			}

			w.Case("default", "break;");
		}
	}

	private static void EmitOptionsTryParseFlagHelpPrinter(CodeWriter w, string parseMethodName, List<ParameterModel> flagMembers, int maxOptWidth)
	{
		if (flagMembers.Count == 0)
			return;

		using (w.Block($"private static void {parseMethodName}_FlagHelp_ToStdErr(string canonFlagName)"))
			EmitFlagHelpSwitch(w, flagMembers, maxOptWidth, null);
		w.Line();
	}

	/// <summary><c>Console.Error.WriteLine("…");</c> for text already escaped for a C# string literal, such as a run hint.</summary>
	private static string ErrorLine(string escapedText) => $"Console.Error.WriteLine(\"{escapedText}\");";

	/// <summary>
	/// How generated binding code reports a value it can't use: the statement that leaves (<c>return 2</c>, or
	/// <c>return false</c> for a DTO parser), then the command's help printers and run hint, where it has them.
	/// </summary>
	private sealed record ParseFailure(string Exit, string? HelpMethod = null, string? FlagHelpMethod = null, string? RunHint = null);

	/// <summary>After a CLI parse/validation error on stderr: optional flag rows (matching --help), then optional run hint.</summary>
	private static void EmitAfterCliParseErrorHelp(CodeWriter w, ParameterModel p, ParseFailure failure)
	{
		if (p.Kind == ParameterKind.Flag && failure.FlagHelpMethod is not null)
		{
			w.Line("Console.Error.WriteLine();");
			w.Line($"{failure.FlagHelpMethod}({Quote(p.CliLongName)});");
			w.Line("Console.Error.WriteLine();");
			if (failure.RunHint is not null)
				w.Line(ErrorLine(failure.RunHint));
		}
		else if (p.Kind == ParameterKind.EnvironmentOnly && failure.RunHint is not null)
		{
			w.Line("Console.Error.WriteLine();");
			w.Line(ErrorLine(failure.RunHint));
		}
		else if (failure.HelpMethod is not null)
			w.Line($"{failure.HelpMethod}();");
	}

	/// <summary><c>if (condition) { error; help; exit; }</c>: rejects a value the parameter can't take.</summary>
	private static void EmitParseError(CodeWriter w, string condition, string errorStatement, ParameterModel p, ParseFailure failure)
	{
		using (w.If(condition))
		{
			w.Line(errorStatement);
			EmitAfterCliParseErrorHelp(w, p, failure);
			w.Line(failure.Exit + ";");
		}
	}

	/// <summary>A value validation checks run on: the parameter, the local holding it, and how a failure exits and what it prints.</summary>
	private sealed record ValidationTarget(ParameterModel P, string VarName, string FailureExit, string? FlagHelpMethod, string? RunHint)
	{
		public string CliName => P.CliLongName;
	}

	/// <summary>After a validation-check error: optional flag rows on stderr, then optional run hint.</summary>
	private static void EmitValidationErrorFooter(CodeWriter w, ValidationTarget t)
	{
		if (t.P.Kind == ParameterKind.Flag && t.FlagHelpMethod is not null)
		{
			w.Line("Console.Error.WriteLine();");
			w.Line($"{t.FlagHelpMethod}({Quote(t.CliName)});");
			w.Line("Console.Error.WriteLine();");
		}

		if (t.RunHint is not null)
			w.Line(ErrorLine(t.RunHint));
	}

	/// <summary><c>if (condition) { error; help; exit; }</c>: rejects a value that fails a validation check.</summary>
	private static void EmitValidationFailure(CodeWriter w, ValidationTarget t, string condition, string errorStatement)
	{
		using (w.If(condition))
		{
			w.Line(errorStatement);
			EmitValidationErrorFooter(w, t);
			w.Line(t.FailureExit + ";");
		}
	}

	/// <summary>Flags in each of <paramref name="namespaceOptions"/>, outermost first, that neither the globals nor an outer namespace already show with the same default.</summary>
	private static List<(string Segment, List<ParameterModel> Rows)> BuildNamespaceOptionSections(
		IEnumerable<NamespaceOptions> namespaceOptions,
		List<ParameterModel> globalFlagMembers
	)
	{
		var sections = new List<(string Segment, List<ParameterModel> Rows)>();
		var suppressedForNamespaceDisplay = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		AddCliKeys(globalFlagMembers, suppressedForNamespaceDisplay);
		var outer = globalFlagMembers.ToList();
		foreach ((var optionsPath, var gom) in namespaceOptions)
		{
			var allInNamespace = EnumerateFlagMembers(gom).ToList();
			var rows = allInNamespace.Where(
				p => !suppressedForNamespaceDisplay.Contains(p.CliLongName) || outer.LastOrDefault(o => o.LocalVarName == p.LocalVarName) is { } o &&
					!BindsAlike(o, p)
			).ToList();
			outer.AddRange(rows);
			AddCliKeys(allInNamespace, suppressedForNamespaceDisplay);
			if (rows.Count > 0)
				sections.Add((optionsPath[optionsPath.Length - 1], rows));
		}

		return sections;
	}

	/// <summary>What a command's help lists: global flags, each namespace's own flags, the command's own flags, and the option column width.</summary>
	private sealed record CommandHelpLayout(
		List<ParameterModel> GlobalFlags,
		List<(string Segment, List<ParameterModel> Rows)> NamespaceSections,
		List<ParameterModel> CommandFlags,
		int MaxOptWidth
	);

	/// <param name="countHidden">Whether hidden flags widen the option column: they do in parse errors, which can show them, but not in <c>--help</c>.</param>
	private static CommandHelpLayout BuildCommandHelpLayout(CommandInput input, bool countHidden)
	{
		var cmd = input.Command;
		var globalFlagMembers = EnumerateFlagMembers(input.GlobalOptions).ToList();
		var namespaceOptions = input.NamespaceOptions.Where(static o => o.Model.FlattenedMembers.Length > 0).ToList();
		var namespaceOptionSections = BuildNamespaceOptionSections(namespaceOptions, globalFlagMembers);

		var scopedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		AddCliKeys(globalFlagMembers, scopedKeys);
		foreach ((_, var gom) in namespaceOptions)
			AddCliKeys(EnumerateFlagMembers(gom), scopedKeys);

		var commandOnlyFlags = ExpandUnionHelpRows(
			cmd.Parameters.Where(p => p.Kind == ParameterKind.Flag && !CommandFlagMatchesScopedKeys(p, scopedKeys)),
			cmd.Parameters
		);

		var maxOptWidth = OptionColumnWidth(
			globalFlagMembers.Concat(namespaceOptionSections.SelectMany(static s => s.Rows)).Concat(commandOnlyFlags).Where(p => countHidden || !p.IsHidden)
		);
		return new CommandHelpLayout(globalFlagMembers, namespaceOptionSections, commandOnlyFlags, maxOptWidth);
	}

	private static string PositionalNameCell(ParameterModel p) =>
		p.IsVariadic ? (p.IsRequired ? $"<{p.CliLongName}...>" : $"[<{p.CliLongName}...>]") : (p.IsRequired ? $"<{p.CliLongName}>" : $"[<{p.CliLongName}>]");

	private static void EmitCommandHelpPrinter(CodeWriter w, CommandInput input)
	{
		var cmd = input.Command;
		if (cmd.IsRootDefault)
			return;

		var routeUsage = cmd.RoutePrefix.IsDefaultOrEmpty ? "" : string.Join(" ", cmd.RoutePrefix) + " ";
		var layout = BuildCommandHelpLayout(input, countHidden: false);
		var maxOptWidth = layout.MaxOptWidth;
		var positionals = cmd.Parameters.Where(static p => p.Kind == ParameterKind.Positional).ToList();
		var environmentOnly = EnvironmentOnlyRows(
			OptionsMembers(input.GlobalOptions).Concat(input.NamespaceOptions.SelectMany(static o => o.Model.FlattenedMembers)).Concat(cmd.Parameters)
		);

		using (w.Block($"private static void PrintHelp_{cmd.RunMethodName}()"))
		{
			w.Line(HelpUsageLine(input.AssemblyName, $" {routeUsage}{cmd.CommandName} {cmd.UsageHints}".TrimEnd()));
			w.Line(HelpBlankLine);

			EmitHelpDocLines(w, cmd.SummaryInnerXml, cmd.SummaryOneLiner, remarks: false);
			if (!string.IsNullOrWhiteSpace(cmd.SummaryOneLiner) || !string.IsNullOrWhiteSpace(cmd.SummaryInnerXml))
				w.Line(HelpBlankLine);

			if (positionals.Count > 0)
			{
				var maxArgWidth = Math.Min(positionals.Max(static p => TextWidth.Of(PositionalNameCell(p))), MaxHelpColumnWidth);
				w.Line(HelpSection("Arguments:"));
				foreach (var p in positionals)
				{
					var nameCell = new HelpNameCell("Placeholder", PositionalNameCell(p), maxArgWidth);
					w.Lines(HelpRowStatements("Out", nameCell, BuildDescriptionSuffix(p, forPositional: true), BuildValidationLine(p), null));
				}

				w.Line(HelpBlankLine);
			}

			w.Line(HelpSection("Global options:"));
			w.Line(HelpBuiltInRow("-h, --help", maxOptWidth, "Show help."));
			if (layout.GlobalFlags.Count > 0)
				EmitHelpOptionRows(w, layout.GlobalFlags, maxOptWidth, input.EnvironmentPrefix);

			w.Line(HelpBlankLine);

			foreach ((var segment, var gRows) in layout.NamespaceSections)
			{
				w.Line(HelpSection($"'{segment}' options:"));
				EmitHelpOptionRows(w, gRows, maxOptWidth, input.EnvironmentPrefix);
				w.Line(HelpBlankLine);
			}

			// The sections so far end in a blank line; those from here on are separated by one.
			var needsBlankLine = false;

			void StartSection()
			{
				if (needsBlankLine)
					w.Line(HelpBlankLine);
				needsBlankLine = true;
			}

			if (layout.CommandFlags.Any(static p => !p.IsHidden))
			{
				StartSection();
				w.Line(HelpSection("Options:"));
				EmitHelpOptionRows(w, layout.CommandFlags, maxOptWidth, input.EnvironmentPrefix);
			}

			if (environmentOnly.Count > 0)
			{
				StartSection();
				EmitEnvironmentVariablesSection(w, environmentOnly);
			}

			var remarksXml = input.HelpRemarksXml;
			if (!string.IsNullOrWhiteSpace(cmd.RemarksRendered) || !string.IsNullOrWhiteSpace(remarksXml))
			{
				StartSection();
				EmitNotesSection(w, remarksXml, cmd.RemarksRendered);
			}

			if (!string.IsNullOrWhiteSpace(cmd.ExamplesRendered))
			{
				StartSection();
				w.Line(HelpSection("Examples:"));
				foreach (var line in cmd.ExamplesRendered.Split('\n'))
				{
					var trimmed = line.TrimEnd('\r');
					w.Line(trimmed.Length == 0 ? HelpBlankLine : $"Console.Out.WriteLine({Quote("  " + trimmed)});");
				}
			}
		}

		w.Line();
	}

	private static void EmitCommandFlagHelpToStdErrMethod(CodeWriter w, CommandInput input)
	{
		var cmd = input.Command;
		if (cmd.IsRootDefault)
			return;

		var layout = BuildCommandHelpLayout(input, countHidden: true);
		var byCanon = new Dictionary<string, ParameterModel>(StringComparer.OrdinalIgnoreCase);
		foreach (var p in layout.GlobalFlags)
			byCanon[p.CliLongName] = p;
		foreach ((_, var rows) in layout.NamespaceSections)
			foreach (var p in rows)
				byCanon[p.CliLongName] = p;
		foreach (var p in layout.CommandFlags)
			byCanon[p.CliLongName] = p;

		using (w.Block($"private static void PrintHelp_{cmd.RunMethodName}_Flag_ToStdErr(string canonFlagName)"))
		{
			if (byCanon.Count > 0)
				EmitFlagHelpSwitch(w, byCanon.Values, layout.MaxOptWidth, input.EnvironmentPrefix);
		}

		w.Line();
	}

	private static string BuildDescriptionSuffix(ParameterModel p, bool forPositional, string? environmentPrefix = null)
	{
		var parts = new List<string>();

		if (p.Kind is ParameterKind.Flag or ParameterKind.EnvironmentOnly && !forPositional && p.Special == BoolSpecialKind.None && p.IsRequired)
			parts.Add("[required]");

		if (!forPositional && p is { IsCollection: true, Kind: ParameterKind.Flag })
			parts.Add(p.CollectionSeparator is null ? "[repeatable]" : "[separated]");

		if (forPositional && p.IsVariadic)
			parts.Add("[variadic]");

		if (!string.IsNullOrWhiteSpace(p.Description))
			parts.Add(p.Description.Trim());

		// A switch is off unless given, so only one that starts on shows its default.
		if (p.Special == BoolSpecialKind.None || p.DefaultValueLiteral == "true")
		{
			if (HasShownDefault(p))
				parts.Add($"[default: {FormatDefaultForHelpText(p)}]");
		}

		var envVarName = ComputeEffectiveEnvVarName(p, environmentPrefix);
		if (!string.IsNullOrEmpty(envVarName) && p.Kind != ParameterKind.EnvironmentOnly)
			parts.Add($"[env: {envVarName}]");

		return string.Join(" ", parts.Where(s => !string.IsNullOrWhiteSpace(s)));
	}

	/// <summary>
	/// Whether help and <c>__schema</c> show the default. Not a <c>null</c> or <c>default</c> one, as in <c>int? n = null</c>, which
	/// means "not given", nor that of an environment-only option, which may be a secret like its value.
	/// </summary>
	private static bool HasShownDefault(ParameterModel p) =>
		p.Kind != ParameterKind.EnvironmentOnly && p.DefaultValueLiteral is not (null or "null" or "default");

	/// <summary>
	/// The default as help shows it: a number in the parsing culture (see <see cref="CultureText"/>), and control characters escaped.
	/// <c>__schema</c> has the invariant number and the text itself.
	/// </summary>
	private static string FormatDefaultForHelpText(ParameterModel p) =>
		IsNumber(p) && p.DefaultValueLiteral is { } literal
			? CultureText($"({p.TypeName.TrimEnd('?')})({literal})")
			: string.Concat(
				FormatDefaultForHelp(p).Select(static c => char.IsControl(c) ? SymbolDisplay.FormatLiteral(c.ToString(), quote: false) : c.ToString())
			);

	private static string FormatDefaultForHelp(ParameterModel p)
	{
		if (p.DefaultValueLiteral is null)
			return "";

		if (p.ScalarKind == CliScalarKind.Enum && !p.EnumMemberNames.IsDefaultOrEmpty)
		{
			var lit = p.DefaultValueLiteral.Trim();
			for (var i = 0; i < p.EnumMemberNames.Length; i++)
			{
				var member = p.EnumMemberNames[i];
				if (string.Equals(lit, member, StringComparison.Ordinal) || lit.EndsWith("." + member, StringComparison.Ordinal))
					return ResolveEnumMemberCliName(p.EnumMemberCliNames, i, member);
			}

			// A [Flags] combination without a name of its own is a cast, (global::Access)(3)
			if (lit.StartsWith("(", StringComparison.Ordinal))
				return lit.Substring(lit.LastIndexOf('(') + 1).TrimEnd(')');
		}

		return p.TypeName switch
		{
			"string" or "char" or "char?" => TextLiteralValue(p.DefaultValueLiteral),
			_ => NumericLiteralText(p.DefaultValueLiteral)
		};
	}

	/// <summary>The value of a string or character literal; any other expression as it is.</summary>
	private static string TextLiteralValue(string expression)
	{
		var token = SyntaxFactory.ParseToken(expression);
		return token.Value is string or char && token.FullSpan.Length == expression.Length ? token.ValueText : expression;
	}

	private static class UsageSynopsis
	{
		/// <summary>Minimal usage tail: required flags and positionals explicitly; optional switches and flags fold into a single <c>[options]</c>.</summary>
		public static string Build(ImmutableArray<ParameterModel> parameters)
		{
			var parts = new List<string>();
			var needsOptions = false;

			foreach (var p in parameters)
			{
				if (p.Kind == ParameterKind.Injected || p.Kind == ParameterKind.OptionsInjected)
					continue;

				if (p.Kind == ParameterKind.Positional)
				{
					string seg;
					if (p.IsVariadic)
						seg = p.IsRequired ? $"<{p.CliLongName}...>" : $"[<{p.CliLongName}...>]";
					else
						seg = p.IsRequired ? $"<{p.CliLongName}>" : $"[<{p.CliLongName}>]";
					parts.Add(seg);
					continue;
				}

				if (p.Kind != ParameterKind.Flag)
					continue;

				if (p.Special == BoolSpecialKind.Bool)
				{
					needsOptions = true;
					continue;
				}

				if (p.Special == BoolSpecialKind.NullableBool)
				{
					needsOptions = true;
					continue;
				}

				if (p.IsCollection)
				{
					if (p.IsRequired)
					{
						var typeHint = HelpLayout.TypeHint(p);
						parts.Add($"--{p.CliLongName} {typeHint}");
					}
					else
					{
						needsOptions = true;
					}

					continue;
				}

				var typeHintScalar = HelpLayout.TypeHint(p);
				if (p.IsRequired)
					parts.Add($"--{p.CliLongName} {typeHintScalar}");
				else
					needsOptions = true;
			}

			if (needsOptions)
				parts.Add("[options]");

			return string.Join(" ", parts);
		}
	}
}
