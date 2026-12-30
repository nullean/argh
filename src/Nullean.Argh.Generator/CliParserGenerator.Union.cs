using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	// ── Union help rows ──────────────────────────────────────────────────────

	/// <summary>
	/// Returns the command's option rows for help, with each union parameter's case properties expanded into
	/// rows of their own: after the selector flag in flag mode (<c>--json-pretty</c>), appended at the end in
	/// argument mode (<c>--pretty</c>, shared by every case that declares it). The description says which cases a row applies to or is
	/// required for.
	/// </summary>
	private static List<ParameterModel> ExpandUnionHelpRows(IEnumerable<ParameterModel> commandFlags, ImmutableArray<ParameterModel> allParameters)
	{
		var rows = new List<ParameterModel>();
		foreach (var p in commandFlags)
		{
			rows.Add(p);
			if (p.ScalarKind == CliScalarKind.Union && !p.UnionIsArgument)
				AddUnionCasePropRows(rows, p);
		}

		foreach (var p in allParameters)
		{
			if (p.Kind == ParameterKind.Positional && p.ScalarKind == CliScalarKind.Union && p.UnionIsArgument)
				AddUnionCasePropRows(rows, p);
		}

		return rows;
	}

	private static void AddUnionCasePropRows(List<ParameterModel> rows, ParameterModel union)
	{
		if (union.UnionCases.IsDefaultOrEmpty)
			return;

		if (!union.UnionIsArgument)
		{
			foreach (var c in union.UnionCases)
				foreach (var prop in c.Properties)
					rows.Add(UnionCasePropHelpRow(
						prop.FlagModeName,
						prop,
						$"{(prop.IsRequired ? "Required" : "Applies")} when --{union.CliLongName} is {c.CliName}."
					) with
					{ IsHidden = union.IsHidden, IsHiddenInSchema = union.IsHiddenInSchema });
			return;
		}

		// Argument mode: one row per distinct prop name, listing every case that declares it.
		var order = new List<string>();
		var byName = new Dictionary<string, (UnionCasePropInfo Prop, List<string> Cases, List<string> RequiredBy)>(StringComparer.OrdinalIgnoreCase);
		foreach (var c in union.UnionCases)
		{
			foreach (var prop in c.Properties)
			{
				if (!byName.TryGetValue(prop.CliName, out var entry))
				{
					entry = (prop, new List<string>(), new List<string>());
					byName[prop.CliName] = entry;
					order.Add(prop.CliName);
				}
				entry.Cases.Add(c.CliName);
				if (prop.IsRequired)
					entry.RequiredBy.Add(c.CliName);
			}
		}

		foreach (var name in order)
		{
			var (prop, cases, requiredBy) = byName[name];
			var allRequire = requiredBy.Count == cases.Count;
			var onlySomeRequire = requiredBy.Count > 0 && !allRequire ? $" Required for {OrList(requiredBy)}." : "";
			rows.Add(UnionCasePropHelpRow(
				prop.CliName,
				prop,
				$"{(allRequire ? "Required" : "Applies")} when <{union.CliLongName}> is {OrList(cases)}.{onlySomeRequire}"
			) with
			{ IsHidden = union.IsHidden, IsHiddenInSchema = union.IsHiddenInSchema });
		}
	}

	private static string OrList(List<string> names) =>
		names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[names.Count - 1];

	private static bool UnionBoolDefaultsTrue(UnionCasePropInfo prop) => prop.Special == BoolSpecialKind.Bool && prop.DefaultValueLiteral == "true";

	private static ParameterModel UnionCasePropHelpRow(string cliName, UnionCasePropInfo prop, string description) =>
		new(
			prop.Name,
			prop.Name,
			cliName,
			ParameterKind.Flag,
			// Shown as --[no-]{flag}, the only way to switch it off.
			UnionBoolDefaultsTrue(prop) ? BoolSpecialKind.NullableBool : prop.Special,
			prop.ScalarKind,
			prop.TypeName,
			EnumTypeFq: prop.EnumTypeFq,
			EnumMemberNames: prop.EnumMemberNames.IsDefault ? ImmutableArray<string>.Empty : prop.EnumMemberNames,
			ParserTypeFq: null,
			CustomValueTypeFq: null,
			IsRequired: false,
			// A plain switch defaults to off, which goes without saying.
			DefaultValueLiteral: prop.Special == BoolSpecialKind.Bool && !UnionBoolDefaultsTrue(prop) ? null : prop.DefaultValueLiteral,
			Description: description,
			ShortOpt: null,
			Aliases: ImmutableArray<string>.Empty,
			EnumMemberCliNames: prop.EnumMemberCliNames,
			Validations: prop.Validations,
			IsUnionCaseProp: true
		);

	private static string UnionCaseChoices(ParameterModel p) => "<" + string.Join("|", p.UnionCases.Select(static c => c.CliName)) + ">";

	// ── Union case property types ────────────────────────────────────────────

	private static bool IsSupportedUnionCasePropType(CliScalarKind sk, BoolSpecialKind bs, string typeName, ITypeSymbol type)
	{
		if (bs == BoolSpecialKind.Bool)
			return true;
		if (type is not INamedTypeSymbol)
			return false;
		if (bs != BoolSpecialKind.None || type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
			return false;
		if (sk == CliScalarKind.Enum)
			return true;
		return sk == CliScalarKind.Primitive && typeName is "string" or "int" or "long" or "float" or "double" or "decimal";
	}

	/// <summary>
	/// A C# literal for the case property's default, valid in a typed local declaration: enum members by name
	/// (<c>global::App.Level.Info</c>), numbers with their exact type. Null when the property has no default.
	/// </summary>
	private static string? UnionCasePropDefaultLiteral(IParameterSymbol p, CliScalarKind sk, BoolSpecialKind bs, string? enumFq)
	{
		if (!p.HasExplicitDefaultValue)
			return bs == BoolSpecialKind.Bool ? "false" : null;
		var v = p.ExplicitDefaultValue;
		if (v is null)
			return p.Type.IsReferenceType ? "null" : "default";
		if (sk == CliScalarKind.Enum && enumFq is not null && p.Type is INamedTypeSymbol enumType)
		{
			foreach (var m in enumType.GetMembers())
			{
				if (m is IFieldSymbol { HasConstantValue: true } f && Equals(f.ConstantValue, v))
					return enumFq + "." + Identifier(f.Name);
			}
			return $"({enumFq})({SymbolDisplay.FormatPrimitive(v, quoteStrings: false, useHexadecimalNumbers: false)})";
		}
		return FormatNumericLiteral(v) ?? SymbolDisplay.FormatPrimitive(v, quoteStrings: true, useHexadecimalNumbers: false);
	}

	/// <summary>Reports AGH0042 for a union case that is a framework type, and AGH0037 for each union case property whose type union case flags cannot bind.</summary>
	private static void ReportUnsupportedUnionCasePropsAcc(DiagnosticAccumulator acc, Location location, ImmutableArray<ParameterModel> parameters)
	{
		foreach (var p in parameters)
		{
			if (p.ScalarKind != CliScalarKind.Union || p.UnionCases.IsDefaultOrEmpty)
				continue;
			foreach (var c in p.UnionCases)
			{
				if (c.TypeFq.StartsWith("global::System.", StringComparison.Ordinal))
				{
					acc.Add(UnionCaseTypeNotSupported, location, p.SymbolName, c.TypeFq.Substring("global::".Length));
					continue;
				}

				foreach (var prop in c.Properties)
					if (prop.UnsupportedTypeDisplay is { } t)
						acc.Add(UnionCasePropTypeNotSupported, location, p.SymbolName, $"'{c.Name}.{prop.Name}' ({t})");
			}
		}
	}

	// ── AGH0036 against global and namespace options ─────────────────────────

	/// <summary>
	/// Reports AGH0036 when a union case flag or flag-mode selector reuses a global or namespace option flag in
	/// the command's scope. The scoped option would consume the token, so the case flag could never bind.
	/// The per-command check (<see cref="ReportUnionFlagCollisionsAcc"/>) cannot see these options.
	/// </summary>
	private static void ValidateUnionFlagsAgainstScopedOptions(DiagnosticSink context, AppEmitModel app)
	{
		foreach (var cmd in app.AllCommands)
		{
			if (cmd.Parameters.IsDefaultOrEmpty || !cmd.Parameters.Any(static p => p.ScalarKind == CliScalarKind.Union))
				continue;

			var scoped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

			void addScope(ImmutableArray<ParameterModel> members, string scope)
			{
				if (members.IsDefaultOrEmpty)
					return;
				foreach (var m in members)
				{
					if (!IsEmittedFlagLike(m.Kind))
						continue;
					foreach (var flag in ExpandFlagStrings(m))
					{
						var name = flag.TrimStart('-');
						if (name.Length > 1 && !scoped.ContainsKey(name))
							scoped[name] = scope;
					}
				}
			}

			if (app.GlobalOptionsModel is { FlattenedMembers: var gm })
				addScope(gm, "global options");
			foreach ((var segment, var nsModel) in GetCommandNamespaceOptionChain(app, cmd.RoutePrefix))
				addScope(nsModel.FlattenedMembers, $"'{segment}' options");
			if (scoped.Count == 0)
				continue;

			var location = cmd.HandlerSpanInfo.ToLocation();
			foreach (var p in cmd.Parameters)
			{
				if (p.ScalarKind != CliScalarKind.Union || p.Kind == ParameterKind.OptionsInjected || p.UnionCases.IsDefaultOrEmpty)
					continue;
				var names = new List<string>();
				if (!p.UnionIsArgument)
					names.Add(p.CliLongName);
				foreach (var c in p.UnionCases)
				{
					foreach (var prop in c.Properties)
					{
						var name = UnionCasePropFlagName(p, prop);
						names.Add(name);
						if (UnionBoolDefaultsTrue(prop))
							names.Add("no-" + name);
					}
				}

				var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach (var name in names)
				{
					if (scoped.TryGetValue(name, out var scope) && reported.Add(name))
						context.ReportDiagnostic(DiagnosticInfo.Create(UnionFlagCollision, location, p.SymbolName, $"--{name} (also in {scope})"));
				}
			}
		}
	}

	// ── AGH0036: union flag name collisions ──────────────────────────────────

	/// <summary>
	/// Reports AGH0036 when a union parameter's case names or case-property flags collide: two cases with the
	/// same CLI name, a case flag that another flag of the command already claims, or (argument mode) one bare
	/// flag name that two cases declare with different types.
	/// </summary>
	private static void ReportUnionFlagCollisionsAcc(DiagnosticAccumulator acc, Location location, ImmutableArray<ParameterModel> parameters)
	{
		var hasUnion = false;
		foreach (var p in parameters)
		{
			if (p.ScalarKind == CliScalarKind.Union && !p.UnionCases.IsDefaultOrEmpty)
			{
				hasUnion = true;
				break;
			}
		}
		if (!hasUnion)
			return;

		// Names claimed by the command's other flags, keyed to the owning parameter's symbol name.
		var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		void claim(string name, string owner)
		{
			if (!string.IsNullOrEmpty(name) && !claimed.ContainsKey(name))
				claimed[name] = owner;
		}

		foreach (var p in parameters)
		{
			if (p.Kind != ParameterKind.Flag || p.ScalarKind == CliScalarKind.Union)
				continue;
			claim(p.CliLongName, p.SymbolName);
			foreach (var al in p.Aliases)
				claim(al, p.SymbolName);
			if (p.Special == BoolSpecialKind.NullableBool)
				claim("no-" + p.CliLongName, p.SymbolName);
		}

		foreach (var p in parameters)
		{
			if (p.ScalarKind == CliScalarKind.Union && !p.UnionIsArgument && p.Kind == ParameterKind.Flag)
				claim(p.CliLongName, p.SymbolName);
		}

		foreach (var p in parameters)
		{
			if (p.ScalarKind != CliScalarKind.Union || p.UnionCases.IsDefaultOrEmpty)
				continue;

			var caseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var c in p.UnionCases)
			{
				if (!caseNames.Add(c.CliName))
					acc.Add(UnionFlagCollision, location, p.SymbolName, $"case '{c.CliName}'");
			}

			// Bare prop names in argument mode may repeat across cases when the type matches; the active case picks.
			var ownPropTypes = new Dictionary<string, (BoolSpecialKind Special, string TypeName)>(StringComparer.OrdinalIgnoreCase);
			foreach (var c in p.UnionCases)
			{
				foreach (var prop in c.Properties)
				{
					var name = p.UnionIsArgument ? prop.CliName : prop.FlagModeName;
					if (p.UnionIsArgument && ownPropTypes.TryGetValue(name, out var seen))
					{
						if (seen.Special != prop.Special || seen.TypeName != prop.TypeName)
							acc.Add(UnionFlagCollision, location, p.SymbolName, $"--{name}");
						continue;
					}

					if (claimed.ContainsKey(name))
						acc.Add(UnionFlagCollision, location, p.SymbolName, $"--{name}");
					else
						claimed[name] = p.SymbolName;
					if (UnionBoolDefaultsTrue(prop))
					{
						if (claimed.ContainsKey("no-" + name))
							acc.Add(UnionFlagCollision, location, p.SymbolName, $"--no-{name}");
						else
							claimed["no-" + name] = p.SymbolName;
					}
					if (p.UnionIsArgument)
						ownPropTypes[name] = (prop.Special, prop.TypeName);
				}
			}
		}
	}
}
