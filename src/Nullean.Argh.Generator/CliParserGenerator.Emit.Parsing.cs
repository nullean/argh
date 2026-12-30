using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private const string UnknownLongOptionError = "Console.Error.WriteLine($\"Error: unknown option '--{flagName}'.\");";

	/// <summary>
	/// The body of a local <c>FailUnknownLongOption(flagName)</c>: the error, with the closest known flags when any are
	/// near (each with its help row when there's a <paramref name="flagHelpMethod"/>), then the run hint; it returns <paramref name="result"/>.
	/// For an environment-only option among <paramref name="parameters"/>, the error names its variable.
	/// </summary>
	private static void EmitUnknownLongOptionBody(
		CodeWriter w,
		IEnumerable<ParameterModel> parameters,
		bool hasFlags,
		string? flagHelpMethod,
		string? runHintStatement,
		string result
	)
	{
		void RunHint()
		{
			if (runHintStatement is null)
				return;
			w.Line("Console.Error.WriteLine();");
			w.Line(runHintStatement);
		}

		EmitEnvironmentOnlyOptionErrors(w, parameters, RunHint, result);
		if (!hasFlags)
		{
			w.Line(UnknownLongOptionError);
			RunHint();
			w.Return(result);
			return;
		}

		w.Line($"var __matches = FuzzyMatch.FindClosest(flagName, __flagFuzzyCands, {FuzzyMaxDistance});");
		using (w.If("__matches.Count == 0"))
		{
			w.Line(UnknownLongOptionError);
			RunHint();
			w.Return(result);
		}

		using (w.If("__matches.Count == 1"))
		{
			w.Line("var __m = __matches[0];");
			w.Line("Console.Error.WriteLine($\"Error: unknown option '--{flagName}'. Did you mean '--{__m}'?\");");
			if (flagHelpMethod is not null)
			{
				w.Line("Console.Error.WriteLine();");
				w.Line($"{flagHelpMethod}(__m);");
			}

			RunHint();
			w.Return(result);
		}

		w.Line("Console.Error.WriteLine($\"Error: unknown option '--{flagName}'. Did you mean one of these?\");");
		w.Line("Console.Error.WriteLine();");
		using (w.Foreach("var __m in __matches"))
		{
			if (flagHelpMethod is not null)
				w.Line($"{flagHelpMethod}(__m);");
		}

		RunHint();
		w.Return(result);
	}

	/// <summary>The fuzzy-match candidates for an unknown long option: each flag's long name once.</summary>
	private static string FlagFuzzyCandidates(IEnumerable<ParameterModel> flags) =>
		$"var __flagFuzzyCands = {InlineStringArray(flags.Select(static p => p.CliLongName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(static x => x, StringComparer.OrdinalIgnoreCase))};";

	private static void EmitOptionsTryParse(
		CodeWriter w,
		string methodName,
		ImmutableArray<ParameterModel> members,
		string? storeTypeFq = null,
		string? storeFieldName = null,
		ImmutableArray<string>? storeBestCtorParamOrder = null,
		string? entryAssemblyName = null,
		ImmutableArray<ParameterModel>? deferLeadingRootAliasFlags = null,
		IReadOnlyDictionary<string, string>? outerValues = null
	)
	{
		var defer = deferLeadingRootAliasFlags ?? ImmutableArray<ParameterModel>.Empty;

		var syn = SyntheticOptionsCommand(members, methodName);
		var flagMembers = members.Where(static p => p.Kind == ParameterKind.Flag).ToList();
		var widthCandidates = new List<int> { "-h, --help".Length };
		widthCandidates.AddRange(flagMembers.Select(static p => HelpLayout.FormatOptionLeftCell(p).Length));
		var maxOptWidth = flagMembers.Count == 0 ? "-h, --help".Length : Math.Max(Math.Min(widthCandidates.Max(), 40), "-h, --help".Length);

		if (flagMembers.Count > 0)
			EmitOptionsTryParseFlagHelpPrinter(w, methodName, flagMembers, maxOptWidth);

		var flagHelpMethodName = methodName + "_FlagHelp_ToStdErr";
		var explainsUnknownFlag = flagMembers.Count > 0 || members.Any(static p => p.Kind == ParameterKind.EnvironmentOnly);
		var runHint = !string.IsNullOrEmpty(entryAssemblyName) ? ErrorLine($"Run '{Escape(entryAssemblyName!)} --help' for usage.") : null;

		// An unknown long flag stops here when the root alias command takes it; otherwise it's an error.
		void RejectUnknownFlag()
		{
			using (w.If("!IsAllowedFlag(flagName)"))
			{
				w.If("ShouldDeferLeadingRootAliasCanon(flagName)", "break;");
				if (explainsUnknownFlag)
					w.Return("FailUnknownLongOption(flagName)");
				else
				{
					w.Line(UnknownLongOptionError);
					w.Return("false");
				}
			}
		}

		using (w.Block($"private static bool {methodName}(string[] args, int[] idx)"))
		{
			w.Line("var flags = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);");
			EmitBoolSwitchNames(w, syn);
			EmitCanonFlagNameMethod(w, syn);
			EmitShortFlagMethods(w, syn, multiFlagsAvailable: false);
			EmitAllowedFlagPredicate(w, members);
			EmitDeferLeadingRootAliasHelpers(w, defer, members);

			if (explainsUnknownFlag)
			{
				if (flagMembers.Count > 0)
					w.Line(FlagFuzzyCandidates(flagMembers));
				using (w.Block("bool FailUnknownLongOption(string flagName)"))
					EmitUnknownLongOptionBody(w, members, flagMembers.Count > 0, flagHelpMethodName, runHint, "false");
				w.Line();
			}

			using (w.While("idx[0] < args.Length && args[idx[0]].Length > 0 && args[idx[0]][0] == '-'"))
			{
				w.If("args[idx[0]] == \"--help\" || args[idx[0]] == \"-h\" || args[idx[0]] == \"--version\"", "break;");
				w.Line("var a = args[idx[0]];");
				using (w.If("a.StartsWith(\"--\", StringComparison.Ordinal)"))
				{
					w.Line("var eq = a.IndexOf('=');");
					using (w.If("eq >= 0"))
					{
						w.Line("var flagName = CanonFlagName(a.Substring(2, eq - 2));");
						RejectUnknownFlag();
						w.Line("var flagValue = a.Substring(eq + 1);");
						w.Line("flags[flagName] = flagValue;");
						w.Line("idx[0]++;");
					}

					using (w.Else())
					{
						w.Line("var flagName = CanonFlagName(a.Substring(2));");
						RejectUnknownFlag();
						using (w.If("IsBoolSwitchName(flagName)"))
						{
							// A bare switch has no value, unlike --flag=true: --no-flag=true is an error.
							w.Line("flags[flagName] = null;");
							w.Line("idx[0]++;");
						}

						using (w.Else())
						{
							using (w.If("idx[0] + 1 >= args.Length"))
							{
								w.Line("Console.Error.WriteLine($\"Error: missing value for flag --{flagName}.\");");
								if (flagMembers.Count > 0)
								{
									w.Line("Console.Error.WriteLine();");
									w.Line($"{flagHelpMethodName}(flagName);");
									if (runHint is not null)
									{
										w.Line("Console.Error.WriteLine();");
										w.Line(runHint);
									}
								}

								w.Return("false");
							}

							w.Line("flags[flagName] = args[idx[0] + 1];");
							w.Line("idx[0] += 2;");
						}
					}

					w.Line("continue;");
				}

				using (w.If("a.Length >= 2 && a[0] == '-' && a[1] != '-'"))
				{
					// Decide before TryApplyShortFlag, which reports an unknown short option itself: a root-alias flag is not unknown.
					w.Line("if (ShouldDeferLeadingShortFlag(a[1])) break;");
					w.Line("var eqs = a.IndexOf('=');");
					using (w.If("eqs >= 0"))
					{
						w.Line("var shortKey = a.Substring(1, eqs - 1);");
						using (w.If("shortKey.Length != 1"))
						{
							w.Line("Console.Error.WriteLine(\"Error: short options must be a single letter (e.g. -e=value).\");");
							w.Return("false");
						}

						w.If("!TryApplyShortFlag(shortKey[0], a.Substring(eqs + 1))", "return false;");
						w.Line("idx[0]++;");
						w.Line("continue;");
					}

					using (w.If("a.Length == 2"))
					{
						w.Line("var sc = a[1];");
						using (w.If("IsShortBoolChar(sc)"))
						{
							w.If("!TryApplyShortFlag(sc, \"true\")", "return false;");
							w.Line("idx[0]++;");
							w.Line("continue;");
						}

						using (w.If("idx[0] + 1 >= args.Length"))
						{
							w.Line("Console.Error.WriteLine($\"Error: missing value for short flag '-{sc}'.\");");
							w.Return("false");
						}

						w.If("!TryApplyShortFlag(sc, args[idx[0] + 1])", "return false;");
						w.Line("idx[0] += 2;");
						w.Line("continue;");
					}

					w.Line("Console.Error.WriteLine(\"Error: combined short flags (e.g. -abc) are not supported.\");");
					w.Return("false");
				}

				w.Line("Console.Error.WriteLine($\"Error: unexpected token '{a}'.\");");
				w.Return("false");
			}

			if (storeTypeFq is not null && storeFieldName is not null && members.Length > 0)
				EmitOptionsConstructAndStore(w, storeTypeFq, WithOuterValues(members, outerValues), storeFieldName, storeBestCtorParamOrder);
			w.Return("true");
		}

		w.Line();
	}

	/// <summary>The expression with the value given so far for each option, by long name. The innermost scope wins: it starts from the values of the scopes around it.</summary>
	private static Dictionary<string, string> OptionsValueExpressions(
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string StaticFieldName, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> chain
	)
	{
		var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var scope in chain)
		{
			foreach (var m in scope.FlatMembers)
				values[m.CliLongName] = scope.StaticFieldName + "." + m.SymbolName;
		}

		return values;
	}

	/// <summary>Makes a value that was given in an outer scope the default of the same option here.</summary>
	private static ImmutableArray<ParameterModel> WithOuterValues(ImmutableArray<ParameterModel> members, IReadOnlyDictionary<string, string>? outerValues) =>
		outerValues is null || outerValues.Count == 0
			? members
			: members.Select(
				m => outerValues.TryGetValue(m.CliLongName, out var value)
					? m with { IsRequired = false, UsesRuntimeDefault = false, DefaultValueLiteral = value }
					: m
			).ToImmutableArray();

	/// <summary>Emits <c>new T(...) { ... }</c>, which also sets <c>init</c> and <c>required</c> members.</summary>
	private static void EmitOptionsInstance(
		CodeWriter w,
		string target,
		string typeFq,
		ImmutableArray<ParameterModel> members,
		ImmutableArray<string>? ctorParamOrder,
		string localPrefix = ""
	)
	{
		var byName = members.ToDictionary(static m => m.SymbolName, StringComparer.OrdinalIgnoreCase);
		var ctorNames = ctorParamOrder ?? ImmutableArray<string>.Empty;
		var ctorArguments = string.Join(", ", ctorNames.Select(n => localPrefix + byName[n].LocalVarName));
		var rest = members.Where(m => !ctorNames.Contains(m.SymbolName, StringComparer.OrdinalIgnoreCase)).ToList();
		var instance = $"{target} = new {typeFq}({ctorArguments})";
		if (rest.Count == 0)
		{
			w.Line(instance + ";");
			return;
		}

		using (w.Block(instance, ";"))
		{
			foreach (var m in rest)
				w.Line($"{m.SymbolName} = {localPrefix}{m.LocalVarName},");
		}
	}

	/// <summary>
	/// After <see cref="EmitOptionsTryParse"/> parses flags into a <c>flags</c> dict, extract member values and
	/// construct the options instance, then store it in <paramref name="storeFieldName"/>.
	/// Injected just before <c>return true</c> of the parse method.
	/// </summary>
	private static void EmitOptionsConstructAndStore(
		CodeWriter w,
		string typeFq,
		ImmutableArray<ParameterModel> members,
		string storeFieldName,
		ImmutableArray<string>? bestCtorParamOrder
	)
	{
		var failure = new ParseFailure("return false");

		// For cross-assembly options types the property initializer syntax is not readable.
		// Instantiate the type once to capture all C# runtime defaults.
		var hasRtDefaults = members.Any(static m => m.UsesRuntimeDefault);
		if (hasRtDefaults)
			w.Line($"var __rt_default = new {typeFq}();");

		// Extract each member's value from the flags dict.
		foreach (var m in members)
		{
			if (m.Kind is not (ParameterKind.Flag or ParameterKind.EnvironmentOnly))
				continue;
			// Declare the local variable first (EmitParseAndAssign only assigns, does not declare).
			// For cross-assembly runtime-default properties, seed from the pre-created instance.
			var initializer = m.UsesRuntimeDefault && hasRtDefaults ? $"__rt_default.{m.SymbolName}" : GetCliInitializer(m);
			w.Line($"{GetCSharpCliType(m)} {m.LocalVarName} = {initializer};");
			// The command reads the variable: --help and completion must work without it.
			if (m.Kind == ParameterKind.EnvironmentOnly)
				continue;
			if (m.Special != BoolSpecialKind.None)
				EmitBoolFlagBinding(w, m, m.LocalVarName, null, failure);
			else
			{
				var text = ParamTemp(m, "text");
				var canOmitFlag = !m.IsRequired || m.DefaultValueLiteral is not null;
				if (canOmitFlag)
				{
					using (w.If($"flags.TryGetValue({Quote(m.CliLongName)}, out var {text}) && {text} is not null"))
						EmitParseAndAssign(w, m, text, m.LocalVarName, failure);
				}
				else
				{
					using (w.If($"!flags.TryGetValue({Quote(m.CliLongName)}, out var {text}) || {text} is null"))
					{
						w.Line($"Console.Error.WriteLine($\"Error: missing required flag --{Escape(m.CliLongName)}.\");");
						w.Return("false");
					}

					EmitParseAndAssign(w, m, text, m.LocalVarName, failure);
				}
			}
		}

		EmitOptionsInstance(w, storeFieldName, typeFq, members, bestCtorParamOrder);
	}

	private static void EmitIsMultiFlagPredicate(CodeWriter w, CommandModel cmd)
	{
		var names = cmd
			.Parameters
			.Where(static p => p is { IsCollection: true, Kind: ParameterKind.Flag } && p.CollectionSeparator is null)
			.Select(static p => Quote(p.CliLongName))
			.ToList();
		if (names.Count == 0)
			w.Line("bool IsMultiFlag(string name) => false;");
		else
			EmitSwitchPredicate(w, "bool IsMultiFlag(string name)", "name", names);
	}

	/// <summary>
	/// Emits local variable reconstruction for each options type in the injection chain.
	/// For every member: prefer the value from the command's <c>flags</c> dict (post-command flags),
	/// fall back to the pre-parsed static field (pre-command flags). This ensures flags work in
	/// either position: <c>myapp --verbose cmd</c> or <c>myapp cmd --verbose</c>.
	/// </summary>
	private static void EmitOptionsReconstructLocals(
		CodeWriter w,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string StaticFieldName, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> chain,
		string? environmentPrefix,
		ParseFailure failure
	)
	{
		if (chain.IsDefaultOrEmpty)
			return;

		var fallbackMap = OptionsValueExpressions(chain);

		// Track which member vars have already been emitted (across chain entries, to avoid re-declaration).
		var emittedTmpVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (var (typeFq, _, _, _, localVar, flatMembers, bestCtorParamOrder) in chain)
		{
			if (flatMembers.IsEmpty)
				continue;

			// Extract each member: command-level flags take precedence over pre-parsed static value.
			foreach (var m in flatMembers)
			{
				var fallback = fallbackMap.TryGetValue(m.CliLongName, out var fb) ? fb : "default";
				var tmpName = ParamTemp(m, "ropt");

				// Skip if already emitted by a parent type in the chain (inherited members appear in multiple flat lists).
				if (!emittedTmpVars.Add(tmpName))
					continue;
				if (m.Kind == ParameterKind.EnvironmentOnly)
				{
					w.Line($"{GetCSharpCliType(m)} {tmpName} = {fallback};");
					EmitEnvironmentOnlyBinding(w, m with { LocalVarName = tmpName }, tmpName, failure);
				}
				else if (m.Special != BoolSpecialKind.None)
				{
					w.Line($"{GetCSharpCliType(m)} {tmpName} = {fallback};");
					EmitBoolFlagBinding(w, m, tmpName, BoolFromEnvironmentCall(m, environmentPrefix), failure);
				}
				else
					EmitReparseOptionsMember(w, m, tmpName, fallback, environmentPrefix);
			}

			EmitOptionsInstance(w, "var " + localVar, typeFq, flatMembers, bestCtorParamOrder, "__ropt_");
		}
	}

	/// <summary>
	/// A value-typed options member: its text from the command's flags, else its environment variable, re-parsed over the
	/// pre-parsed static value. A value that doesn't parse keeps the static value; leading globals were already validated.
	/// </summary>
	private static void EmitReparseOptionsMember(CodeWriter w, ParameterModel m, string tmpName, string fallback, string? environmentPrefix)
	{
		var text = ParamTemp(m, "roptText");
		var parsed = ParamTemp(m, "roptParsed");
		w.Line($"flags.TryGetValue({Quote(m.CliLongName)}, out var {text});");
		if (ComputeEffectiveEnvVarName(m, environmentPrefix) is { } optEnvVar)
		{
			using (w.If($"{text} == null"))
				EmitEnvironmentFallback(w, m, optEnvVar, text, ParamTemp(m, "roptEnv"));
		}

		w.Line($"var {tmpName} = {fallback};");
		if (m.ScalarKind is CliScalarKind.Primitive or CliScalarKind.Parsable or CliScalarKind.ParsableNumber)
		{
			// Re-parse from text if present, keeping static value if not.
			string parseExpr;
			if (ParsedValueType(m) is { } valueType)
			{
				var cast = m.TypeName.EndsWith("?", StringComparison.Ordinal) ? $"({valueType}?)" : "";
				parseExpr = $"{ValueTryParse(m, valueType, text, parsed)} ? {cast}{parsed} : {tmpName}";
			}
			else
				parseExpr = m.TypeName is "string" or "string?" ? $"{text} ?? {tmpName}" : $"{text} != null ? {text} : {tmpName}";
			if (m.TypeName is "string" or "string?")
				w.Line($"{tmpName} = {parseExpr};");
			else
				w.Line($"if ({text} != null) {tmpName} = {parseExpr};");
		}
		else if (m.ScalarKind == CliScalarKind.Enum && m.EnumTypeFq is not null)
		{
			// Re-parse enum from command-trailing flags; null-guard required (TryGetValue out-var is string?).
			var evVar = ParamTemp(m, "ev_ropt");
			using (w.If($"{text} is not null"))
			{
				w.If(
					$"global::System.Enum.TryParse<{m.EnumTypeFq}>({text}, true, out var {evVar}) && global::System.Enum.IsDefined(typeof({m.EnumTypeFq}), {evVar})",
					$"{tmpName} = {evVar};"
				);
			}
		}
		else if (m.ScalarKind is CliScalarKind.FileInfo or CliScalarKind.DirectoryInfo)
		{
			var infoType = m.ScalarKind == CliScalarKind.FileInfo ? "global::System.IO.FileInfo" : "global::System.IO.DirectoryInfo";
			using (w.If($"{text} is not null"))
			{
				if (m.ExpandUserProfileBeforeBind)
				{
					var expanded = ParamTemp(m, "path_ropt");
					w.Line($"var {expanded} = global::Nullean.Argh.ArghPath.ExpandUserProfilePath({text});");
					w.Line($"{tmpName} = new {infoType}({expanded});");
				}
				else
					w.Line($"{tmpName} = new {infoType}({text});");
			}
		}
		else if (m.ScalarKind == CliScalarKind.FileSystemInfo)
			w.If($"{text} is not null", $"{tmpName} = {ToFileSystemInfo(m, text)};");
		else if (m.ScalarKind == CliScalarKind.Glob)
		{
			var globVar = ParamTemp(m, "glob_ropt");
			w.If(
				$"{text} is not null && global::Nullean.Argh.Glob.TryParse({text}, {GlobKindLiteral(m)}, out var {globVar}, out _)",
				$"{tmpName} = {globVar};"
			);
		}
		else if (m.ScalarKind == CliScalarKind.Uri)
		{
			var uriVar = ParamTemp(m, "uri_ropt");
			w.If(
				$"{text} is not null && global::System.Uri.TryCreate({text}, global::System.UriKind.RelativeOrAbsolute, out var {uriVar})",
				$"{tmpName} = {uriVar};"
			);
		}
		else if (m.ScalarKind == CliScalarKind.CustomParser && m.ParserTypeFq is not null)
		{
			var parserVar = ParamTemp(m, "parser_ropt");
			var pvVar = ParamTemp(m, "pv_ropt");
			using (w.If($"{text} is not null"))
			{
				w.Line($"{CustomParserLocalType(m)} {parserVar} = new {m.ParserTypeFq}();");
				w.If($"{parserVar}.TryParse({text}, {ParserOptionsExpr}, out var {pvVar})", $"{tmpName} = {pvVar};");
			}
		}
	}

	private static void EmitBindCollectionParameter(CodeWriter w, ParameterModel p, bool multiFlagsAvailable, ParseFailure failure)
	{
		var flagKey = Escape(p.CliLongName);
		var acc = ParamTemp(p, "acc");
		var element = ParamTemp(p, "ce");
		var elemModel = ForElementParsing(p);
		var missingRequired = $"Console.Error.WriteLine($\"Error: missing required flag --{flagKey}.\");";

		void AddElement()
		{
			EmitParseFromString(w, elemModel, p.CollectionSeparator is null ? "__raw" : "__part", element, outVarKeyword: true, failure);
			if (p.CollectionTargetIsSet)
			{
				using (w.If($"!{acc}.Add({element})"))
				{
					w.Line($"Console.Error.WriteLine($\"Error: duplicate value '{{{element}}}' for --{flagKey}.\");");
					w.Line(failure.Exit + ";");
				}
			}
			else
				w.Line($"{acc}.Add({element});");
		}

		if (p.CollectionSeparator is string sep)
		{
			var joined = ParamTemp(p, "joined");
			var missing = $"!flags.TryGetValue(\"{flagKey}\", out var {joined})";
			if (p.IsRequired)
				EmitParseError(w, missing, missingRequired, p, failure);
			else
				w.If(missing, $"{joined} = null;");

			using (w.If($"!string.IsNullOrEmpty({joined})"))
			{
				var sepLocal = ParamTemp(p, "sep");
				w.Line($"var {sepLocal} = {Quote(sep)};");
				// netstandard2.0 has only the array overload of Split, and its IsNullOrEmpty isn't annotated, hence the '!'.
				using (w.Foreach($"var __part in {joined}!.Split(new[] {{ {sepLocal} }}, StringSplitOptions.None)"))
				{
					w.Line("if (string.IsNullOrEmpty(__part)) continue;");
					AddElement();
				}
			}
		}
		else
		{
			if (!multiFlagsAvailable)
				return;

			var rawList = ParamTemp(p, "rawList");
			w.If($"!multiFlags.TryGetValue(\"{flagKey}\", out var {rawList})", $"{rawList} = new List<string>();");
			using (w.Foreach($"var __raw in {rawList}"))
				AddElement();
			if (p.IsRequired)
				EmitParseError(w, $"{acc}.Count == 0", missingRequired, p, failure);
		}

		var declType = p.FullDeclaredTypeFq ?? "object";
		// ImmutableArray<T> is a struct: a nullable one is Nullable<>, which is not a recognised shape, so it never takes the null path.
		var value = p.CollectionTargetIsArray
			? $"{acc}.ToArray()"
			: p.CollectionTargetIsImmutableArray ? $"global::System.Collections.Immutable.ImmutableArray.CreateRange({acc})" : acc;
		var useNullWhenUnset = !p.IsRequired && p.DeclaredNullableAnnotated;
		w.Line($"{declType} {p.LocalVarName} = {(useNullWhenUnset ? $"{acc}.Count == 0 ? null : {value}" : value)};");
	}

	/// <summary><c>head;</c>, or <c>head { A = a, … };</c> when there are object-initializer <paramref name="assignments"/>.</summary>
	private static void EmitObjectCreation(CodeWriter w, string head, IReadOnlyList<string> assignments)
	{
		if (assignments.Count == 0)
		{
			w.Line(head + ";");
			return;
		}

		using (w.Block(head, ";"))
		{
			foreach (var assignment in assignments)
				w.Line(assignment + ",");
		}
	}

	/// <summary>Builds an <c>[AsParameters]</c> object: constructor arguments, then init-only members.</summary>
	private static void EmitAsParametersCreation(CodeWriter w, string varName, string typeFq, IReadOnlyList<ParameterModel> group, string injectedValue)
	{
		string Value(ParameterModel p) => p.Kind == ParameterKind.Injected ? injectedValue : p.LocalVarName;

		var ctorArgs = string.Join(", ", group.Where(static p => !p.AsParametersUseInit).Select(Value));
		EmitObjectCreation(
			w,
			$"var {varName} = new {typeFq}({ctorArgs})",
			group.Where(static p => p.AsParametersUseInit).Select(p => $"{p.AsParametersClrName} = {Value(p)}").ToList()
		);
	}

	private static void EmitAsParametersConstruction(CodeWriter w, CommandModel cmd)
	{
		if (cmd.HandlerParamTypes.IsDefaultOrEmpty)
			return;

		foreach (var mp in cmd.HandlerParamTypes)
		{
			if (!mp.IsAsParameters)
				continue;

			var group = cmd.Parameters.Where(p => p.AsParametersOwnerParamName == mp.Name).OrderBy(p => p.AsParametersMemberOrder).ToArray();
			if (group.Length == 0)
				continue;

			var typeFq = group[0].AsParametersTypeFq;
			if (typeFq is null)
				continue;

			EmitAsParametersCreation(w, AsParametersConstructedVarName(mp.Name), typeFq, group, "ct");
		}
	}

	private static void EmitAsParametersConstructionForDto(CodeWriter w, CommandModel cmd)
	{
		var group = cmd.Parameters.Where(static p => p.AsParametersOwnerParamName is not null).OrderBy(static p => p.AsParametersMemberOrder).ToArray();
		if (group.Length == 0 || group[0].AsParametersTypeFq is not { } typeFq)
		{
			w.Return("false");
			return;
		}

		EmitAsParametersCreation(w, "__dto", typeFq, group, "default(global::System.Threading.CancellationToken)");
		w.Line("value = __dto;");
		EmitDtoRegisteredValidationAndReturn(w, group.Select(static p => new BoundMember(p.AsParametersClrName ?? p.SymbolName, p)).ToList());
	}

	/// <summary>Ends a DTO try-parse: runs the registered validator over <c>value</c> (errors already printed, like the built-in checks) and returns false when it fails.</summary>
	private static void EmitDtoRegisteredValidationAndReturn(CodeWriter w, List<BoundMember> members)
	{
		using (w.If($"global::Nullean.Argh.Validation.ArghValidation.HasValidators && !{RegisteredValidationCall("value", members, "out _")}"))
		{
			w.Line("value = null;");
			w.Return("false");
		}

		w.Line();
		w.Return("true");
	}

	private static void EmitOptionsDtoConstructionAndReturn(
		CodeWriter w,
		string typeFq,
		ImmutableArray<ParameterModel> members,
		ImmutableArray<string>? bestCtorParamOrder
	)
	{
		EmitOptionsInstance(w, "value", typeFq, members, bestCtorParamOrder);
		EmitDtoRegisteredValidationAndReturn(w, members.Select(static m => new BoundMember(m.SymbolName, m)).ToList());
	}

	private static string AsParametersConstructedVarName(string methodParameterName) => "__as_" + Naming.SanitizeIdentifier(methodParameterName);

	/// <summary>
	/// Checks the options members that a command binds, once the values given before and after the command and in environment
	/// variables are merged into the <c>__ropt_</c> locals. Same checks and errors as for method parameters.
	/// </summary>
	private static void EmitOptionsMemberValidation(
		CodeWriter w,
		CommandModel cmd,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string StaticFieldName, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> chain,
		ParseFailure failure
	)
	{
		if (chain.IsDefaultOrEmpty)
			return;
		var members = chain
			.SelectMany(static o => o.FlatMembers)
			.Where(static m => m.Kind != ParameterKind.Injected)
			.GroupBy(static m => m.LocalVarName, StringComparer.OrdinalIgnoreCase)
			.Select(static g => g.First() with { LocalVarName = ParamTemp(g.First(), "ropt") });
		EmitValidationChecks(w, cmd with { Parameters = members.ToImmutableArray() }, failure);
	}

	private static void EmitValidationChecks(CodeWriter w, CommandModel cmd, ParseFailure failure)
	{
		foreach (var p in cmd.Parameters)
		{
			if (p.Kind != ParameterKind.Injected && p.Kind != ParameterKind.OptionsInjected)
				EmitParameterValidation(w, new ValidationTarget(p, p.LocalVarName, failure.Exit, failure.FlagHelpMethod, failure.RunHint));
		}
	}

	private static void EmitParameterValidation(CodeWriter w, ValidationTarget t)
	{
		var p = t.P;
		var isGlob = IsGlobParameter(p);
		if (p.Validations.IsDefaultOrEmpty && !isGlob)
			return;

		if (isGlob)
			EmitGlobValidation(w, t);
		else if (p.IsCollection)
			EmitCollectionFilesystemValidation(w, t);

		foreach (var constraint in p.Validations)
		{
			// Glob constraints (kind, empty, match count, per-match filesystem checks) are handled by EmitGlobValidation.
			if (
				isGlob &&
				(IsCollectionFilesystemConstraint(constraint) || constraint is GlobKindConstraint or GlobAllowEmptyConstraint or GlobMatchCountConstraint)
			)
				continue;

			// Filesystem-path-family constraints on collections are handled per-element above
			// (varName is the whole list/array, not a single FileInfo/DirectoryInfo instance).
			if (p.IsCollection && IsCollectionFilesystemConstraint(constraint))
				continue;

			switch (constraint)
			{
				case RangeConstraint r:
					EmitRangeConstraintCheck(w, t, r);
					break;
				case TimeSpanRangeConstraint tsr:
					EmitTimeSpanRangeConstraintCheck(w, t, tsr);
					break;
				case CollectionCountConstraint cc:
					EmitCollectionCountConstraintCheck(w, t, cc);
					break;
				case StringLengthConstraint s:
					EmitStringLengthConstraintCheck(w, t, s);
					break;
				case RegexConstraint rx:
					EmitRegexConstraintCheck(w, t, rx);
					break;
				case AllowedValuesConstraint av:
					EmitAllowedValuesConstraintCheck(w, t, av);
					break;
				case DeniedValuesConstraint dv:
					EmitDeniedValuesConstraintCheck(w, t, dv);
					break;
				case EmailConstraint:
					EmitEmailConstraintCheck(w, t);
					break;
				case UrlConstraint:
					EmitUrlConstraintCheck(w, t);
					break;
				case UriSchemeConstraint us:
					EmitUriSchemeConstraintCheck(w, t, us);
					break;
				case RejectSymbolicLinksConstraint:
					EmitRejectSymbolicLinksConstraintCheck(w, t);
					break;
				case ExistingPathConstraint:
					EmitExistingPathConstraintCheck(w, t);
					break;
				case NonExistingPathConstraint:
					EmitNonExistingPathConstraintCheck(w, t);
					break;
				case FileExtensionsConstraint fe:
					EmitFileExtensionsConstraintCheck(w, t, fe);
					break;
			}
		}
	}

	/// <summary><c>Console.Error.WriteLine("Error: --name: <paramref name="message"/>");</c>, the message already escaped.</summary>
	private static string FlagErrorLine(ValidationTarget t, string message) => ErrorLine($"Error: {Escape(ErrorSubject(t))}: {message}");

	/// <summary>Like <see cref="FlagErrorLine"/> for a message that isn't escaped and may hold <see cref="CultureText"/>.</summary>
	private static string FlagErrorTextLine(ValidationTarget t, string message) =>
		$"Console.Error.WriteLine({HelpTextLiteral($"Error: {ErrorSubject(t)}: {message}")});";

	/// <summary>What a validation error names: the flag, or the variable of an environment-only option.</summary>
	private static string ErrorSubject(ValidationTarget t) => t.P.Kind == ParameterKind.EnvironmentOnly ? t.P.EnvVarName! : $"--{t.CliName}";

	/// <summary>
	/// Whether a check reads a value that may be unset: a nullable value type is read through <c>.Value</c> after a
	/// <c>.HasValue</c> guard, and an unset value passes.
	/// </summary>
	private static bool IsNullableValueTypeCheck(ParameterModel p) =>
		!p.IsRequired && p.Special == BoolSpecialKind.None &&
			(p.ScalarKind is CliScalarKind.Primitive or CliScalarKind.Parsable or CliScalarKind.ParsableNumber && p.TypeName.EndsWith(
				"?",
				StringComparison.Ordinal
			) || p is { ScalarKind: CliScalarKind.Enum, IsNullableAnnotated: true });

	/// <summary>Rejects a value below <paramref name="min"/> or above <paramref name="max"/>; null means no limit on that side, for at most one of them.</summary>
	private static void EmitOutsideRangeCheck(CodeWriter w, ValidationTarget t, string? min, string? max, string limits)
	{
		var isNullableValueType = IsNullableValueTypeCheck(t.P);
		var access = isNullableValueType ? $"{t.VarName}.Value" : t.VarName;
		var outside = string.Join(
			" || ",
			new[] { min is null ? null : $"{access} < {min}", max is null ? null : $"{access} > {max}" }.Where(static c => c is not null)
		);
		EmitValidationFailure(w, t, isNullableValueType ? $"{t.VarName}.HasValue && ({outside})" : outside, FlagErrorTextLine(t, $"value must be {limits}."));
	}

	/// <summary>
	/// For a reference type: <c>value != null &amp;&amp; </c> when it may be unset, and how the check reads it. <paramref name="bangRequired"/>
	/// puts <c>!</c> on a required value (a string, so the condition adds no null path the compiler would flag at the
	/// handler call); otherwise the <c>!</c> goes on an optional value, which the guard has already checked.
	/// </summary>
	private static (string NullGuard, string Access) ReferenceCheckAccess(ValidationTarget t, bool bangRequired) =>
		t.P.IsRequired ? ("", bangRequired ? t.VarName + "!" : t.VarName) : ($"{t.VarName} != null && ", bangRequired ? t.VarName : t.VarName + "!");

	private static void EmitRangeConstraintCheck(CodeWriter w, ValidationTarget t, RangeConstraint r) =>
		EmitOutsideRangeCheck(
			w,
			t,
			r.MinLiteral,
			r.MaxLiteral,
			r switch
			{
				{ MaxLiteral: null } => $"at least {r.MinHelpText}",
				{ MinLiteral: null } => $"at most {r.MaxHelpText}",
				_ => $"between {r.MinHelpText} and {r.MaxHelpText}",
			}
		);

	private static void EmitTimeSpanRangeConstraintCheck(CodeWriter w, ValidationTarget t, TimeSpanRangeConstraint tsr)
	{
		var tsMin = "__tsRangeMin_" + t.VarName;
		var tsMax = "__tsRangeMax_" + t.VarName;
		EmitValidationFailure(
			w,
			t,
			$"!global::Nullean.Argh.ArghTimeSpan.TryParse({tsr.MinLiteral}, out var {tsMin}) || !global::Nullean.Argh.ArghTimeSpan.TryParse({tsr.MaxLiteral}, out var {tsMax})",
			FlagErrorLine(t, "invalid TimeSpanRange bounds.")
		);
		EmitOutsideRangeCheck(w, t, tsMin, tsMax, $"between {tsr.MinLiteral.Trim('"')} and {tsr.MaxLiteral.Trim('"')}");
	}

	/// <summary>The condition and message for a minimum and/or maximum on a length or count.</summary>
	private static (string Condition, string Message) LengthLimit(string length, int? min, int? max, string? guard, string units)
	{
		if (min.HasValue && max.HasValue)
			return (guard is null
				? $"{length} < {min} || {length} > {max}"
				: $"{guard}({length} < {min} || {length} > {max})", $"between {min} and {max}{units}.");
		if (min.HasValue)
			return ($"{guard}{length} < {min}", $"at least {min}{units}.");
		return ($"{guard}{length} > {max}", $"at most {max}{units}.");
	}

	private static void EmitCollectionCountConstraintCheck(CodeWriter w, ValidationTarget t, CollectionCountConstraint cc)
	{
		var p = t.P;
		// IEnumerable<T> has no Count member; the value is a List<T> built by the parser, but Enumerable.Count is the honest way to ask.
		var lenExpr = p.CollectionTargetIsArray || p.CollectionTargetIsImmutableArray
			? $"{t.VarName}.Length"
			: p.CollectionTargetIsEnumerable ? $"global::System.Linq.Enumerable.Count({t.VarName})" : $"{t.VarName}.Count";
		var nullGuard = !p.IsRequired && p.DeclaredNullableAnnotated ? $"{t.VarName} != null && " : "";
		var (condition, limit) = LengthLimit(lenExpr, cc.Min, cc.Max, nullGuard, " items");
		var prefix = p.Kind == ParameterKind.Positional ? $"<{Escape(t.CliName)}>" : $"--{Escape(t.CliName)}";
		EmitValidationFailure(w, t, condition, ErrorLine($"Error: {prefix}: {Escape("must have " + limit)}"));
	}

	private static void EmitStringLengthConstraintCheck(CodeWriter w, ValidationTarget t, StringLengthConstraint s)
	{
		// For required non-nullable strings: access with ! to avoid introducing a null-path
		// in the condition (which would cause CS8604 at the handler call site).
		// For optional strings: wrap with a null guard.
		var (nullGuard, sv) = ReferenceCheckAccess(t, bangRequired: true);
		var (condition, limit) = LengthLimit($"{sv}.Length", s.Min, s.Max, nullGuard, " characters");
		EmitValidationFailure(w, t, condition, FlagErrorLine(t, Escape("value must be " + limit)));
	}

	private static void EmitRegexConstraintCheck(CodeWriter w, ValidationTarget t, RegexConstraint rx)
	{
		var (nullGuard, rv) = ReferenceCheckAccess(t, bangRequired: true);
		EmitValidationFailure(
			w,
			t,
			$"{nullGuard}!global::System.Text.RegularExpressions.Regex.IsMatch({rv}, @\"{EscapeVerbatimString(rx.Pattern)}\")",
			FlagErrorLine(t, $"value does not match required pattern {Escape(rx.Pattern)}.")
		);
	}

	/// <summary>
	/// The condition that <paramref name="t"/>'s value is (or, with <paramref name="negate"/>, isn't) one of
	/// <paramref name="values"/>, C# literals of its type: ordinal for strings, <c>.Equals</c> for floating-point numbers, where
	/// <c>NaN == NaN</c> is false, and <c>==</c> otherwise.
	/// </summary>
	private static string MembershipCondition(ValidationTarget t, IEnumerable<string> values, bool negate)
	{
		var join = negate ? " && " : " || ";
		var not = negate ? "!" : "";
		if (t.P.TypeName == "string")
		{
			var (nullGuard, access) = ReferenceCheckAccess(t, bangRequired: true);
			return $"{nullGuard}({string.Join(join, values.Select(v => $"{not}string.Equals({access}, {v}, global::System.StringComparison.Ordinal)"))})";
		}

		var isNullableValueType = IsNullableValueTypeCheck(t.P);
		var guard = isNullableValueType ? $"{t.VarName}.HasValue && " : "";
		var valueAccess = isNullableValueType ? $"{t.VarName}.Value" : t.VarName;
		var isFloatingPoint = t.P.TypeName.TrimEnd('?') is "double" or "float";
		return $"{guard}({string.Join(join, values.Select(v => not + (isFloatingPoint ? $"{valueAccess}.Equals({v})" : $"({valueAccess} == {v})")))})";
	}

	private static void EmitAllowedValuesConstraintCheck(CodeWriter w, ValidationTarget t, AllowedValuesConstraint av) =>
		EmitValidationFailure(
			w,
			t,
			MembershipCondition(t, av.Literals, negate: true),
			FlagErrorTextLine(t, $"value must be one of: {MembershipDisplay(t.P, av.Values, av.Literals)}.")
		);

	private static string MembershipDisplay(ParameterModel p, ImmutableArray<string> values, ImmutableArray<string> literals) =>
		string.Join(", ", ConstantsForHelp(p, values, literals));

	private static void EmitDeniedValuesConstraintCheck(CodeWriter w, ValidationTarget t, DeniedValuesConstraint dv) =>
		EmitValidationFailure(
			w,
			t,
			MembershipCondition(t, dv.Literals, negate: false),
			FlagErrorTextLine(t, $"value must not be: {MembershipDisplay(t.P, dv.Values, dv.Literals)}.")
		);

	private static void EmitEmailConstraintCheck(CodeWriter w, ValidationTarget t)
	{
		// Simple email check: at least one char, @, at least one char (DataAnnotations-compatible)
		var (nullGuard, ev) = ReferenceCheckAccess(t, bangRequired: true);
		EmitValidationFailure(
			w,
			t,
			$"{nullGuard}({ev}.IndexOf('@') < 1 || {ev}.IndexOf('@') == {ev}.Length - 1)",
			FlagErrorLine(t, "value is not a valid email address.")
		);
	}

	private static void EmitUrlConstraintCheck(CodeWriter w, ValidationTarget t)
	{
		// Validates absolute URL with http, https, or ftp scheme
		var v = t.VarName;
		var nullGuard = t.P.IsRequired ? "" : $"{v} != null && ";
		var check = CodeWriter.IndentLines(
			$"(global::System.Uri.TryCreate({v}, global::System.UriKind.Absolute, out var __urlCheck_{v}) &&\n" +
				$" (__urlCheck_{v}.Scheme == \"http\" || __urlCheck_{v}.Scheme == \"https\" || __urlCheck_{v}.Scheme == \"ftp\"))"
		);
		EmitValidationFailure(w, t, $"{nullGuard}!\n{check}", FlagErrorLine(t, "value is not a valid URL."));
	}

	private static void EmitUriSchemeConstraintCheck(CodeWriter w, ValidationTarget t, UriSchemeConstraint us)
	{
		// varName is a Uri? or Uri instance (already parsed)
		var (nullGuard, access) = ReferenceCheckAccess(t, bangRequired: false);
		var schemeChecks = us.Schemes.Select(s => $"{access}.Scheme == {Quote(s)}");
		EmitValidationFailure(
			w,
			t,
			$"{nullGuard}(!{access}.IsAbsoluteUri || !({string.Join(" || ", schemeChecks)}))",
			FlagErrorLine(t, $"URI scheme must be one of: {Escape(string.Join(", ", us.Schemes))}.")
		);
	}

	private static void EmitRejectSymbolicLinksConstraintCheck(CodeWriter w, ValidationTarget t)
	{
		var (nullGuard, access) = ReferenceCheckAccess(t, bangRequired: false);
		EmitValidationFailure(
			w,
			t,
			$"{nullGuard}global::Nullean.Argh.ArghIO.PathIsSymbolicOrReparsePoint({access}.FullName)",
			FlagErrorLine(t, "path must not be a symbolic link or reparse point.")
		);
	}

	/// <summary>The condition that an existing path of <paramref name="kind"/> isn't there, and what to say about it.</summary>
	private static (string Condition, string Message) PathMissing(CliScalarKind? kind, string info) => kind switch
	{
		CliScalarKind.FileSystemInfo =>
			($"!(global::System.IO.File.Exists({info}.FullName) || global::System.IO.Directory.Exists({info}.FullName))", "path does not exist."),
		CliScalarKind.DirectoryInfo => ($"!global::System.IO.Directory.Exists({info}.FullName)", "directory does not exist."),
		_ => ($"!global::System.IO.File.Exists({info}.FullName)", "file does not exist.")
	};

	private static void EmitExistingPathConstraintCheck(CodeWriter w, ValidationTarget t)
	{
		var (nullGuard, access) = ReferenceCheckAccess(t, bangRequired: false);
		var (missing, message) = PathMissing(t.P.ScalarKind, access);
		EmitValidationFailure(w, t, nullGuard + missing, FlagErrorLine(t, message));
	}

	private static void EmitNonExistingPathConstraintCheck(CodeWriter w, ValidationTarget t)
	{
		var (nullGuard, access) = ReferenceCheckAccess(t, bangRequired: false);
		EmitValidationFailure(
			w,
			t,
			$"{nullGuard}(global::System.IO.File.Exists({access}.FullName) || global::System.IO.Directory.Exists({access}.FullName))",
			FlagErrorLine(t, t.P.ScalarKind == CliScalarKind.FileInfo ? "path already exists or is occupied by a directory." : "path already exists.")
		);
	}

	/// <summary>The condition that a file's extension is none of <paramref name="extensions"/>, ignoring case.</summary>
	private static string FileExtensionMismatch(string fileExpr, IEnumerable<string> extensions) =>
		string.Join(
			" && ",
			extensions.Select(
				ext =>
					$"!string.Equals(global::System.IO.Path.GetExtension({fileExpr}.Name).TrimStart('.'), {Quote(ext)}, global::System.StringComparison.OrdinalIgnoreCase)"
			)
		);

	private static void EmitFileExtensionsConstraintCheck(CodeWriter w, ValidationTarget t, FileExtensionsConstraint fe)
	{
		// varName is a FileInfo? or FileInfo instance
		var (nullGuard, access) = ReferenceCheckAccess(t, bangRequired: false);
		EmitValidationFailure(
			w,
			t,
			$"{nullGuard}({FileExtensionMismatch(access, fe.Extensions)})",
			FlagErrorLine(t, $"extension must be one of: {Escape(string.Join(", ", fe.Extensions))}.")
		);
	}

	private static bool IsGlobParameter(ParameterModel p) =>
		p.ScalarKind == CliScalarKind.Glob || (p.IsCollection && p.ElementScalarKind == CliScalarKind.Glob);

	/// <summary>
	/// Expands every bound <c>Glob</c> (a scalar, or each element of a collection), fails when one matches nothing unless
	/// <c>[AllowEmpty]</c>, and applies the filesystem attributes and the match count to every match. Like the collection
	/// filesystem validation, all failures are collected and printed together before exiting once.
	/// </summary>
	private static void EmitGlobValidation(CodeWriter w, ValidationTarget t)
	{
		var p = t.P;
		var failuresVar = ParamTemp(p, "gf");
		var msgVar = ParamTemp(p, "gmsg");
		var globVar = ParamTemp(p, "gg");
		var matchesVar = ParamTemp(p, "gm");
		var itemVar = ParamTemp(p, "gx");
		var argToken = p.Kind == ParameterKind.Positional ? $"<{Escape(t.CliName)}>" : $"--{Escape(t.CliName)}";
		var allowEmpty = p.Validations.Any(static c => c is GlobAllowEmptyConstraint);
		// [MinLength] and [MaxLength] arrive as separate constraints; fold them into one range.
		var countConstraints = p.Validations.OfType<GlobMatchCountConstraint>().ToList();
		var min = countConstraints.Max(static c => c.Min);
		var max = countConstraints.Min(static c => c.Max);
		var fsConstraints = p.Validations.Where(IsCollectionFilesystemConstraint).ToList();

		string AddFailure(string message) => $"{failuresVar}.Add({itemVar}.FullName + \": {message}\");";

		void CheckMatch()
		{
			foreach (var c in fsConstraints)
			{
				switch (c)
				{
					case RejectSymbolicLinksConstraint:
						using (w.If($"global::Nullean.Argh.ArghIO.PathIsSymbolicOrReparsePoint({itemVar}.FullName)"))
						{
							w.Line(AddFailure("path must not be a symbolic link or reparse point."));
							w.Line("continue;");
						}

						break;
					case ExistingPathConstraint:
						w.Line($"{itemVar}.Refresh();");
						w.If($"!{itemVar}.Exists", AddFailure("path does not exist."));
						break;
					case FileExtensionsConstraint fe:
						w.If(
							FileExtensionMismatch(itemVar, fe.Extensions),
							AddFailure($"extension must be one of: {Escape(string.Join(", ", fe.Extensions))}.")
						);
						break;
				}
			}
		}

		void CheckGlob()
		{
			w.Line($"var {matchesVar} = {globVar}.Matches;");
			if (!allowEmpty)
				w.If($"{matchesVar}.Count == 0", $"{failuresVar}.Add({globVar}.DescribeNoMatch());");

			using (allowEmpty ? w.If($"{matchesVar}.Count > 0") : w.Else())
			{
				if ((min.HasValue || max.HasValue) && !p.IsCollection)
				{
					var (condition, limit) = LengthLimit($"{matchesVar}.Count", min, max, null, "");
					w.If(
						condition,
						$"{failuresVar}.Add(\"pattern '\" + {globVar}.Pattern + \"' produced \" + {matchesVar}.Count + \" match(es), expected {limit}\");"
					);
				}

				if (fsConstraints.Count > 0)
				{
					using (w.Foreach($"var {itemVar} in {matchesVar}"))
						CheckMatch();
				}
			}
		}

		w.Line($"var {failuresVar} = new List<string>();");
		if (p.IsCollection)
		{
			var guard = !p.IsRequired && p.DeclaredNullableAnnotated ? $"if ({t.VarName} != null) " : "";
			using (w.Block($"{guard}foreach (var {globVar} in {t.VarName})"))
				CheckGlob();
		}
		else
		{
			using (p.IsRequired ? w.Block() : w.If($"{t.VarName} != null"))
			{
				w.Line($"var {globVar} = {t.VarName}{(p.IsRequired ? "" : "!")};");
				CheckGlob();
			}
		}

		EmitCollectedFailures(w, t, failuresVar, msgVar, argToken);
	}

	/// <summary>Prints every collected failure, then the footer, and leaves.</summary>
	private static void EmitCollectedFailures(CodeWriter w, ValidationTarget t, string failuresVar, string msgVar, string argToken)
	{
		using (w.If($"{failuresVar}.Count > 0"))
		{
			w.Foreach($"var {msgVar} in {failuresVar}", $"Console.Error.WriteLine(\"Error: {argToken}: \" + {msgVar});");
			EmitValidationErrorFooter(w, t);
			w.Line(t.FailureExit + ";");
		}
	}

	private static bool IsCollectionFilesystemConstraint(ValidationConstraint c) =>
		c is ExistingPathConstraint or NonExistingPathConstraint or RejectSymbolicLinksConstraint or FileExtensionsConstraint;

	/// <summary>
	/// Collection-aware emission for the filesystem-path attribute family (<c>[Existing]</c>, <c>[NonExisting]</c>,
	/// <c>[RejectSymbolicLinks]</c>, <c>[FileExtensions]</c>) applied to a <c>List&lt;FileInfo&gt;</c>,
	/// <c>FileInfo[]</c>, <c>DirectoryInfo[]</c>, etc. — including variadic <c>[Argument]</c> collections.
	/// Unlike the scalar constraint switch above (which exits on the first violation), this loops over every
	/// element and collects every failing item before printing one error block and exiting once, so a user
	/// passing e.g. five files with two missing sees both, not just the first.
	/// </summary>
	private static void EmitCollectionFilesystemValidation(CodeWriter w, ValidationTarget t)
	{
		var p = t.P;
		var fsConstraints = p.Validations.Where(IsCollectionFilesystemConstraint).ToList();
		if (fsConstraints.Count == 0)
			return;

		var failuresVar = ParamTemp(p, "fsFailures");
		var itemVar = ParamTemp(p, "fsItem");
		var msgVar = ParamTemp(p, "fsMsg");
		var argToken = p.Kind == ParameterKind.Positional ? $"<{Escape(t.CliName)}>" : $"--{Escape(t.CliName)}";

		string AddFailure(string message) => $"{failuresVar}.Add({itemVar}.FullName + \": {message}\");";

		void CheckItems()
		{
			using (w.Foreach($"var {itemVar} in {t.VarName}"))
			{
				foreach (var c in fsConstraints)
				{
					switch (c)
					{
						case RejectSymbolicLinksConstraint:
							// Runs before existence/extension checks; a rejected symlink skips further checks for that item.
							using (w.If($"global::Nullean.Argh.ArghIO.PathIsSymbolicOrReparsePoint({itemVar}.FullName)"))
							{
								w.Line(AddFailure("path must not be a symbolic link or reparse point."));
								w.Line("continue;");
							}

							break;
						case ExistingPathConstraint:
							var (missing, message) = PathMissing(p.ElementScalarKind, itemVar);
							w.If(missing, AddFailure(message));
							break;
						case NonExistingPathConstraint:
							w.If(
								$"global::System.IO.File.Exists({itemVar}.FullName) || global::System.IO.Directory.Exists({itemVar}.FullName)",
								AddFailure("path already exists.")
							);
							break;
						case FileExtensionsConstraint fe:
							w.If(
								FileExtensionMismatch(itemVar, fe.Extensions),
								AddFailure($"extension must be one of: {Escape(string.Join(", ", fe.Extensions))}.")
							);
							break;
					}
				}
			}
		}

		w.Line($"var {failuresVar} = new List<string>();");
		if (!p.IsRequired && p.DeclaredNullableAnnotated)
		{
			using (w.If($"{t.VarName} != null"))
				CheckItems();
		}
		else
			CheckItems();

		EmitCollectedFailures(w, t, failuresVar, msgVar, argToken);
	}

	private static string EscapeVerbatimString(string s) => s.Replace("\"", "\"\"");

	private static void EmitCommandRunnerFuzzyFailHelper(
		CodeWriter w,
		CommandModel cmd,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string StaticFieldName, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> injectedOptions,
		string? flagHelpStdErrMethodName,
		string? parseFailureRunHint
	)
	{
		var flagParams = cmd.Parameters.Where(static p => IsEmittedFlagLike(p.Kind)).ToList();
		var runHint = parseFailureRunHint is null ? null : $"Console.Error.WriteLine({Quote(parseFailureRunHint)});";

		if (flagParams.Count > 0)
			w.Line(FlagFuzzyCandidates(flagParams));

		var parameters = injectedOptions.IsDefaultOrEmpty ? cmd.Parameters : cmd.Parameters.Concat(injectedOptions.SelectMany(static o => o.FlatMembers));
		using (w.Block("int FailUnknownLongOption(string flagName)"))
			EmitUnknownLongOptionBody(w, parameters, flagParams.Count > 0, flagHelpStdErrMethodName, runHint, "2");

		w.Line();
	}
}
