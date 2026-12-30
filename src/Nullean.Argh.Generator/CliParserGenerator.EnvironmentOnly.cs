using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Nullean.Argh;

// Options read only from their environment variable: [Env("NAME", Only = true)]. They have a value and validation like any
// option, but no flag; errors name the variable and never show its value.
public sealed partial class CliParserGenerator
{
	private static bool IsEnvironmentOnly(ISymbol symbol, out string? variable)
	{
		foreach (var attribute in symbol.GetAttributes())
		{
			if (attribute.AttributeClass is not { Name: "EnvAttribute" } type || type.ContainingNamespace?.ToDisplayString() != "Nullean.Argh")
				continue;
			variable = attribute.ConstructorArguments.Length > 0 ? attribute.ConstructorArguments[0].Value as string : null;
			return attribute.NamedArguments.Any(static a => a.Key == "Only" && a.Value.Value is true);
		}

		variable = null;
		return false;
	}

	/// <summary><see cref="ParameterKind.EnvironmentOnly"/> for a flag marked <c>[Env(Only = true)]</c>, else <paramref name="kind"/>.</summary>
	private static ParameterKind EnvironmentOnlyOr(ParameterKind kind, ISymbol symbol, CliScalarKind scalarKind) =>
		kind == ParameterKind.Flag && scalarKind != CliScalarKind.Union && IsEnvironmentOnly(symbol, out var variable) && !string.IsNullOrWhiteSpace(variable)
			? ParameterKind.EnvironmentOnly
			: kind;

	/// <summary>Reports an <c>[Env(Only = true)]</c> that can't bind: AGH0048 for what it's on, AGH0049 for an empty name.</summary>
	private static void ReportEnvironmentOnlyIssues(ISymbol symbol, ITypeSymbol type, DiagnosticAccumulator? acc, Location? fallbackLocation)
	{
		if (acc is null || !IsEnvironmentOnly(symbol, out var variable))
			return;

		var location = symbol.Locations.FirstOrDefault(static l => l.IsInSource) ?? fallbackLocation ?? Location.None;
		if (string.IsNullOrWhiteSpace(variable))
			acc.Add(EnvironmentOnlyWithoutName, location, symbol.Name);
		if (ParameterModel.EnvironmentOnlyConflict(symbol, type) is { } reason)
			acc.Add(EnvironmentOnlyNotSupported, location, symbol.Name, reason);
	}

	/// <summary>Binds an environment-only option into <paramref name="target"/>, which already holds its default.</summary>
	private static void EmitEnvironmentOnlyBinding(CodeWriter w, ParameterModel p, string target, ParseFailure failure)
	{
		if (p.Special != BoolSpecialKind.None)
		{
			w.Line($"{target} = {BoolFromEnvironmentCall(p, null)} ?? {target};");
			return;
		}

		var text = ParamTemp(p, "text");
		w.Line($"var {text} = global::Nullean.Argh.Runtime.ArghEnvironment.Read({Quote(p.EnvVarName!)}, {BoolLiteral(p.EnvTreatEmptyAsUnset)});");
		if (p.IsRequired)
			EmitParseError(w, $"{text} is null", ErrorLine($"Error: missing required environment variable {Escape(p.EnvVarName!)}."), p, failure);
		EmitParseAndAssign(w, p, text, target, failure);
	}

	/// <summary>In <c>FailUnknownLongOption(flagName)</c>: the flag an environment-only option would have had names the variable to set.</summary>
	private static void EmitEnvironmentOnlyOptionErrors(CodeWriter w, IEnumerable<ParameterModel> parameters, Action runHint, string result)
	{
		var variables = new SortedDictionary<string, string>(StringComparer.Ordinal);
		foreach (var p in parameters.Where(static p => p.Kind == ParameterKind.EnvironmentOnly))
		{
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			AddFlagNames(names, p);
			foreach (var name in names.Select(static n => n.ToLowerInvariant()).Where(n => !variables.ContainsKey(n)))
				variables[name] = p.EnvVarName!;
		}

		if (variables.Count == 0)
			return;

		using (w.Switch("flagName.ToLowerInvariant()"))
		{
			foreach (var option in variables)
			{
				using (w.Case(Quote(option.Key)))
				{
					w.Line(ErrorLine($"Error: unknown option '--{Escape(option.Key)}'. Set the environment variable {Escape(option.Value)} instead."));
					runHint();
					w.Return(result);
				}
			}
		}
	}

	/// <summary>The rows of help's "Environment variables:" section: each variable once, required when any option reading it is.</summary>
	private static List<ParameterModel> EnvironmentOnlyRows(IEnumerable<ParameterModel> parameters) =>
		parameters
			.Where(static p => p.Kind == ParameterKind.EnvironmentOnly && !p.IsHidden)
			.GroupBy(static p => p.EnvVarName, StringComparer.Ordinal)
			.Select(
				static g =>
					g.First() with
					{
						IsRequired = g.Any(static p => p.IsRequired),
						Description = g.Select(static p => p.Description).FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d)) ?? ""
					}
			)
			.ToList();

	private static void EmitEnvironmentVariablesSection(CodeWriter w, List<ParameterModel> rows)
	{
		var width = Math.Min(rows.Max(static p => p.EnvVarName!.Length), 40);
		w.Line(HelpSection("Environment variables:"));
		foreach (var p in rows)
		{
			var nameCell = HelpNameCell("Accent", p.EnvVarName!.PadRight(width));
			w.Lines(HelpRowStatements("Out", nameCell, BuildDescriptionSuffix(p, forPositional: false), BuildValidationLine(p), null));
		}
	}

	/// <summary>
	/// The variables <c>__schema</c> lists: those the app documents, then those its environment-only options read. Such a
	/// variable is required when every command that reads it requires it.
	/// </summary>
	private static ImmutableArray<EnvVarDocEntry> SchemaEnvironmentVariables(AppEmitModel app)
	{
		var documented = app.EnvironmentVars.IsDefault ? ImmutableArray<EnvVarDocEntry>.Empty : app.EnvironmentVars;
		var read = app
			.AllCommands
			.SelectMany(cmd =>
			{
				var options = app.InjectionChains.TryGetValue(cmd.RunMethodName, out var chain) ? chain.SelectMany(static o => o.FlatMembers) : [];
				return cmd
					.Parameters
					.Concat(options)
					.Where(static p => p is { Kind: ParameterKind.EnvironmentOnly, IsHiddenInSchema: false })
					.GroupBy(static p => p.EnvVarName!, StringComparer.Ordinal)
					.Select(static g => (Variable: g.Key, Required: g.Any(static p => p.IsRequired), Parameters: g.ToList()));
			})
			.GroupBy(static r => r.Variable, StringComparer.Ordinal)
			.Where(g => documented.All(d => d.Name != g.Key))
			.OrderBy(static g => g.Key, StringComparer.Ordinal)
			.Select(static g =>
			{
				var parameters = g.SelectMany(static r => r.Parameters).ToList();
				var defaults = parameters.Select(GetSchemaDefaultValue).Distinct().ToList();
				return new EnvVarDocEntry(
					g.Key,
					parameters.Select(static p => p.Description).FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d)),
					g.All(static r => r.Required),
					defaults.Count == 1 ? defaults[0] : null
				);
			});
		return documented.AddRange(read);
	}
}
