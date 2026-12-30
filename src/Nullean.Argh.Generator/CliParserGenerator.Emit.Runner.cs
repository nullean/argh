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
	private static string? ComputeEffectiveEnvVarName(ParameterModel p, string? environmentPrefix)
	{
		// Union selectors and their case flags are bound from the command line only.
		if (p.ScalarKind == CliScalarKind.Union || p.IsUnionCaseProp)
			return null;
		if (!string.IsNullOrEmpty(p.EnvVarName))
			return p.EnvVarName;
		if (!string.IsNullOrEmpty(environmentPrefix) && p.Kind == ParameterKind.Flag)
		{
			// "--my-flag" → strip leading "--", replace "-" with "_", uppercase, prepend prefix
			var flagName = p.CliLongName.TrimStart('-').Replace('-', '_').ToUpperInvariant();
			return environmentPrefix + flagName;
		}
		return null;
	}

	private static void EmitCommandRunner(
		CodeWriter w,
		CommandModel cmd,
		ImmutableArray<GlobalMiddlewareRegistration> globalMiddleware,
		bool emitDtoTryParse = false,
		bool dtoLenient = false,
		string? dtoMethodName = null,
		string? dtoResultTypeFq = null,
		string? dtoOptionsTypeFq = null,
		ImmutableArray<string>? dtoOptionsBestCtorParamOrder = null,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> injectedOptions =
			default,
		string? entryAssemblyName = null,
		string? environmentPrefix = null
	)
	{
		var anyRepeatedCollection = cmd.Parameters.Any(static p => p is { IsCollection: true, Kind: ParameterKind.Flag } && p.CollectionSeparator is null);

		var failureExit = emitDtoTryParse ? "return false" : "return 2";
		var helpMethodName = emitDtoTryParse ? null : HelpPrinterMethodForCommand(cmd);
		var flagHelpStdErrMethodName = emitDtoTryParse || cmd.IsRootDefault ? null : $"PrintHelp_{cmd.RunMethodName}_Flag_ToStdErr";
		string? parseFailureRunHint = null;
		if (!emitDtoTryParse && entryAssemblyName is not null && !string.IsNullOrEmpty(cmd.CommandName))
		{
			var route = cmd.IsRootDefault ? cmd.RoutePrefix.AsEnumerable() : cmd.RoutePrefix.Append(cmd.CommandName);
			parseFailureRunHint = $"Run '{Escape(string.Join(" ", route.Prepend(entryAssemblyName)))} --help' for usage.";
		}

		var failure = new ParseFailure(failureExit, helpMethodName, flagHelpStdErrMethodName, parseFailureRunHint);
		var exit = failureExit + ";";

		string SetFlag(string value) => anyRepeatedCollection ? $"SetFlag(flagName, {value});" : $"flags[flagName] = {value};";

		string header;
		if (emitDtoTryParse)
		{
			if (dtoMethodName is null || dtoResultTypeFq is null)
				throw new InvalidOperationException("DTO try-parse requires method name and result type.");
			header = $"internal static bool {dtoMethodName}(string[] args, out {dtoResultTypeFq}? value)";
		}
		else
			header = $"private static async Task<int> {cmd.RunMethodName}(string[] args, CancellationToken ct)";

		using (w.Block(header))
		{
			if (emitDtoTryParse)
				w.Line("value = null;");
			else
			{
				using (w.For("var i = 0; i < args.Length && args[i] != \"--\"; i++"))
				{
					using (w.If("args[i] == \"--help\" || args[i] == \"-h\""))
					{
						w.Line($"{helpMethodName}();");
						w.Return("0");
					}
				}

				w.Line();
			}

			EmitCliValueDeclarations(w, cmd, dtoOptionsTypeFq);

			w.Line("var flags = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);");
			if (anyRepeatedCollection)
			{
				w.Line("var multiFlags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);");
				EmitIsMultiFlagPredicate(w, cmd);
				using (w.Block("void SetFlag(string name, string? value)"))
				{
					using (w.If("IsMultiFlag(name)"))
					{
						w.Line("if (value is null) return;");
						w.Line("if (!multiFlags.TryGetValue(name, out var list)) { list = new List<string>(); multiFlags[name] = list; }");
						w.Line("list.Add(value);");
						w.Line("return;");
					}

					w.Line("flags[name] = value;");
				}
			}

			w.Line("var positionals = new List<string>();");
			EmitBoolSwitchNames(w, cmd);
			EmitCanonFlagNameMethod(w, cmd);
			EmitShortFlagMethods(
				w,
				cmd,
				multiFlagsAvailable: anyRepeatedCollection,
				emitDtoTryParse || parseFailureRunHint is null ? null : ErrorLine(parseFailureRunHint)
			);
			EmitKnownNonBoolFlagNames(w, cmd);
			if (!emitDtoTryParse)
				EmitCommandRunnerFuzzyFailHelper(w, cmd, injectedOptions, flagHelpStdErrMethodName, parseFailureRunHint);
			using (w.For("var i = 0; i < args.Length;"))
			{
				w.Line("var a = args[i];");
				using (w.If("a == \"--\""))
				{
					w.Line("for (i++; i < args.Length; i++) positionals.Add(args[i]);");
					w.Line("break;");
				}

				using (w.If("a.StartsWith(\"--\", StringComparison.Ordinal)"))
				{
					w.Line("var eq = a.IndexOf('=');");
					using (w.If("eq >= 0"))
					{
						w.Line("var flagName = CanonFlagName(a.Substring(2, eq - 2));");
						w.Line("var flagValue = a.Substring(eq + 1);");
						const string unknownFlag = "!IsBoolSwitchName(flagName) && !IsKnownNonBoolFlagName(flagName)";
						if (emitDtoTryParse && !dtoLenient)
						{
							using (w.If(unknownFlag))
							{
								w.Line(UnknownLongOptionError);
								w.Line(exit);
							}
						}
						else if (!emitDtoTryParse)
							w.If(unknownFlag, "return FailUnknownLongOption(flagName);");

						w.Line(SetFlag("flagValue"));
						w.Line("i++;");
					}

					using (w.Else())
					{
						w.Line("var flagName = CanonFlagName(a.Substring(2));");
						using (w.If("IsBoolSwitchName(flagName)"))
						{
							// A bare switch has no value, unlike --flag=true: --no-flag=true is an error.
							w.Line("flags[flagName] = null;");
							w.Line("i++;");
						}

						using (w.Else())
						{
							if (emitDtoTryParse && dtoLenient)
							{
								using (w.If("!IsKnownNonBoolFlagName(flagName)"))
								{
									w.If("i + 1 < args.Length && !args[i + 1].StartsWith(\"-\", StringComparison.Ordinal)", "i += 2;");
									w.Else("i++;");
									w.Line("continue;");
								}
							}
							else if (emitDtoTryParse)
							{
								using (w.If("!IsKnownNonBoolFlagName(flagName)"))
								{
									w.Line(UnknownLongOptionError);
									w.Line(exit);
								}
							}
							else
								w.If("!IsKnownNonBoolFlagName(flagName)", "return FailUnknownLongOption(flagName);");

							using (w.If("i + 1 >= args.Length"))
							{
								w.Line("Console.Error.WriteLine($\"Error: missing value for flag --{flagName}.\");");
								if (flagHelpStdErrMethodName is not null)
								{
									w.Line("Console.Error.WriteLine();");
									w.Line($"{flagHelpStdErrMethodName}(flagName);");
									w.Line("Console.Error.WriteLine();");
									if (parseFailureRunHint is not null)
										w.Line(ErrorLine(parseFailureRunHint));
								}
								else if (helpMethodName is not null)
									w.Line($"{helpMethodName}();");
								w.Line(exit);
							}

							w.Line(SetFlag("args[i + 1]"));
							w.Line("i += 2;");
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
						using (w.If("shortKey.Length != 1"))
						{
							w.Line("Console.Error.WriteLine(\"Error: short options must be a single letter (e.g. -e=value).\");");
							if (helpMethodName is not null)
								w.Line($"{helpMethodName}();");
							w.Line(exit);
						}

						if (emitDtoTryParse && dtoLenient)
							w.Line("TryApplyShortFlag(shortKey[0], a.Substring(eqs + 1));");
						else
							w.If("!TryApplyShortFlag(shortKey[0], a.Substring(eqs + 1))", exit);
						w.Line("i++;");
						w.Line("continue;");
					}

					using (w.If("a.Length == 2"))
					{
						w.Line("var sc = a[1];");
						using (w.If("IsShortBoolChar(sc)"))
						{
							w.If("!TryApplyShortFlag(sc, \"true\")", exit);
							w.Line("i++;");
							w.Line("continue;");
						}

						if (emitDtoTryParse && dtoLenient)
						{
							// lenient: skip unknown value-taking short flags using same heuristic as long flags
							using (w.If("i + 1 < args.Length && !args[i + 1].StartsWith(\"-\", StringComparison.Ordinal)"))
							{
								w.Line("TryApplyShortFlag(sc, args[i + 1]);");
								w.Line("i += 2;");
							}

							using (w.Else())
							{
								w.Line("TryApplyShortFlag(sc, \"true\");");
								w.Line("i++;");
							}

							w.Line("continue;");
						}
						else
						{
							EmitUnknownShortFlagCheck(w, cmd, exit);
							using (w.If("i + 1 >= args.Length"))
							{
								w.Line("Console.Error.WriteLine($\"Error: missing value for short flag '-{sc}'.\");");
								if (helpMethodName is not null)
									w.Line($"{helpMethodName}();");
								w.Line(exit);
							}

							w.If("!TryApplyShortFlag(sc, args[i + 1])", exit);
							w.Line("i += 2;");
							w.Line("continue;");
						}
					}

					w.Line("Console.Error.WriteLine(\"Error: combined short flags (e.g. -abc) are not supported.\");");
					if (helpMethodName is not null)
						w.Line($"{helpMethodName}();");
					w.Line(exit);
				}

				w.Line("positionals.Add(a);");
				w.Line("i++;");
			}

			w.Line();
			if (!injectedOptions.IsDefaultOrEmpty && injectedOptions.Any(static o => !o.FlatMembers.IsEmpty))
				w.Line(AddGivenOptions);

			foreach (var p in cmd.Parameters)
			{
				if (p.Kind is ParameterKind.Injected or ParameterKind.OptionsInjected or ParameterKind.Positional)
					continue;

				if (p.Kind == ParameterKind.EnvironmentOnly)
				{
					EmitEnvironmentOnlyBinding(w, p, p.LocalVarName, failure);
					continue;
				}

				if (p.Special != BoolSpecialKind.None)
				{
					EmitBoolFlagBinding(w, p, p.LocalVarName, BoolFromEnvironmentCall(p, environmentPrefix), failure);
					continue;
				}

				if (p.ScalarKind == CliScalarKind.Union && !p.UnionIsArgument)
				{
					EmitUnionFlagAssembly(w, p, failure);
					continue;
				}

				if (p.IsCollection && p.Kind == ParameterKind.Flag)
				{
					EmitBindCollectionParameter(w, p, environmentPrefix, anyRepeatedCollection, failure);
					continue;
				}

				EmitValueFlagBinding(w, p, environmentPrefix, failure);
			}

			var posIndex = 0;
			foreach (var p in cmd.Parameters)
			{
				if (p.Kind != ParameterKind.Positional)
					continue;

				if (p.IsVariadic)
				{
					EmitVariadicPositionalParse(w, p, posIndex, environmentPrefix, failure);
					posIndex++;
					continue;
				}

				// Union [Argument] mode: case name is the positional; case props come from flags
				if (p.ScalarKind == CliScalarKind.Union && p.UnionIsArgument)
				{
					EmitUnionArgumentAssembly(w, p, posIndex, failure);
					posIndex++;
					continue;
				}

				var text = $"positionals[{posIndex}]";
				var missing = $"positionals.Count <= {posIndex}";
				if (ComputeEffectiveEnvVarName(p, environmentPrefix) is { } variable)
				{
					w.Line($"var {ParamTemp(p, "text")} = positionals.Count > {posIndex} ? {text} : {ReadEnvironment(p, variable)};");
					text = ParamTemp(p, "text");
					missing = text + " is null";
				}

				if (p.IsRequired)
				{
					EmitParseError(w, missing, ErrorLine($"Error: missing required argument {Escape(ErrorSubject(p))}."), p, failure);
					EmitParseFromString(w, p, text, p.LocalVarName, outVarKeyword: false, failure);
				}
				else
				{
					w.If(missing, $"{p.LocalVarName} = {p.DefaultValueLiteral ?? "default!"};");
					using (w.Else())
						EmitParseFromString(w, p, text, p.LocalVarName, outVarKeyword: false, failure);
				}

				posIndex++;
			}

			if (emitDtoTryParse)
			{
				EmitValidationChecks(w, cmd, failure);
				if (dtoOptionsTypeFq is not null)
					EmitOptionsDtoConstructionAndReturn(w, dtoOptionsTypeFq, cmd.Parameters, dtoOptionsBestCtorParamOrder);
				else
					EmitAsParametersConstructionForDto(w, cmd);
			}
			else
			{
				// A variadic positional takes everything that is left; otherwise a token past the last declared
				// positional would be dropped and the command would report success for input it never read.
				// Not for the standalone DTO TryParseArgh above: it is handed the whole command line, command
				// path included, and stays tolerant.
				if (!cmd.Parameters.Any(static p => p.Kind == ParameterKind.Positional && p.IsVariadic))
				{
					using (w.If($"positionals.Count > {posIndex}"))
					{
						w.Line($"Console.Error.WriteLine($\"Error: unexpected argument '{{positionals[{posIndex}]}}'.\");");
						if (failure.HelpMethod is not null)
							w.Line($"{failure.HelpMethod}();");
						w.Line($"{failure.Exit};");
					}
				}

				EmitCommandInvocationTail(w, cmd, globalMiddleware, injectedOptions, environmentPrefix, failure);
			}
		}

		w.Line();
	}

	/// <summary>
	/// Binds a flag that takes one value: from the command line, then its environment variable, else its default. A required
	/// flag with neither is an error.
	/// </summary>
	private static void EmitValueFlagBinding(CodeWriter w, ParameterModel p, string? environmentPrefix, ParseFailure failure)
	{
		var flagKey = Escape(p.CliLongName);
		var text = ParamTemp(p, "text");
		var effectiveEnvVar = ComputeEffectiveEnvVarName(p, environmentPrefix);
		var missingRequired = $"Console.Error.WriteLine($\"Error: missing required flag --{flagKey}.\");";
		using (w.If($"!flags.TryGetValue(\"{flagKey}\", out var {text})"))
		{
			if (effectiveEnvVar != null)
				EmitEnvironmentFallback(w, p, effectiveEnvVar, text);
			if (p.IsRequired)
			{
				if (effectiveEnvVar != null)
					EmitParseError(w, $"{text} == null", missingRequired, p, failure);
				else
				{
					w.Line(missingRequired);
					EmitAfterCliParseErrorHelp(w, p, failure);
					w.Line(failure.Exit + ";");
				}
			}
			else if (effectiveEnvVar == null)
				w.Line($"{text} = null;");
		}

		EmitParseAndAssign(w, p, text, p.LocalVarName, failure);
	}

	/// <summary>Reads the flag's environment variable into <paramref name="text"/> when the command line left it out.</summary>
	private static void EmitEnvironmentFallback(CodeWriter w, ParameterModel p, string envVar, string text)
	{
		w.Line($"{text} = {ReadEnvironment(p, envVar)};");
	}

	/// <summary>The value of the parameter's environment variable, null when it's unset.</summary>
	private static string ReadEnvironment(ParameterModel p, string envVar) =>
		$"global::Nullean.Argh.Runtime.ArghEnvironment.Read({Quote(envVar)}, {BoolLiteral(p.EnvTreatEmptyAsUnset)})";

	/// <summary>
	/// After binding: validation, the options locals, the handler instance, then the call, straight or through the
	/// middleware pipeline.
	/// </summary>
	private static void EmitCommandInvocationTail(
		CodeWriter w,
		CommandModel cmd,
		ImmutableArray<GlobalMiddlewareRegistration> globalMiddleware,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> injectedOptions,
		string? environmentPrefix,
		ParseFailure failure
	)
	{
		EmitAsParametersConstruction(w, cmd);

		EmitValidationChecks(w, cmd, failure);

		EmitOptionsBinding(w, injectedOptions, environmentPrefix, failure);
		EmitOptionsMemberValidation(w, cmd, injectedOptions, failure);
		if (!injectedOptions.IsDefaultOrEmpty)
		{
			w.Line($"ArghServices.Options = new object[] {{ {string.Join(", ", injectedOptions.Select(static o => o.LocalVarName))} }};");
		}
		EmitRegisteredValidation(w, cmd, injectedOptions, failure);

		if (cmd.RequiresInstance)
		{
			// Try to construct from options-injected ctor parameters before falling back to DI or parameterless ctor.
			string? optionsCtorArgs = null;
			if (!injectedOptions.IsDefaultOrEmpty && !cmd.ContainingTypeCtorParams.IsDefaultOrEmpty)
			{
				var ctorParams = cmd.ContainingTypeCtorParams;
				if (ctorParams.Length > 0)
				{
					var ctorArgs = new List<string>();
					var allResolved = true;
					foreach (var (_, cpMetaName) in ctorParams)
					{
						// Exact match first, then most-derived (from end of chain); use LocalVarName (reconstructed)
						string? bestLocal = null;
						foreach (var o in injectedOptions)
							if (o.TypeMetadataName == cpMetaName)
							{
								bestLocal = o.LocalVarName;
								break;
							}
						if (bestLocal is null)
							for (var _i = injectedOptions.Length - 1; _i >= 0; _i--)
								if (injectedOptions[_i].AllBaseTypeMetadataNames.Contains(cpMetaName))
								{
									bestLocal = injectedOptions[_i].LocalVarName;
									break;
								}
						if (bestLocal is null)
						{
							allResolved = false;
							break;
						}
						ctorArgs.Add(bestLocal);
					}
					if (allResolved)
						optionsCtorArgs = string.Join(", ", ctorArgs);
				}
			}

			var fallback = optionsCtorArgs is not null
				? $"new {cmd.ContainingTypeFq}({optionsCtorArgs})"
				: cmd.ContainingTypeHasParameterlessCtor
					? $"new {cmd.ContainingTypeFq}()"
					: "throw new global::System.InvalidOperationException(\"Register the command type in DI for hosted execution, or add a public parameterless constructor for standalone CLI.\")";
			w.Line($"var __cmdHandler = (ArghServices.ServiceProvider?.GetService(typeof({cmd.ContainingTypeFq})) as {cmd.ContainingTypeFq}) ?? {fallback};");
			w.Line();
		}

		w.Line();
		var useMiddleware = globalMiddleware.Length > 0 || cmd.CommandMiddlewareData.Length > 0;
		if (!useMiddleware)
		{
			EmitInvocation(w, cmd, injectedOptions: injectedOptions);
			return;
		}

		EmitCommandPathLiteral(w, cmd);
		EmitCommandArguments(w, cmd, injectedOptions);
		w.Line("var ctx = new CommandContext(commandPath, args, ct, __arguments);");
		if (failure.FlagHelpMethod is not null || failure.RunHint is not null)
		{
			using (w.Block("ctx.UsageFooter = __flag =>", ";"))
			{
				if (failure.FlagHelpMethod is not null)
				{
					using (w.If("__flag is not null"))
					{
						w.Line("Console.Error.WriteLine();");
						w.Line($"{failure.FlagHelpMethod}(__flag);");
						w.Line("Console.Error.WriteLine();");
					}
				}

				if (failure.RunHint is not null)
					w.Line(ErrorLine(failure.RunHint));
			}
		}

		using (w.Block("CommandMiddlewareDelegate next = async c =>", ";"))
			EmitInvocation(w, cmd, "c.CancellationToken", "c", injectedOptions: injectedOptions);
		var middleware = new List<(string TypeFq, bool HasParameterlessCtor)>();
		for (var i = cmd.CommandMiddlewareData.Length - 1; i >= 0; i--)
			middleware.Add(cmd.CommandMiddlewareData[i]);
		for (var i = globalMiddleware.Length - 1; i >= 0; i--)
			middleware.Add((globalMiddleware[i].TypeFq, globalMiddleware[i].HasParameterlessCtor));
		for (var cap = 0; cap < middleware.Count; cap++)
		{
			var name = "__cap" + cap;
			w.Line($"var {name} = next;");
			w.Line($"next = async c => await {DiResolveOrNew(middleware[cap].TypeFq, middleware[cap].HasParameterlessCtor)}.InvokeAsync(c, {name});");
		}

		w.Line("await next(ctx).ConfigureAwait(false);");
		w.Return("ctx.ExitCode");
	}

	/// <summary>The bound option objects a handler receives: [AsParameters] objects and injected options, each with its local variable and member-to-flag pairs.</summary>
	private static List<(string Name, string VarName, List<BoundMember> Flags)> EnumerateBoundObjects(
		CommandModel cmd,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> injectedOptions
	)
	{
		var result = new List<(string, string, List<BoundMember>)>();
		if (!cmd.HandlerParamTypes.IsDefaultOrEmpty)
		{
			foreach (var mp in cmd.HandlerParamTypes)
			{
				if (!mp.IsAsParameters)
					continue;
				var group = cmd
					.Parameters
					.Where(p => p.AsParametersOwnerParamName == mp.Name && p.AsParametersClrName is not null && p.Kind != ParameterKind.Injected)
					.ToArray();
				if (group.Length == 0)
					continue;
				result.Add((mp.Name, AsParametersConstructedVarName(mp.Name), group.Select(static p => new BoundMember(p.AsParametersClrName!, p)).ToList()));
			}
		}

		if (!injectedOptions.IsDefaultOrEmpty)
		{
			foreach (var o in injectedOptions)
				result.Add(
					(o.TypeMetadataName, o.LocalVarName, o
						.FlatMembers
						.Where(static m => m.Kind != ParameterKind.Injected)
						.Select(static m => new BoundMember(m.SymbolName, m))
						.ToList())
				);
		}

		return result;
	}

	/// <summary>A member of a bound object, and the option that sets it.</summary>
	private sealed record BoundMember(string Name, ParameterModel Option);

	private static string MemberFlagsLiteral(List<BoundMember> members) =>
		MemberNamesLiteral(members.Where(static m => m.Option.Kind != ParameterKind.EnvironmentOnly).Select(static m => (m.Name, m.Option.CliLongName)));

	private static string MemberNamesLiteral(IEnumerable<(string Member, string Name)> names)
	{
		var sb = new StringBuilder("new global::System.Collections.Generic.Dictionary<string, string> { ");
		foreach (var (member, name) in names)
			sb.Append($"[\"{Escape(member)}\"] = \"{Escape(name)}\", ");
		return sb.Append('}').ToString();
	}

	/// <summary>The call that runs the registered validator over <paramref name="value"/>; its errors name a member's flag, argument or environment variable.</summary>
	private static string RegisteredValidationCall(string value, List<BoundMember> members, string outFlag)
	{
		var flags = members.Where(static m => m.Option.Kind != ParameterKind.Positional).ToList();
		var others = members.Where(static m => m.Option.Kind is ParameterKind.EnvironmentOnly or ParameterKind.Positional).ToList();
		var names = others.Count == 0 ? "" : MemberNamesLiteral(others.Select(static m => (m.Name, ErrorSubject(m.Option)))) + ", ";
		return $"global::Nullean.Argh.Validation.ArghValidation.Validate({value}, {MemberFlagsLiteral(flags)}, {names}{outFlag})";
	}

	/// <summary>Emits <c>__arguments</c>: the bound objects with their member-to-flag map, for <c>CommandContext.Arguments</c>.</summary>
	private static void EmitCommandArguments(
		CodeWriter w,
		CommandModel cmd,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> injectedOptions
	)
	{
		w.Line("var __arguments = new global::System.Collections.Generic.List<CommandArgument>();");
		foreach (var (name, varName, flags) in EnumerateBoundObjects(cmd, injectedOptions))
			w.Line($"__arguments.Add(new CommandArgument({Quote(name)}, {varName}, {MemberFlagsLiteral(flags)}));");
	}

	/// <summary>Runs registered <c>ArghValidation</c> validators over each bound object; on failure prints the flag's help rows and the run hint, then exits like a built-in check.</summary>
	private static void EmitRegisteredValidation(
		CodeWriter w,
		CommandModel cmd,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> injectedOptions,
		ParseFailure failure
	)
	{
		var bound = EnumerateBoundObjects(cmd, injectedOptions);
		if (bound.Count == 0)
			return;
		using (w.If("global::Nullean.Argh.Validation.ArghValidation.HasValidators"))
		{
			w.Line("string? __badFlag = null;");
			w.Line("var __valid = true;");
			foreach (var (_, varName, flags) in bound)
			{
				w.Line($"__valid &= {RegisteredValidationCall(varName, flags, $"out var __f_{varName}")};");
				w.Line($"__badFlag ??= __f_{varName};");
			}

			using (w.If("!__valid"))
			{
				if (failure.FlagHelpMethod is not null)
				{
					using (w.If("__badFlag is not null"))
					{
						w.Line("Console.Error.WriteLine();");
						w.Line($"{failure.FlagHelpMethod}(__badFlag);");
						w.Line("Console.Error.WriteLine();");
					}
				}

				if (failure.RunHint is not null)
					w.Line(ErrorLine(failure.RunHint));
				w.Line(failure.Exit + ";");
			}
		}

		w.Line();
	}

	private static void EmitCommandPathLiteral(CodeWriter w, CommandModel cmd) =>
		w.Line($"var commandPath = {InlineStringArray(cmd.RoutePrefix.Append(cmd.CommandName))};");

	private static void EmitCliValueDeclarations(CodeWriter w, CommandModel cmd, string? rtDefaultTypeFq = null)
	{
		// For cross-assembly options types, seed non-nullable properties from a runtime instance.
		// rtDefaultTypeFq covers UseGlobalOptions / UseNamespaceOptions DTO paths.
		// AsParametersTypeFq covers [AsParameters] init-property paths from cross-assembly types.
		var hasRtDefaults = rtDefaultTypeFq is not null && cmd.Parameters.Any(static p => p.UsesRuntimeDefault);
		if (hasRtDefaults)
			w.Line($"var __rt_default = new {rtDefaultTypeFq}();");

		// Emit one runtime-default instance per unique cross-assembly [AsParameters] type.
		var asParamsRtTypes = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var p in cmd.Parameters)
		{
			if (!p.UsesRuntimeDefault || p.AsParametersTypeFq is null)
				continue;
			if (asParamsRtTypes.ContainsKey(p.AsParametersTypeFq))
				continue;
			var suffix = DtoMethodSuffix(p.AsParametersTypeFq);
			asParamsRtTypes[p.AsParametersTypeFq] = suffix;
			w.Line($"var __rt_default_{suffix} = new {p.AsParametersTypeFq}();");
		}

		foreach (var p in cmd.Parameters)
		{
			if (p.Kind == ParameterKind.Injected || p.Kind == ParameterKind.OptionsInjected)
				continue;

			// Union params are declared and assembled post-loop; skip here
			if (p.ScalarKind == CliScalarKind.Union)
				continue;

			if (p.IsCollection && p.Kind == ParameterKind.Flag)
			{
				var accType = p.CollectionTargetIsSet ? "global::System.Collections.Generic.HashSet" : "global::System.Collections.Generic.List";
				w.Line($"var {ParamTemp(p, "acc")} = new {accType}<{GetElementCSharpFq(p)}>();");
				continue;
			}

			string initializer;
			if (p.UsesRuntimeDefault)
			{
				if (hasRtDefaults && rtDefaultTypeFq is not null)
					initializer = $"__rt_default.{p.SymbolName}";
				else if (p.AsParametersTypeFq is not null && asParamsRtTypes.TryGetValue(p.AsParametersTypeFq, out var asParamsSuffix))
					initializer = $"__rt_default_{asParamsSuffix}.{p.SymbolName}";
				else
					initializer = GetCliInitializer(p);
			}
			else
				initializer = GetCliInitializer(p);

			w.Line($"{GetCSharpCliType(p)} {p.LocalVarName} = {initializer};");
		}
	}

	private static string GetElementCSharpFq(ParameterModel p)
	{
		switch (p.ElementScalarKind)
		{
			case CliScalarKind.Enum when p.ElementEnumTypeFq is not null:
				return p.ElementEnumTypeFq;
			case CliScalarKind.FileInfo:
				return "global::System.IO.FileInfo";
			case CliScalarKind.DirectoryInfo:
				return "global::System.IO.DirectoryInfo";
			case CliScalarKind.FileSystemInfo:
				return "global::System.IO.FileSystemInfo";
			case CliScalarKind.Uri:
				return "global::System.Uri";
			case CliScalarKind.Glob:
				return "global::Nullean.Argh.Glob";
			case CliScalarKind.CustomParser when p.ElementCustomValueTypeFq is not null:
				return p.ElementCustomValueTypeFq;
			case CliScalarKind.Parsable or CliScalarKind.ParsableNumber:
				return GetCSharpCliType(ForElementParsing(p));
			default:
				break;
		}

		return p.ElementTypeName switch
		{
			"string" => "string",
			"int" => "int",
			"long" => "long",
			"float" => "float",
			"double" => "double",
			"decimal" => "decimal",
			"bool" => "bool",
			"byte" => "byte",
			"char" => "char",
			"Guid" => "global::System.Guid",
			"byte?" => "byte?",
			"char?" => "char?",
			"Guid?" => "global::System.Guid?",
			"DateTime" => "global::System.DateTime",
			"DateTimeOffset" => "global::System.DateTimeOffset",
			"TimeSpan" => "global::System.TimeSpan",
			"DateOnly" => "global::System.DateOnly",
			"TimeOnly" => "global::System.TimeOnly",
			"DateTime?" => "global::System.DateTime?",
			"DateTimeOffset?" => "global::System.DateTimeOffset?",
			"TimeSpan?" => "global::System.TimeSpan?",
			"DateOnly?" => "global::System.DateOnly?",
			"TimeOnly?" => "global::System.TimeOnly?",
			_ => "string"
		};
	}

	private static ParameterModel ForElementParsing(ParameterModel p) =>
		p with
		{
			ScalarKind = p.ElementScalarKind,
			TypeName = p.ElementTypeName,
			EnumTypeFq = p.ElementEnumTypeFq,
			EnumMemberNames = p.ElementEnumMemberNames,
			EnumMemberCliNames = p.ElementEnumMemberCliNames,
			ParserTypeFq = p.ElementParserTypeFq,
			CustomValueTypeFq = p.ElementCustomValueTypeFq,
			Special = BoolSpecialKind.None,
			IsCollection = false,
			IsRequired = true
		};

	private static void EmitVariadicPositionalParse(CodeWriter w, ParameterModel p, int startIndex, string? environmentPrefix, ParseFailure failure)
	{
		var countVar = ParamTemp(p, "varCount");
		var arrVar = ParamTemp(p, "arr");
		var vi = ParamTemp(p, "vi");
		var elemModel = ForElementParsing(p);

		var given = "positionals";
		var start = startIndex.ToString(CultureInfo.InvariantCulture);
		if (ComputeEffectiveEnvVarName(p, environmentPrefix) is { } variable)
		{
			given = ParamTemp(p, "given");
			start = "0";
			w.Line(
				$"var {given} = positionals.Count > {startIndex} ? positionals.GetRange({startIndex}, positionals.Count - {startIndex}) : {EnvironmentValues(p, variable)};"
			);
		}

		// For [Argument] params T[] with no [MinLength], zero items is valid (C# params convention).
		// If the user added [MinLength(n)], CollectionCountConstraint validation below enforces at-least-n.
		// However if IsRequired is true (non-nullable, no default), we require at least 1.
		if (p.IsRequired)
		{
			using (w.If($"{given}.Count <= {start}"))
			{
				w.Line($"Console.Error.WriteLine(\"Error: missing required argument <{Escape(p.CliLongName)}...>.\");");
				if (failure.HelpMethod is not null)
					w.Line($"{failure.HelpMethod}();");
				w.Line(failure.Exit + ";");
			}
		}

		w.Line($"var {countVar} = {given}.Count > {start} ? {given}.Count - {start} : 0;");
		w.Line($"var {arrVar} = new {GetCSharpCliType(elemModel)}[{countVar}];");
		using (w.For($"var {vi} = 0; {vi} < {countVar}; {vi}++"))
		{
			if (p.ElementScalarKind == CliScalarKind.Primitive && p.ElementTypeName == "string")
				w.Line($"{arrVar}[{vi}] = {given}[{start} + {vi}];");
			else
				EmitParseFromString(w, elemModel, $"{given}[{start} + {vi}]", $"{arrVar}[{vi}]", outVarKeyword: false, failure);
		}

		w.Line($"{p.LocalVarName} = {arrVar};");
	}

	private static string GetCSharpCliType(ParameterModel p)
	{
		if (p.ScalarKind == CliScalarKind.Collection && p.FullDeclaredTypeFq is not null)
			return p.FullDeclaredTypeFq;

		switch (p.ScalarKind)
		{
			case CliScalarKind.Enum when p.EnumTypeFq is not null:
				// Optional on the CLI but backed by a non-nullable enum + default (e.g. options properties): keep a non-nullable temp.
				// Also keep non-nullable for cross-assembly runtime-default properties (no null initial value).
				// IsNullableAnnotated guards against NRT nullable enums (e.g. MyEnum?) on cross-assembly types.
				if ((p.IsRequired || p.DefaultValueLiteral is not null || p.UsesRuntimeDefault) && !p.IsNullableAnnotated)
					return p.EnumTypeFq;
				return p.EnumTypeFq + "?";
			case CliScalarKind.FileInfo:
				return (p.IsRequired || p.UsesRuntimeDefault) && !p.IsNullableAnnotated ? "global::System.IO.FileInfo" : "global::System.IO.FileInfo?";
			case CliScalarKind.DirectoryInfo:
				return (p.IsRequired || p.UsesRuntimeDefault) && !p.IsNullableAnnotated
					? "global::System.IO.DirectoryInfo"
					: "global::System.IO.DirectoryInfo?";
			case CliScalarKind.FileSystemInfo:
				return (p.IsRequired || p.UsesRuntimeDefault) && !p.IsNullableAnnotated
					? "global::System.IO.FileSystemInfo"
					: "global::System.IO.FileSystemInfo?";
			case CliScalarKind.Uri:
				return (p.IsRequired || p.UsesRuntimeDefault) && !p.IsNullableAnnotated ? "global::System.Uri" : "global::System.Uri?";
			case CliScalarKind.Glob:
				return (p.IsRequired || p.UsesRuntimeDefault) && !p.IsNullableAnnotated ? "global::Nullean.Argh.Glob" : "global::Nullean.Argh.Glob?";
			case CliScalarKind.CustomParser when p.CustomValueTypeFq is not null:
				return ((p.IsRequired || p.UsesRuntimeDefault) && !p.IsNullableAnnotated) || p.CustomValueTypeFq.EndsWith("?", StringComparison.Ordinal)
					? p.CustomValueTypeFq
					: p.CustomValueTypeFq + "?";
			case CliScalarKind.Parsable or CliScalarKind.ParsableNumber:
				// Nullable<T> stays T? even when required, and a T with a default value is T.
				return p.TypeName.EndsWith("?", StringComparison.Ordinal) || p.IsNullableAnnotated ||
					(!p.IsRequired && !p.UsesRuntimeDefault && p.DefaultValueLiteral is null) ? p.CustomValueTypeFq + "?" : p.CustomValueTypeFq!;
			default:
				break;
		}

		if (p.TypeName == "string")
			return (p.IsRequired || p.UsesRuntimeDefault) && !p.IsNullableAnnotated ? "string" : "string?";

		return p.TypeName switch
		{
			"int" => "int",
			"int?" => "int?",
			"long" => "long",
			"long?" => "long?",
			"float" => "float",
			"float?" => "float?",
			"double" => "double",
			"double?" => "double?",
			"decimal" => "decimal",
			"decimal?" => "decimal?",
			"bool" => "bool",
			"bool?" => "bool?",
			"byte" => "byte",
			"byte?" => "byte?",
			"char" => "char",
			"char?" => "char?",
			"Guid" => "global::System.Guid",
			"Guid?" => "global::System.Guid?",
			"DateTime" => "global::System.DateTime",
			"DateTime?" => "global::System.DateTime?",
			"DateTimeOffset" => "global::System.DateTimeOffset",
			"DateTimeOffset?" => "global::System.DateTimeOffset?",
			"TimeSpan" => "global::System.TimeSpan",
			"TimeSpan?" => "global::System.TimeSpan?",
			"DateOnly" => "global::System.DateOnly",
			"TimeOnly" => "global::System.TimeOnly",
			"DateOnly?" => "global::System.DateOnly?",
			"TimeOnly?" => "global::System.TimeOnly?",
			_ => "string?"
		};
	}

	private static string GetCliInitializer(ParameterModel p)
	{
		if (p.DefaultValueLiteral is not null)
			return p.DefaultValueLiteral;

		if (p.ScalarKind == CliScalarKind.Collection)
			return "null!";

		if (
			!p.IsRequired &&
			p.ScalarKind is CliScalarKind.Enum or CliScalarKind.FileInfo or CliScalarKind.DirectoryInfo or CliScalarKind.FileSystemInfo or CliScalarKind.Uri or CliScalarKind.Glob or CliScalarKind.CustomParser or CliScalarKind.Parsable or CliScalarKind.ParsableNumber
		)
			return "null";

		if (!p.IsRequired && p.TypeName.EndsWith("?", StringComparison.Ordinal))
			return "null";

		if (p.TypeName == "string")
			return p.IsRequired ? "null!" : "null";

		return "default!";
	}

	/// <summary>
	/// Global/namespace options flattened into a command via <see cref="FixOptionsParamsInCommands"/> use
	/// <see cref="ParameterKind.OptionsInjected"/> but must still participate in long-name aliases, short-option
	/// binding, and bare bool switch recognition the same as <see cref="ParameterKind.Flag"/>.
	/// </summary>
	private static bool IsEmittedFlagLike(ParameterKind kind) => kind is ParameterKind.Flag or ParameterKind.OptionsInjected;

	private static void EmitBoolSwitchNames(CodeWriter w, CommandModel cmd)
	{
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var p in cmd.Parameters)
		{
			if (!IsEmittedFlagLike(p.Kind) && p.Kind != ParameterKind.Positional)
				continue;
			if (p.Special is BoolSpecialKind.Bool or BoolSpecialKind.NullableBool)
				names.Add(p.CliLongName);
			if (p.Special == BoolSpecialKind.NullableBool)
				names.Add("no-" + p.CliLongName);
			// Union case bool props: flag mode → --{case}-{prop}; argument mode → --{prop}
			if (p.ScalarKind == CliScalarKind.Union && !p.UnionCases.IsDefaultOrEmpty)
			{
				foreach (var c in p.UnionCases)
					foreach (var prop in c.Properties)
					{
						if (prop.Special != BoolSpecialKind.Bool)
							continue;
						var name = UnionCasePropFlagName(p, prop);
						names.Add(name);
						if (UnionBoolDefaultsTrue(prop))
							names.Add("no-" + name);
					}
			}
		}

		EmitNamePredicate(w, "bool IsBoolSwitchName(string name)", names);
	}

	private static void EmitKnownNonBoolFlagNames(CodeWriter w, CommandModel cmd)
	{
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var p in cmd.Parameters)
		{
			if (!IsEmittedFlagLike(p.Kind) && p.Kind != ParameterKind.Positional)
				continue;
			if (p.Special == BoolSpecialKind.Bool || p.Special == BoolSpecialKind.NullableBool)
				continue;
			// Union flag mode: the selector flag + non-bool case props
			if (p.ScalarKind == CliScalarKind.Union && !p.UnionIsArgument)
			{
				names.Add(p.CliLongName); // e.g. "format"
				if (!p.UnionCases.IsDefaultOrEmpty)
					foreach (var c in p.UnionCases)
						foreach (var prop in c.Properties)
							if (prop.Special != BoolSpecialKind.Bool)
								names.Add(prop.FlagModeName); // e.g. "json-indent"
				continue;
			}
			if (p.ScalarKind == CliScalarKind.Union && p.UnionIsArgument)
			{
				// Argument mode: case props are still flags
				if (!p.UnionCases.IsDefaultOrEmpty)
					foreach (var c in p.UnionCases)
						foreach (var prop in c.Properties)
							if (prop.Special != BoolSpecialKind.Bool)
								names.Add(prop.CliName); // no prefix in argument mode
				continue;
			}
			names.Add(p.CliLongName);
			foreach (var al in p.Aliases)
				names.Add(al);
		}

		EmitNamePredicate(w, "bool IsKnownNonBoolFlagName(string name)", names);
	}

	private static void EmitCanonFlagNameMethod(CodeWriter w, CommandModel cmd)
	{
		var cases = new List<(string from, string to)>();
		foreach (var p in cmd.Parameters)
		{
			if (!IsEmittedFlagLike(p.Kind))
				continue;
			foreach (var al in p.Aliases)
			{
				if (string.Equals(al, p.CliLongName, StringComparison.OrdinalIgnoreCase))
					continue;
				cases.Add((al, p.CliLongName));
			}

			if (p.Special == BoolSpecialKind.NullableBool)
			{
				foreach (var al in p.Aliases)
				{
					if (string.Equals(al, p.CliLongName, StringComparison.OrdinalIgnoreCase))
						continue;
					cases.Add(("no-" + al, "no-" + p.CliLongName));
				}
			}
		}

		const string signature = "string CanonFlagName(string raw)";
		if (cases.Count == 0)
			w.Line(signature + " => raw;");
		else
			EmitSwitchExpression(w, signature, "raw", cases.Select(static c => (Quote(c.from), Quote(c.to))), "raw");
	}

	private static void EmitShortFlagMethods(CodeWriter w, CommandModel cmd, bool multiFlagsAvailable = true, string? runHintStatement = null)
	{
		var shortCases = new List<(char c, string Primary, bool IsBool, bool IsRepeatableCollection)>();
		foreach (var p in cmd.Parameters)
		{
			if (!IsEmittedFlagLike(p.Kind))
				continue;
			if (p.ShortOpt is not char ch)
				continue;
			// IsRepeatableCollection only applies when multiFlags is available in the emitted context.
			var isRepeatableCollection = multiFlagsAvailable && p.IsCollection && p.CollectionSeparator is null;
			shortCases.Add((ch, p.CliLongName, p.Special != BoolSpecialKind.None, isRepeatableCollection));
		}

		void UnknownShortOption()
		{
			w.Line("Console.Error.WriteLine($\"Error: unknown short option '-{c}'.\");");
			if (runHintStatement is not null)
			{
				w.Line("Console.Error.WriteLine();");
				w.Line(runHintStatement);
			}

			w.Return("false");
		}

		using (w.Block("bool TryApplyShortFlag(char c, string val)"))
		{
			if (shortCases.Count == 0)
				UnknownShortOption();
			else
			{
				using (w.Switch("c"))
				{
					foreach ((var c, var primary, _, var isRepeatableCol) in shortCases)
					{
						var esc = Escape(primary);
						using (w.Case($"'{c}'"))
						{
							if (isRepeatableCol)
							{
								// Repeatable flag: append to multiFlags so short opt and long opt collect into the same list.
								var list = "__scList_" + esc.Replace("-", "_");
								w.Line(
									$"if (!multiFlags.TryGetValue(\"{esc}\", out var {list})) {{ {list} = new List<string>(); multiFlags[\"{esc}\"] = {list}; }}"
								);
								w.Line($"{list}.Add(val);");
							}
							else
								w.Line($"flags[\"{esc}\"] = val;");
							w.Return("true");
						}
					}

					using (w.Case("default"))
						UnknownShortOption();
				}
			}
		}

		var boolChars = shortCases.Where(static x => x.IsBool).Select(static x => $"'{x.c}'").ToList();
		if (boolChars.Count == 0)
			w.Line("bool IsShortBoolChar(char c) => false;");
		else
			EmitSwitchPredicate(w, "bool IsShortBoolChar(char c)", "c", boolChars);
	}

	/// <summary>
	/// Reports a short option <c>sc</c> that doesn't exist, before the parser looks for its value: <c>TryApplyShortFlag</c>
	/// prints the error.
	/// </summary>
	private static void EmitUnknownShortFlagCheck(CodeWriter w, CommandModel cmd, string exit)
	{
		var known = cmd
			.Parameters
			.Where(static p => IsEmittedFlagLike(p.Kind) && p.ShortOpt is not null)
			.Select(static p => $"sc != '{p.ShortOpt}'")
			.Distinct();
		w.If(string.Join(" && ", known.DefaultIfEmpty("true")) + " && !TryApplyShortFlag(sc, \"\")", exit);
	}

	private const string ArghBoolBindingFq = "global::Nullean.Argh.Runtime.ArghBoolBinding";

	/// <summary>A bool's environment variable, as a <c>bool?</c> that is null when it's unset; <see langword="null"/> when it has none.</summary>
	private static string? BoolFromEnvironmentCall(ParameterModel p, string? environmentPrefix) =>
		ComputeEffectiveEnvVarName(p, environmentPrefix) is { } envVar
			? $"{ArghBoolBindingFq}.FromEnvironment({Quote(envVar)}, {BoolLiteral(p.EnvTreatEmptyAsUnset)})"
			: null;

	/// <summary>
	/// Binds a <c>bool</c> or <c>bool?</c> flag into <paramref name="target"/>, which already holds its default. The command
	/// line wins (<c>--name[=value]</c>, or <c>--no-name</c> for a <c>bool?</c>), then <paramref name="fallback"/>, a <c>bool?</c>.
	/// </summary>
	private static void EmitBoolFlagBinding(CodeWriter w, ParameterModel p, string target, string? fallback, ParseFailure failure)
	{
		var given = "__cli_" + target;
		var error = "__err_" + target;
		var negatable = BoolLiteral(p.Special == BoolSpecialKind.NullableBool);
		EmitParseError(
			w,
			$"!{ArghBoolBindingFq}.TryGetFlag(flags, {Quote(p.CliLongName)}, {negatable}, out var {given}, out var {error})",
			$"Console.Error.WriteLine({error});",
			p,
			failure
		);
		w.Line($"{target} = {given} ?? {(fallback is null ? "" : fallback + " ?? ")}{target};");
	}

	private static void EmitParseAndAssign(CodeWriter w, ParameterModel p, string rawExpr, string targetVar, ParseFailure failure)
	{
		if (!p.IsRequired && p.DefaultValueLiteral is not null)
		{
			w.If($"{rawExpr} is null", $"{targetVar} = {p.DefaultValueLiteral};");
			using (w.Else())
				EmitParseFromString(w, p, rawExpr, targetVar, outVarKeyword: false, failure);
		}
		else if (!p.IsRequired && p.DefaultValueLiteral is null)
		{
			// Optional parameter with no explicit default: only parse when a value was actually provided.
			// Guards against passing null into type-specific parsers (e.g. Enum.TryParse) when the flag is absent.
			using (w.If($"{rawExpr} is not null"))
				EmitParseFromString(w, p, rawExpr, targetVar, outVarKeyword: false, failure);
		}
		else
			EmitParseFromString(w, p, rawExpr, targetVar, outVarKeyword: false, failure);
	}

	/// <summary>
	/// Parses <paramref name="rawExpr"/> into <paramref name="targetVar"/>, declaring it when <paramref name="outVarKeyword"/>
	/// is set; a value that doesn't parse prints an error and leaves through <paramref name="failure"/>.
	/// </summary>
	private static void EmitParseFromString(CodeWriter w, ParameterModel p, string rawExpr, string targetVar, bool outVarKeyword, ParseFailure failure)
	{
		if (p.ScalarKind == CliScalarKind.Enum && p.EnumTypeFq is not null && !p.EnumMemberNames.IsDefaultOrEmpty)
			EmitEnumParseFromString(w, p, rawExpr, targetVar, outVarKeyword, failure);
		else if (p.ScalarKind == CliScalarKind.FileInfo)
			EmitFileSystemInfoParseFromString(w, p, rawExpr, targetVar, outVarKeyword, "FileInfo", "path", failure);
		else if (p.ScalarKind == CliScalarKind.DirectoryInfo)
			EmitFileSystemInfoParseFromString(w, p, rawExpr, targetVar, outVarKeyword, "DirectoryInfo", "dir", failure);
		else if (p.ScalarKind == CliScalarKind.FileSystemInfo)
			EmitAnyPathParseFromString(w, p, rawExpr, targetVar, outVarKeyword, failure);
		else if (p.ScalarKind == CliScalarKind.Glob)
			EmitGlobParseFromString(w, p, rawExpr, targetVar, outVarKeyword, failure);
		else if (p.ScalarKind == CliScalarKind.Uri)
			EmitUriParseFromString(w, p, rawExpr, targetVar, outVarKeyword, failure);
		else if (p.ScalarKind == CliScalarKind.CustomParser && p.ParserTypeFq is not null && p.CustomValueTypeFq is not null)
			EmitCustomParserFromString(w, p, rawExpr, targetVar, outVarKeyword, failure);
		else if (ParsedValueType(p) is { } valueType)
			EmitValueParseFromString(w, p, valueType, rawExpr, targetVar, outVarKeyword, failure);
		else
			EmitPrimitiveScalarParseFromString(w, p, rawExpr, targetVar, outVarKeyword, failure);
	}

	/// <summary><c>var target = value;</c> when declaring the target, <c>target = value;</c> otherwise.</summary>
	private static void EmitAssign(CodeWriter w, bool declare, string targetVar, string value) =>
		w.Line(declare ? $"var {targetVar} = {value};" : $"{targetVar} = {value};");

	/// <summary>
	/// The error for a value that doesn't parse as <paramref name="what"/>, quoting the raw text, except for an
	/// environment-only option: it may be a secret.
	/// </summary>
	private static string InvalidValueError(string what, ParameterModel p, string rawExpr) =>
		p.Kind == ParameterKind.EnvironmentOnly
			? ErrorLine($"Error: invalid {what} in environment variable {Escape(p.EnvVarName!)}.")
			: $"Console.Error.WriteLine($\"Error: invalid {what} for {Escape(ErrorSubject(p))}: '{{{rawExpr}}}'.\");";

	private static void EmitEnumParseFromString(CodeWriter w, ParameterModel p, string rawExpr, string targetVar, bool outVarKeyword, ParseFailure failure)
	{
		var evVar = ParamTemp(p, "ev");
		var evParsed = ParamTemp(p, "evp");
		w.Line($"var {evParsed} = false;");
		w.Line($"{p.EnumTypeFq} {evVar} = default;");
		using (w.Switch($"({rawExpr} ?? \"\").ToLowerInvariant()"))
		{
			for (var i = 0; i < p.EnumMemberNames.Length; i++)
			{
				var memberName = p.EnumMemberNames[i];
				var cliName = ResolveEnumMemberCliName(p.EnumMemberCliNames, i, memberName);
				w.Line($"case {Quote(cliName.ToLowerInvariant())}: {evVar} = {p.EnumTypeFq}.{memberName}; {evParsed} = true; break;");
			}
		}

		EmitParseError(w, $"!{evParsed}", InvalidValueError("value", p, rawExpr), p, failure);
		EmitAssign(w, outVarKeyword, targetVar, evVar);
	}

	/// <summary>A <c>FileInfo</c> or <c>DirectoryInfo</c>, after expanding <c>~</c> when the parameter asks for it.</summary>
	private static void EmitFileSystemInfoParseFromString(
		CodeWriter w,
		ParameterModel p,
		string rawExpr,
		string targetVar,
		bool outVarKeyword,
		string infoType,
		string pathTemp,
		ParseFailure failure
	)
	{
		string PathSource()
		{
			if (!p.ExpandUserProfileBeforeBind)
				return $"{rawExpr}!";
			var expanded = ParamTemp(p, pathTemp);
			w.Line($"var {expanded} = global::Nullean.Argh.ArghPath.ExpandUserProfilePath({rawExpr}!);");
			return expanded;
		}

		// An optional one must stay null when the flag was not provided, not pass null into the constructor (ArgumentNullException).
		if (!p.IsRequired)
		{
			var tmp = ParamTemp(p, "nullable" + infoType);
			w.Line($"{GetCSharpCliType(p)} {tmp} = null;");
			using (w.If($"!string.IsNullOrWhiteSpace({rawExpr})"))
			{
				var optionalSource = PathSource();
				w.Line($"{tmp} = new global::System.IO.{infoType}({optionalSource});");
			}

			EmitAssign(w, outVarKeyword, targetVar, tmp);
			return;
		}

		EmitEmptyPathCheck(w, p, rawExpr, failure);
		var source = PathSource();
		EmitAssign(w, outVarKeyword, targetVar, $"new global::System.IO.{infoType}({source})");
	}

	/// <summary>A required path can't be empty: the <c>FileInfo</c> and <c>DirectoryInfo</c> constructors throw.</summary>
	private static void EmitEmptyPathCheck(CodeWriter w, ParameterModel p, string rawExpr, ParseFailure failure) =>
		EmitParseError(w, $"string.IsNullOrWhiteSpace({rawExpr})", InvalidValueError("path", p, rawExpr), p, failure);

	private static void EmitAnyPathParseFromString(CodeWriter w, ParameterModel p, string rawExpr, string targetVar, bool outVarKeyword, ParseFailure failure)
	{
		var value = ToFileSystemInfo(p, rawExpr + "!");
		if (!p.IsRequired)
		{
			var tmp = ParamTemp(p, "nullableFsi");
			w.Line($"{GetCSharpCliType(p)} {tmp} = null;");
			w.If($"!string.IsNullOrWhiteSpace({rawExpr})", $"{tmp} = {value};");
			value = tmp;
		}
		else
			EmitEmptyPathCheck(w, p, rawExpr, failure);

		EmitAssign(w, outVarKeyword, targetVar, value);
	}

	/// <summary>
	/// <c>FileSystemInfo</c> binds to a <c>DirectoryInfo</c> when the path is an existing directory or ends in a
	/// directory separator, and to a <c>FileInfo</c> otherwise (a missing path is a <c>FileInfo</c>; pair with
	/// <c>[Existing]</c> to reject it).
	/// </summary>
	private static string ToFileSystemInfo(ParameterModel p, string path) =>
		$"global::Nullean.Argh.ArghPath.ToFileSystemInfo({path}, {(p.ExpandUserProfileBeforeBind ? "true" : "false")})";

	/// <summary>The <c>GlobKind</c> a Glob parameter is built with: [Directories], else [Files] (implied by [FileExtensions]), else both.</summary>
	private static string GlobKindLiteral(ParameterModel p)
	{
		var kind = "FilesAndDirectories";
		if (!p.Validations.IsDefaultOrEmpty)
		{
			foreach (var c in p.Validations)
			{
				if (c is GlobKindConstraint gk)
				{
					kind = gk.DirectoriesOnly ? "Directories" : "Files";
					break;
				}

				if (c is FileExtensionsConstraint)
					kind = "Files";
			}
		}

		return "global::Nullean.Argh.GlobKind." + kind;
	}

	private static void EmitGlobParseFromString(CodeWriter w, ParameterModel p, string rawExpr, string targetVar, bool outVarKeyword, ParseFailure failure)
	{
		var globVar = ParamTemp(p, "glob");
		var errVar = ParamTemp(p, "globErr");
		var tryParseFails = $"!global::Nullean.Argh.Glob.TryParse({rawExpr}, {GlobKindLiteral(p)}, out var {globVar}, out var {errVar})";
		var error = $"Console.Error.WriteLine($\"Error: invalid value for {Escape(ErrorSubject(p))}: '{{{rawExpr}}}': {{{errVar}}}\");";
		if (!p.IsRequired)
		{
			var tmp = ParamTemp(p, "nullableGlob");
			w.Line($"{GetCSharpCliType(p)} {tmp} = null;");
			using (w.If($"!string.IsNullOrWhiteSpace({rawExpr})"))
			{
				EmitParseError(w, tryParseFails, error, p, failure);
				w.Line($"{tmp} = {globVar};");
			}

			EmitAssign(w, outVarKeyword, targetVar, tmp);
			return;
		}

		EmitParseError(w, tryParseFails, error, p, failure);
		EmitAssign(w, outVarKeyword, targetVar, globVar + "!");
	}

	private static void EmitUriParseFromString(CodeWriter w, ParameterModel p, string rawExpr, string targetVar, bool outVarKeyword, ParseFailure failure)
	{
		var uri = ParamTemp(p, "uri");
		var tryCreateFails = $"!global::System.Uri.TryCreate({rawExpr}, global::System.UriKind.RelativeOrAbsolute, out var {uri})";
		// Optional Uri? must treat omitted flags as null (raw text is null), not run Uri.TryCreate on null/whitespace.
		if (!p.IsRequired)
		{
			var tmpUri = ParamTemp(p, "nullableUriParsed");
			w.Line($"{GetCSharpCliType(p)} {tmpUri} = null;");
			using (w.If($"!string.IsNullOrWhiteSpace({rawExpr})"))
			{
				EmitParseError(w, tryCreateFails, InvalidValueError("URI", p, rawExpr), p, failure);
				w.Line($"{tmpUri} = {uri};");
			}

			EmitAssign(w, outVarKeyword, targetVar, tmpUri);
			return;
		}

		EmitParseError(w, tryCreateFails, InvalidValueError("URI", p, rawExpr), p, failure);
		EmitAssign(w, outVarKeyword, targetVar, uri);
	}

	private static void EmitCustomParserFromString(CodeWriter w, ParameterModel p, string rawExpr, string targetVar, bool outVarKeyword, ParseFailure failure)
	{
		var parser = ParamTemp(p, "parser");
		var parsed = ParamTemp(p, "pv");
		w.Line($"{CustomParserLocalType(p)} {parser} = new {p.ParserTypeFq}();");
		EmitParseError(
			w,
			$"!{parser}.TryParse({rawExpr}!, {ParserOptionsExpr}, out var {parsed})",
			p.Kind == ParameterKind.EnvironmentOnly
				? InvalidValueError("value", p, rawExpr)
				: $"Console.Error.WriteLine($\"Error: invalid value for {Escape(ErrorSubject(p))}.\");",
			p,
			failure
		);
		EmitAssign(w, outVarKeyword, targetVar, parsed);
	}

	private static bool IsNumericTypeName(string typeName) => typeName is "int" or "long" or "float" or "double" or "decimal";

	private static void EmitPrimitiveScalarParseFromString(
		CodeWriter w,
		ParameterModel p,
		string rawExpr,
		string targetVar,
		bool outVarKeyword,
		ParseFailure failure
	)
	{
		var type = p.TypeName;
		if (type == "string")
		{
			EmitAssign(w, outVarKeyword, targetVar, outVarKeyword || !p.IsRequired ? rawExpr : rawExpr + "!");
			return;
		}

		if (type == "bool" || p.Special != BoolSpecialKind.None)
		{
			// A bool argument or collection element: the same spellings as a bool flag's value.
			var tmp = ParamTemp(p, "bool");
			EmitParseError(
				w,
				$"!global::Nullean.Argh.ArghBool.TryParseBoolish({rawExpr}, out var {tmp})",
				$"Console.Error.WriteLine({ArghBoolBindingFq}.InvalidValueError({Quote(ErrorSubject(p))}, {rawExpr}));",
				p,
				failure
			);
			EmitAssign(w, outVarKeyword, targetVar, tmp);
			return;
		}

		if (outVarKeyword)
			w.Line($"var {targetVar} = {rawExpr};");
		else
			w.Line($"{targetVar} = {rawExpr}; // fallback");
	}

	// ── Union assembly ────────────────────────────────────────────────────────

	/// <summary>
	/// Emits post-loop code for union flag mode: reads <c>flags["format"]</c> (the param's CLI long name) as the
	/// selected case, reads every case's <c>--{case}-{prop}</c> flags, then switches on the case name to
	/// construct the union value. Case flags of an unselected case are silently unused.
	/// </summary>
	private static void EmitUnionFlagAssembly(CodeWriter w, ParameterModel p, ParseFailure failure)
	{
		if (p.UnionTypeFq is null || p.UnionCases.IsDefaultOrEmpty)
			return;
		var flagKey = Escape(p.CliLongName);
		var caseVar = ParamTemp(p, "union_case");

		w.Line($"flags.TryGetValue(\"{flagKey}\", out var {caseVar});");
		if (p.IsRequired)
			EmitParseError(w, $"{caseVar} is null", ErrorLine($"Error: missing required flag --{flagKey}."), p, failure);

		EmitUnionCasePropReads(w, p, failure);
		EmitUnionCaseSwitch(w, p, caseVar, $"--{flagKey}", failure);
	}

	/// <summary>
	/// Emits post-loop code for union [Argument] mode: reads <c>positionals[posIndex]</c> as the selected case,
	/// reads every case's bare <c>--{prop}</c> flags, then switches on the case name to construct the union value.
	/// </summary>
	private static void EmitUnionArgumentAssembly(CodeWriter w, ParameterModel p, int posIndex, ParseFailure failure)
	{
		if (p.UnionTypeFq is null || p.UnionCases.IsDefaultOrEmpty)
			return;
		var argName = $"<{Escape(p.CliLongName)}>";
		var caseVar = ParamTemp(p, "union_case");

		if (p.IsRequired)
		{
			using (w.If($"positionals.Count <= {posIndex}"))
			{
				w.Line(ErrorLine($"Error: missing required argument {argName}."));
				if (failure.HelpMethod is not null)
					w.Line($"{failure.HelpMethod}();");
				w.Line(failure.Exit + ";");
			}

			w.Line($"var {caseVar} = positionals[{posIndex}];");
		}
		else
			w.Line($"var {caseVar} = positionals.Count > {posIndex} ? positionals[{posIndex}] : null;");

		EmitUnionCasePropReads(w, p, failure);
		EmitUnionCaseSwitch(w, p, caseVar, argName, failure);
	}

	private static string UnionCasePropFlagName(ParameterModel union, UnionCasePropInfo prop) => union.UnionIsArgument ? prop.CliName : prop.FlagModeName;

	/// <summary>The local holding a case property's bound value, or its flag text for role <c>unionPropText</c>.</summary>
	private static string UnionCasePropVar(ParameterModel union, UnionCaseInfo c, UnionCasePropInfo prop, string role = "unionProp") =>
		ParamTemp(union, role) + "__" + c.Name + "__" + prop.Name;

	/// <summary>Reads and parses every case property flag, whichever case is selected.</summary>
	private static void EmitUnionCasePropReads(CodeWriter w, ParameterModel p, ParseFailure failure)
	{
		foreach (var c in p.UnionCases)
		{
			foreach (var prop in c.Properties)
			{
				var flagName = UnionCasePropFlagName(p, prop);
				var propVar = UnionCasePropVar(p, c, prop);
				if (prop.Special == BoolSpecialKind.Bool)
				{
					// Only a bool that defaults to true has a --no-{flag}.
					w.Line($"bool {propVar} = {BoolLiteral(UnionBoolDefaultsTrue(prop))};");
					EmitBoolFlagBinding(w, UnionCasePropHelpRow(flagName, prop, ""), propVar, null, failure);
					continue;
				}

				var text = UnionCasePropVar(p, c, prop, "unionPropText");
				w.Line($"flags.TryGetValue({Quote(flagName)}, out var {text});");
				EmitUnionPropParse(w, prop, flagName, text, propVar, failure);
			}
		}
	}

	/// <summary>Switches on the selected case name and constructs the union value from that case's properties.</summary>
	private static void EmitUnionCaseSwitch(CodeWriter w, ParameterModel p, string caseVar, string displayName, ParseFailure failure)
	{
		void CaseSwitch()
		{
			using (w.Switch($"{caseVar}.ToLowerInvariant()"))
			{
				foreach (var c in p.UnionCases)
				{
					var propArgs = c.Properties.Select(prop => UnionCasePropVar(p, c, prop));
					using (w.Case(Quote(c.CliName)))
					{
						EmitRequiredUnionCaseProps(w, p, c, failure);
						EmitUnionCasePropValidation(w, p, c, failure);
						w.Line($"{p.LocalVarName} = new {p.UnionTypeFq}(new {c.TypeFq}({string.Join(", ", propArgs)}));");
						w.Line("break;");
					}
				}

				var expected = Escape(string.Join(", ", p.UnionCases.Select(static c => c.CliName)));
				EmitInvalidDefaultCase(
					w,
					$"Console.Error.WriteLine($\"Error: invalid value for {displayName}: '{{{caseVar}}}'. Expected one of: {expected}.\");",
					p,
					failure
				);
			}
		}

		w.Line($"{p.UnionTypeFq} {p.LocalVarName} = default;");
		if (p.IsRequired)
			CaseSwitch();
		else
		{
			// Optional and not given: the union keeps its default value.
			using (w.If($"{caseVar} is not null"))
				CaseSwitch();
		}
	}

	/// <summary>In the selected case's section: an error for a property without a value or default.</summary>
	private static void EmitRequiredUnionCaseProps(CodeWriter w, ParameterModel p, UnionCaseInfo c, ParseFailure failure)
	{
		foreach (var prop in c.Properties.Where(static prop => prop.IsRequired))
		{
			// A string is checked where it is used, so the compiler knows that it isn't null there.
			var value = UnionCasePropVar(p, c, prop, prop.TypeName == "string" ? "unionProp" : "unionPropText");
			var flagName = UnionCasePropFlagName(p, prop);
			EmitParseError(
				w,
				$"{value} is null",
				ErrorLine($"Error: missing required flag --{Escape(flagName)}."),
				UnionCasePropHelpRow(flagName, prop, ""),
				failure
			);
		}
	}

	/// <summary>In the selected case's section: the validation attributes of its properties.</summary>
	private static void EmitUnionCasePropValidation(CodeWriter w, ParameterModel p, UnionCaseInfo c, ParseFailure failure)
	{
		foreach (var prop in c.Properties.Where(static prop => !prop.Validations.IsDefaultOrEmpty))
		{
			// Required or with a default, the value isn't null here; a null check would make the compiler think it can be.
			var hasValue = prop.IsRequired || prop.DefaultValueLiteral is not (null or "null");
			var row = UnionCasePropHelpRow(UnionCasePropFlagName(p, prop), prop, "") with { IsRequired = hasValue };
			EmitParameterValidation(w, new ValidationTarget(row, UnionCasePropVar(p, c, prop), failure.Exit, failure.FlagHelpMethod, failure.RunHint));
		}
	}

	/// <summary>A <c>default:</c> section that rejects a value no other case matches.</summary>
	private static void EmitInvalidDefaultCase(CodeWriter w, string errorStatement, ParameterModel p, ParseFailure failure)
	{
		using (w.Case("default"))
		{
			w.Line(errorStatement);
			EmitAfterCliParseErrorHelp(w, p, failure);
			w.Line(failure.Exit + ";");
		}
	}

	/// <summary>
	/// Emits parse code for a single union case property from a raw string variable into a parsed variable.
	/// An absent flag keeps the case property's default, or fails in the selected case when there is none
	/// (<see cref="EmitRequiredUnionCaseProps"/>); a value that does not parse is a parse error.
	/// </summary>
	private static void EmitUnionPropParse(CodeWriter w, UnionCasePropInfo prop, string flagName, string rawVar, string parsedVar, ParseFailure failure)
	{
		var helpRow = UnionCasePropHelpRow(flagName, prop, "");
		var invalidValue = InvalidValueError("value", helpRow, rawVar);
		if (prop.ScalarKind == CliScalarKind.Enum && prop.EnumTypeFq is not null && !prop.EnumMemberNames.IsDefaultOrEmpty)
		{
			w.Line($"{prop.EnumTypeFq} {parsedVar} = {prop.DefaultValueLiteral ?? "default"};");
			using (w.If($"{rawVar} is not null"))
			using (w.Switch($"{rawVar}.ToLowerInvariant()"))
			{
				for (var i = 0; i < prop.EnumMemberNames.Length; i++)
				{
					var member = prop.EnumMemberNames[i];
					var cli = ResolveEnumMemberCliName(prop.EnumMemberCliNames, i, member);
					w.Line($"case {Quote(cli.ToLowerInvariant())}: {parsedVar} = {prop.EnumTypeFq}.{member}; break;");
				}

				EmitInvalidDefaultCase(w, invalidValue, helpRow, failure);
			}

			return;
		}

		if (prop.ScalarKind != CliScalarKind.Primitive || !IsNumericTypeName(prop.TypeName))
		{
			// String or unrecognized: use the raw value, falling back to the property's default.
			var fallback = prop.DefaultValueLiteral is { } d && d != "null" ? " ?? " + d : "";
			w.Line($"var {parsedVar} = {rawVar}{fallback};");
			return;
		}

		w.Line($"{prop.TypeName} {parsedVar} = {prop.DefaultValueLiteral ?? "default"};");
		EmitParseError(w, $"{rawVar} is not null && !{ValueTryParse(prop.TypeName, rawVar, parsedVar)}", invalidValue, helpRow, failure);
	}

	/// <summary>
	/// Calls the handler and turns its result into the exit code: <c>return</c> it, or with middleware
	/// (<paramref name="commandContextVar"/>) store it on the context. <paramref name="awaited"/> awaits a task, and
	/// <paramref name="returnsExitCode"/> uses the handler's <c>int</c> result rather than 0.
	/// </summary>
	private static void EmitHandlerCall(CodeWriter w, string call, bool awaited, bool returnsExitCode, string? commandContextVar)
	{
		var expr = awaited ? $"await {call}.ConfigureAwait(false)" : call;
		if (!returnsExitCode)
		{
			w.Line(expr + ";");
			expr = "0";
		}

		if (commandContextVar is null)
			w.Return(expr);
		else
		{
			w.Line($"{commandContextVar}.ExitCode = {expr};");
			w.Line("return;");
		}
	}

	private static void EmitInvocation(
		CodeWriter w,
		CommandModel cmd,
		string ctExpr = "ct",
		string? commandContextVar = null,
		ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> injectedOptions =
			default
	)
	{
		// Lambda commands: invoke through ArghApp.GetRegisteredLambda with a cast
		if (cmd.IsLambda && !string.IsNullOrEmpty(cmd.LambdaStorageKey))
		{
			EmitLambdaInvocation(w, cmd, ctExpr, commandContextVar);
			return;
		}

		var args = new List<string>();
		if (cmd.HandlerParamTypes.IsDefaultOrEmpty)
		{
			foreach (var p in cmd.Parameters)
			{
				if (p.Kind == ParameterKind.Injected)
					args.Add(ctExpr);
				else if (p.Kind != ParameterKind.OptionsInjected)
					// OptionsInjected entries are flag-recognition markers added by FixOptionsParamsInCommands;
					// they are not method arguments — the options instance is passed as a reconstructed local.
					args.Add(p.LocalVarName);
			}
		}
		else
		{
			foreach (var mp in cmd.HandlerParamTypes)
			{
				if (mp.IsInjectedParam)
				{
					args.Add(ctExpr);
					continue;
				}

				if (mp.IsAsParameters)
				{
					args.Add(AsParametersConstructedVarName(mp.Name));
					continue;
				}

				// Options-type parameters get the instances that EmitOptionsBinding built.
				if (!injectedOptions.IsDefaultOrEmpty)
				{
					string? localVar = null;
					foreach (var o in injectedOptions)
						if (o.TypeMetadataName == mp.TypeMetadataName)
						{
							localVar = o.LocalVarName;
							break;
						}
					if (localVar is null)
						for (var _i = injectedOptions.Length - 1; _i >= 0; _i--)
							if (injectedOptions[_i].AllBaseTypeMetadataNames.Contains(mp.TypeMetadataName))
							{
								localVar = injectedOptions[_i].LocalVarName;
								break;
							}

					if (localVar is not null)
					{
						args.Add(localVar);
						continue;
					}
				}

				foreach (var p in cmd.Parameters)
				{
					if (p.AsParametersOwnerParamName is not null)
						continue;
					if (p.SymbolName != mp.Name)
						continue;
					args.Add(p.LocalVarName);
					break;
				}
			}
		}

		var argList = string.Join(", ", args);
		var call = cmd.RequiresInstance ? $"__cmdHandler.{cmd.MethodName}({argList})" : $"{cmd.ContainingTypeFq}.{cmd.MethodName}({argList})";

		// Note: ReturnTypeFq comes from SymbolDisplayFormat.FullyQualifiedFormat, which renders special
		// types using their C# keyword ("void", "int") rather than "global::System.Void"/"global::System.Int32" —
		// keep these checks in that form (see also the "int" checks inside Task<int>/ValueTask<int> below).
		// An empty string means no return type info (shouldn't happen for method handlers).
		var retFq = cmd.ReturnTypeFq;
		var awaited = retFq is "global::System.Threading.Tasks.Task" or "global::System.Threading.Tasks.ValueTask" || retFq.StartsWith(
			"global::System.Threading.Tasks.Task<",
			StringComparison.Ordinal
		) || retFq.StartsWith("global::System.Threading.Tasks.ValueTask<", StringComparison.Ordinal);
		var returnsExitCode = retFq is "int" or "global::System.Threading.Tasks.Task<int>" or "global::System.Threading.Tasks.ValueTask<int>";
		EmitHandlerCall(w, call, awaited, returnsExitCode, commandContextVar);
	}

	private static void EmitLambdaInvocation(CodeWriter w, CommandModel cmd, string ctExpr, string? commandContextVar)
	{
		var lambdaArgs = new List<string>();
		foreach (var p in cmd.Parameters)
		{
			if (p.Kind == ParameterKind.Injected)
				lambdaArgs.Add(ctExpr);
			else
				lambdaArgs.Add(p.LocalVarName);
		}
		var lambdaArgList = string.Join(", ", lambdaArgs);
		var castType = string.IsNullOrEmpty(cmd.LambdaDelegateFq) || cmd.LambdaDelegateFq == "global::System.Delegate"
			? "global::System.Delegate"
			: cmd.LambdaDelegateFq;

		if (castType == "global::System.Delegate")
		{
			// Fallback: use DynamicInvoke
			w.Line($"var __lambdaDelegate = ArghApp.GetRegisteredLambda({Quote(cmd.LambdaStorageKey)});");
			EmitHandlerCall(w, $"__lambdaDelegate?.DynamicInvoke({lambdaArgList})", awaited: false, returnsExitCode: false, commandContextVar);
			return;
		}

		var lambdaRetFq = cmd.ReturnTypeFq;
		var lambdaIsTaskOfInt = lambdaRetFq == "global::System.Threading.Tasks.Task<int>" || lambdaRetFq == "global::System.Threading.Tasks.ValueTask<int>";
		var awaited = lambdaIsTaskOfInt || lambdaRetFq == "global::System.Threading.Tasks.Task" || lambdaRetFq.StartsWith(
			"global::System.Threading.Tasks.Task<",
			StringComparison.Ordinal
		);
		w.Line($"var __lambdaDelegate = (({castType})ArghApp.GetRegisteredLambda({Quote(cmd.LambdaStorageKey)})!);");
		EmitHandlerCall(w, $"__lambdaDelegate({lambdaArgList})", awaited, returnsExitCode: lambdaIsTaskOfInt || lambdaRetFq == "int", commandContextVar);
	}

	private static ImmutableArray<ParameterModel> OptionsMembers(OptionsTypeModel? model) => model?.FlattenedMembers ?? ImmutableArray<ParameterModel>.Empty;

	private static IEnumerable<ParameterModel> EnumerateFlagMembers(OptionsTypeModel? model)
	{
		if (model is null)
			yield break;

		foreach (var p in model.Members)
		{
			if (p.Kind == ParameterKind.Flag && !p.IsHidden)
				yield return p;
		}
	}

	private static void AddCliKeys(IEnumerable<ParameterModel> flags, HashSet<string> keys)
	{
		foreach (var p in flags)
		{
			keys.Add(p.CliLongName);
			foreach (var a in p.Aliases)
			{
				if (!string.IsNullOrEmpty(a))
					keys.Add(a);
			}
		}
	}

	/// <summary>The options types of the namespaces along a route, outermost first.</summary>
	private static IEnumerable<NamespaceOptions> GetNamespaceOptions(AppEmitModel app, ImmutableArray<string> routePrefix)
	{
		var current = app.Root;
		var path = ImmutableArray<string>.Empty;
		foreach (var seg in routePrefix)
		{
			var found = current.Children.FirstOrDefault(c => string.Equals(c.Segment, seg, StringComparison.OrdinalIgnoreCase));
			if (found is null)
				yield break;

			current = found.Node;
			path = AppendSegment(path, found.Segment);
			if (current.CommandNamespaceOptionsModel is { } model)
				yield return new NamespaceOptions(path, model);
		}
	}

	/// <summary>As <see cref="GetNamespaceOptions"/>, without the types that add no members of their own.</summary>
	private static IEnumerable<NamespaceOptions> GetCommandNamespaceOptionChain(AppEmitModel app, ImmutableArray<string> routePrefix) =>
		GetNamespaceOptions(app, routePrefix).Where(static o => o.Model.Members.Length > 0);

	private static bool CommandFlagMatchesScopedKeys(ParameterModel p, HashSet<string> scopedKeys)
	{
		if (scopedKeys.Contains(p.CliLongName))
			return true;

		foreach (var a in p.Aliases)
		{
			if (!string.IsNullOrEmpty(a) && scopedKeys.Contains(a))
				return true;
		}

		return false;
	}

	/// <summary>
	/// Diagnoses misuse of the filesystem-path attribute family. <paramref name="filesystemScalarKind"/> lets
	/// collection call sites pass the *element* kind (e.g. <c>FileInfo</c> for <c>List&lt;FileInfo&gt;</c>) so these
	/// attributes are correctly recognized on collections of FileInfo/DirectoryInfo, not just scalars.
	/// </summary>
	private static void ReportFilesystemPathAttributeIssues(
		ISymbol host,
		CliScalarKind scalarKind,
		string declaredName,
		DiagnosticAccumulator? acc,
		Location? fallbackLocation,
		CliScalarKind? filesystemScalarKind = null
	)
	{
		Location loc = host.Locations.FirstOrDefault() ?? fallbackLocation ?? Location.None;
		var fsKind = filesystemScalarKind ?? scalarKind;

		var hasExisting = false;
		var hasNonExisting = false;
		var hasExpandProfile = false;
		var hasRejectSymlinks = false;
		var hasFileExtensions = false;
		var hasFiles = false;
		var hasDirectories = false;
		var hasAllowEmpty = false;

		foreach (var attr in host.GetAttributes())
		{
			var fqn = attr.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? "";
			switch (fqn)
			{
				case "global::Nullean.Argh.ExistingAttribute":
					hasExisting = true;
					break;
				case "global::Nullean.Argh.NonExistingAttribute":
					hasNonExisting = true;
					break;
				case "global::Nullean.Argh.ExpandUserProfileAttribute":
					hasExpandProfile = true;
					break;
				case "global::Nullean.Argh.RejectSymbolicLinksAttribute":
					hasRejectSymlinks = true;
					break;
				case "global::System.ComponentModel.DataAnnotations.FileExtensionsAttribute":
					hasFileExtensions = true;
					break;
				case "global::Nullean.Argh.FilesAttribute":
					hasFiles = true;
					break;
				case "global::Nullean.Argh.DirectoriesAttribute":
					hasDirectories = true;
					break;
				case "global::Nullean.Argh.AllowEmptyAttribute":
					hasAllowEmpty = true;
					break;
			}
		}

		var isGlob = fsKind == CliScalarKind.Glob;
		if (isGlob)
		{
			if (hasNonExisting)
				acc?.Add(GlobAttributeMisuse, loc, declaredName, "[NonExisting] cannot apply to a Glob: it only matches paths that exist.");
			if (hasExpandProfile)
				acc?.Add(GlobAttributeMisuse, loc, declaredName, "[ExpandUserProfile] is not needed on a Glob: a leading ~ is always expanded.");
			if (hasFiles && hasDirectories)
				acc?.Add(GlobAttributeMisuse, loc, declaredName, "[Files] and [Directories] conflict.");
			if (hasFileExtensions && hasDirectories)
				acc?.Add(GlobAttributeMisuse, loc, declaredName, "[FileExtensions] only matches files, so it conflicts with [Directories].");
			return;
		}

		if (hasFiles)
			acc?.Add(GlobAttributeMisuse, loc, declaredName, "[Files] only applies to Glob parameters and properties (or a collection of Glob).");
		if (hasDirectories)
			acc?.Add(GlobAttributeMisuse, loc, declaredName, "[Directories] only applies to Glob parameters and properties (or a collection of Glob).");
		if (hasAllowEmpty)
			acc?.Add(GlobAttributeMisuse, loc, declaredName, "[AllowEmpty] only applies to Glob parameters and properties (or a collection of Glob).");

		if (hasExisting && hasNonExisting)
			acc?.Add(PathExistenceAttributesConflict, loc, declaredName);

		var isFileInfo = fsKind == CliScalarKind.FileInfo;
		var isDirInfo = fsKind == CliScalarKind.DirectoryInfo;
		var isFileOrDir = isFileInfo || isDirInfo || fsKind == CliScalarKind.FileSystemInfo;

		if (hasExisting && !isFileOrDir)
			acc?.Add(
				FilesystemPathAttributeTypeMismatch,
				loc,
				declaredName,
				"[Existing] only applies to FileInfo, DirectoryInfo, FileSystemInfo (nullable or not), or a collection of them, on parameters and properties."
			);

		if (hasNonExisting && !isFileOrDir)
			acc?.Add(
				FilesystemPathAttributeTypeMismatch,
				loc,
				declaredName,
				"[NonExisting] only applies to FileInfo, DirectoryInfo, FileSystemInfo (nullable or not), or a collection of them, on parameters and properties."
			);

		if (hasExpandProfile && !isFileOrDir)
			acc?.Add(
				FilesystemPathAttributeTypeMismatch,
				loc,
				declaredName,
				"[ExpandUserProfile] only applies to FileInfo, DirectoryInfo, FileSystemInfo, or a collection of them, on parameters and properties."
			);

		if (hasRejectSymlinks && !isFileOrDir)
			acc?.Add(
				FilesystemPathAttributeTypeMismatch,
				loc,
				declaredName,
				"[RejectSymbolicLinks] only applies to FileInfo, DirectoryInfo, FileSystemInfo, or a collection of them, on parameters and properties."
			);

		if (hasFileExtensions && !isFileInfo)
			acc?.Add(
				FilesystemPathAttributeTypeMismatch,
				loc,
				declaredName,
				"[FileExtensions] only applies to FileInfo, FileInfo?, or a collection of FileInfo parameters and properties."
			);
	}

	private static bool TryReadExpandUserProfileBeforeBind(ISymbol host, CliScalarKind scalarKind)
	{
		foreach (var attr in host.GetAttributes())
		{
			if (attr.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::Nullean.Argh.ExpandUserProfileAttribute")
			{
				return scalarKind is CliScalarKind.FileInfo or CliScalarKind.DirectoryInfo or CliScalarKind.FileSystemInfo;
			}
		}

		return false;
	}

	/// <summary>
	/// Reads DataAnnotations/Argh validation attributes off <paramref name="attributeHost"/>.
	/// </summary>
	/// <param name="filesystemScalarKind">
	/// Kind used to gate the filesystem-path family ([Existing], [NonExisting], [RejectSymbolicLinks], [FileExtensions]).
	/// For scalar parameters this equals <paramref name="scalarKind"/> (the default when null). For collection
	/// parameters (<c>List&lt;FileInfo&gt;</c>, <c>DirectoryInfo[]</c>, ...) callers pass the *element* kind here so
	/// these attributes are recognized per-item while <paramref name="scalarKind"/> stays <see cref="CliScalarKind.Collection"/>
	/// for the other (non filesystem-family) constraint decisions such as [Url] vs Uri-scheme.
	/// </param>
}
