using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static void EmitRootSchemaBlock(CodeWriter w)
	{
		using (w.If("CompletionProtocol.IsSchemaInvocation(args)"))
		{
			w.Line("Console.Out.Write(ArghRuntime.FormatCliSchemaJson());");
			w.Return("0");
		}

		w.Line();
	}

	// The schema document is one nested constructor expression. Each part below returns its expression with relative
	// indentation, and the writer indents the whole where it lands.

	private static void EmitBuildCliSchemaDocumentHierarchical(CodeWriter w, AppEmitModel app, string entryAssemblyName, string entryAssemblyVersion)
	{
		var prefix = app.EnvironmentPrefix;
		var globals = OptionsMembers(app.GlobalOptionsModel);
		var args = new List<string>
		{
			"1",
			Quote(entryAssemblyName),
			Quote(entryAssemblyVersion),
			QuoteOrNull(app.RootSummary),
			"new[] { \"__complete\", \"__completion\", \"__schema\", \"__powershell-module\" }",
			SchemaParametersExpression(globals, ImmutableArray<ParameterModel>.Empty, prefix),
			SchemaDefaultHandlerExpression("root", app.Root, globals, entryAssemblyName, prefix),
			SchemaCommandsExpression(app.Root),
			SchemaNamespacesExpression(app.Root.Children, globals, entryAssemblyName, prefix),
		};
		if (SchemaEnvironmentExpression(app) is { } environment)
			args.Add("Environment: " + environment);
		w.Arrow("internal static ArghCliSchemaDocument BuildCliSchemaDocument()", CodeWriter.ItemList("new ArghCliSchemaDocument(", args, ",", ")", ""));
	}

	/// <summary>
	/// The flags and positionals of a command or options type. One that is an option of an enclosing scope, in <paramref name="inScope"/>,
	/// is listed only there.
	/// </summary>
	private static string SchemaParametersExpression(
		ImmutableArray<ParameterModel> parameters,
		ImmutableArray<ParameterModel> inScope,
		string? environmentPrefix
	)
	{
		var own = parameters.Where(p => p.Kind is ParameterKind.Flag or ParameterKind.Positional && !inScope.Any(o => IsSameOption(o, p)));
		return CodeWriter.NewArray("CliParameterSchema", ExpandUnionSchemaRows(own).Select(p => CliParameterSchemaExpression(p, environmentPrefix)).ToList());
	}

	/// <summary>Whether <paramref name="p"/> is <paramref name="option"/>, inherited by an options or <c>[AsParameters]</c> type.</summary>
	private static bool IsSameOption(ParameterModel option, ParameterModel p) =>
		option.Kind == p.Kind && string.Equals(option.CliLongName, p.CliLongName, StringComparison.OrdinalIgnoreCase) && option.SymbolName ==
			(p.AsParametersClrName ?? p.SymbolName) && option.TypeName == p.TypeName;

	/// <summary>The options of every scope a command is in.</summary>
	private static ImmutableArray<ParameterModel> OptionsInScope(OptionsTypeModel? globals, IEnumerable<NamespaceOptions> namespaces) =>
		OptionsMembers(globals).AddRange(namespaces.SelectMany(static o => o.Model.FlattenedMembers));

	/// <summary>A union's case flags follow its selector, one parameter each.</summary>
	private static List<ParameterModel> ExpandUnionSchemaRows(IEnumerable<ParameterModel> parameters)
	{
		var rows = new List<ParameterModel>();
		foreach (var p in parameters)
		{
			rows.Add(p);
			if (p.ScalarKind == CliScalarKind.Union)
				AddUnionCasePropRows(rows, p);
		}

		return rows;
	}

	/// <summary>The command that runs when the root or a namespace is given no name: a handler of its own, or an alias for a command.</summary>
	private static string SchemaDefaultHandlerExpression(
		string kind,
		RegistryNode node,
		ImmutableArray<ParameterModel> inScope,
		string entryAssemblyName,
		string? environmentPrefix
	)
	{
		if ((node.RootCommand ?? node.RootAlias) is not { } handler)
			return "null";

		// Without the name of the command: the user doesn't type it.
		var usage = string.Join(" ", new[] { entryAssemblyName }.Concat(handler.RoutePrefix).Append(handler.UsageHints)).TrimEnd();
		var args = new List<string>
		{
			Quote(kind),
			QuoteOrNull(handler.SummaryOneLiner),
			QuoteOrNull(handler.RemarksRendered),
			Quote(usage),
			SchemaExamplesExpression(handler.ExamplesRendered),
			SchemaParametersExpression(handler.Parameters, inScope, environmentPrefix),
		};
		if (handler.IsHiddenInSchema)
			args.Add("Hidden: true");
		return CodeWriter.New("CliDefaultHandlerSchema", args);
	}

	private static string SchemaCommandsExpression(RegistryNode node) =>
		CodeWriter.NewArray(
			"CliCommandSchema",
			node
				.Commands
				.Where(static c => !c.IsRootDefault)
				.OrderBy(c => c.CommandName, StringComparer.Ordinal)
				.Select(static c => CommandSchemaMethodName(c) + "()")
				.ToList()
		);

	private static string CommandSchemaMethodName(CommandModel cmd) => "CommandSchema_" + cmd.RunMethodName;

	private static void EmitCommandSchemaMethod(CodeWriter w, CommandInput input)
	{
		w.Arrow(
			$"private static CliCommandSchema {CommandSchemaMethodName(input.Command)}()",
			CliCommandSchemaExpression(input.Command, OptionsInScope(input.GlobalOptions, input.NamespaceOptions), input.AssemblyName, input.EnvironmentPrefix)
		);
		w.Line();
	}

	private static string CliCommandSchemaExpression(
		CommandModel cmd,
		ImmutableArray<ParameterModel> inScope,
		string entryAssemblyName,
		string? environmentPrefix
	)
	{
		var args = new List<string>
		{
			StringArrayExpression(cmd.RoutePrefix.IsDefault ? ImmutableArray<string>.Empty : cmd.RoutePrefix),
			Quote(cmd.CommandName),
			QuoteOrNull(cmd.SummaryOneLiner),
			QuoteOrNull(cmd.RemarksRendered),
			QuoteOrNull(BuildCommandUsageSynopsisTail(cmd, entryAssemblyName)),
			SchemaExamplesExpression(cmd.ExamplesRendered),
			SchemaParametersExpression(cmd.Parameters, inScope, environmentPrefix),
		};
		if (!cmd.CommandAliases.IsDefaultOrEmpty)
			args.Add("Aliases: " + InlineStringArray(cmd.CommandAliases));
		if (cmd.IsHiddenInSchema)
			args.Add("Hidden: true");
		if (cmd.IsDeprecated)
			args.Add("Deprecated: " + SchemaDeprecationExpression(cmd.DeprecationMessage));
		if (cmd.Intent is { } intent)
		{
			var intentParts = new List<string>();
			if (intent.Destructive is bool d)
				intentParts.Add($"Destructive: {BoolLiteral(d)}");
			if (intent.Idempotent is bool i)
				intentParts.Add($"Idempotent: {BoolLiteral(i)}");
			if (intent.Scope is string sc)
				intentParts.Add($"Scope: {Quote(sc)}");
			if (intent.RequiresConfirmation is bool rc)
				intentParts.Add($"RequiresConfirmation: {BoolLiteral(rc)}");
			if (intent.RequiresAuth is bool ra)
				intentParts.Add($"RequiresAuth: {BoolLiteral(ra)}");
			args.Add($"Intent: new CliIntentSchema({string.Join(", ", intentParts)})");
		}

		if (cmd.Output is { } output && !output.Formats.IsDefaultOrEmpty)
		{
			var formatFlag = output.FormatFlag is not null ? $", FormatFlag: {Quote(output.FormatFlag)}" : "";
			args.Add($"Output: new CliOutputSchema(Formats: {InlineStringArray(output.Formats)}{formatFlag})");
		}

		return CodeWriter.New("CliCommandSchema", args);
	}

	private static string SchemaDeprecationExpression(string? message) =>
		message is not null ? $"new CliDeprecationSchema(Message: {Quote(message)})" : "new CliDeprecationSchema()";

	private static string StringArrayExpression(IEnumerable<string> values) => CodeWriter.NewArray("string", values.Select(Quote).ToList());

	private static string SchemaNamespacesExpression(
		List<RegistryNode.NamedCommandNamespaceChild> children,
		ImmutableArray<ParameterModel> inScope,
		string entryAssemblyName,
		string? environmentPrefix
	) =>
		CodeWriter.NewArray(
			"CliNamespaceSchema",
			children
				.OrderBy(c => c.Segment, StringComparer.OrdinalIgnoreCase)
				.Select(ch => CliNamespaceSchemaExpression(ch, inScope, entryAssemblyName, environmentPrefix))
				.ToList()
		);

	private static string CliNamespaceSchemaExpression(
		RegistryNode.NamedCommandNamespaceChild ch,
		ImmutableArray<ParameterModel> enclosing,
		string entryAssemblyName,
		string? environmentPrefix
	)
	{
		var node = ch.Node;
		var options = OptionsMembers(node.CommandNamespaceOptionsModel);
		var inScope = enclosing.AddRange(options);
		return CodeWriter.New(
			"CliNamespaceSchema",
			[
				Quote(ch.Segment),
				QuoteOrNull(ch.SummaryOneLiner),
				QuoteOrNull(FlattenTypeRemarksInnerXml(node.RemarksInnerXml)),
				SchemaParametersExpression(options, enclosing, environmentPrefix),
				SchemaDefaultHandlerExpression("namespace", node, inScope, entryAssemblyName, environmentPrefix),
				SchemaCommandsExpression(node),
				SchemaNamespacesExpression(node.Children, inScope, entryAssemblyName, environmentPrefix),
			]
		);
	}

	private static string FlattenTypeRemarksInnerXml(string? innerXml)
	{
		if (string.IsNullOrWhiteSpace(innerXml))
			return "";
		var wrapped = "<remarks>" + innerXml + "</remarks>";
		return Documentation.ParseMethod(wrapped, CSharpParseOptions.Default).RemarksRendered;
	}

	private static string SchemaExamplesExpression(string? examplesRendered) => StringArrayExpression(SplitExamples(examplesRendered));

	private static IEnumerable<string> SplitExamples(string? examplesRendered) =>
		string.IsNullOrWhiteSpace(examplesRendered)
			? Enumerable.Empty<string>()
			: examplesRendered!.Split(new[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.None).Select(s => s.Trim()).Where(s => s.Length > 0);

	private static string? SchemaEnvironmentExpression(AppEmitModel app)
	{
		var args = new List<string>();
		var variables = SchemaEnvironmentVariables(app);
		if (variables.Length > 0)
		{
			args.Add(
				"Variables: " + CodeWriter.NewArray(
					"CliEnvVarSchema",
					variables.Select(v =>
					{
						var desc = v.Description is not null ? $", Description: {Quote(v.Description)}" : "";
						var req = v.Required ? ", Required: true" : "";
						var defVal = v.DefaultValue is not null ? $", DefaultValue: {Quote(v.DefaultValue)}" : "";
						return $"new CliEnvVarSchema({Quote(v.Name)}{desc}{req}{defVal})";
					}).ToList()
				)
			);
		}

		if (!app.ConfigFiles.IsDefaultOrEmpty)
		{
			args.Add(
				"ConfigFiles: " + CodeWriter.NewArray(
					"CliConfigFileSchema",
					app
						.ConfigFiles
						.Select(c =>
						{
							var desc = c.Description is not null ? $", Description: {Quote(c.Description)}" : "";
							var req = c.Required ? ", Required: true" : "";
							return $"new CliConfigFileSchema({Quote(c.Path)}{desc}{req})";
						})
						.ToList()
				)
			);
		}

		return args.Count == 0 ? null : CodeWriter.New("CliEnvironmentSchema", args);
	}

	private static string CliParameterSchemaExpression(ParameterModel p, string? environmentPrefix = null)
	{
		var role = p.IsConfirmationSkip ? "confirmationSkip" : p.IsDryRun ? "dryRun" : p.Kind == ParameterKind.Positional ? "positional" : "flag";
		// A union selector takes one of its case names, like an enum.
		var type = p.ScalarKind == CliScalarKind.Union ? "enum" : MapToJsonSchemaType(p.ScalarKind, p.TypeName);
		var args = new List<string>
		{
			Quote(role),
			Quote(p.CliLongName),
			p.ShortOpt is char c ? Quote(c.ToString()) : "null",
			Quote(type),
			BoolLiteral(p.IsRequired),
			string.IsNullOrEmpty(p.Description) ? "null" : Quote(p.Description),
		};

		if (GetSchemaDefaultValue(p) is { } defaultVal)
			args.Add($"DefaultValue: {Quote(defaultVal)}");

		if (p.IsCollection)
			args.Add(p.CollectionSeparator is null ? "Repeatable: true" : $"Separator: {Quote(p.CollectionSeparator)}");

		if (!p.Aliases.IsDefaultOrEmpty)
			args.Add("Aliases: " + InlineStringArray(p.Aliases));

		if (p.ScalarKind == CliScalarKind.Union && !p.UnionCases.IsDefaultOrEmpty)
			args.Add("EnumValues: " + InlineStringArray(p.UnionCases.Select(static c => c.CliName)));
		else if (type == "enum" && !p.EnumMemberNames.IsDefaultOrEmpty)
			args.Add("EnumValues: " + InlineStringArray(p.EnumMemberNames.Select((m, i) => ResolveEnumMemberCliName(p.EnumMemberCliNames, i, m))));

		if (p.IsCollection)
		{
			var elemType = MapToJsonSchemaType(p.ElementScalarKind, p.ElementTypeName);
			// elementType only accepts string/integer/number/boolean per the meta-schema; enum members serialize as strings
			if (elemType == "enum")
				elemType = "string";
			args.Add($"ElementType: {Quote(elemType)}");
		}

		if (p.IsHiddenInSchema)
			args.Add("Hidden: true");

		if (p.IsVariadic)
			args.Add("Variadic: true");

		if (p.IsDeprecated)
			args.Add("Deprecated: " + SchemaDeprecationExpression(p.DeprecationMessage));

		var validations = BuildConstraintsExpression(p);
		if (validations != "null")
			args.Add($"Validations: {validations}");

		return $"new CliParameterSchema({string.Join(", ", args)})";
	}

	private static string? GetSchemaDefaultValue(ParameterModel p)
	{
		if (!HasShownDefault(p))
			return null;
		var formatted = FormatDefaultForHelp(p);
		return string.IsNullOrEmpty(formatted) ? null : formatted;
	}

	private static string MapToJsonSchemaType(CliScalarKind sk, string typeName)
	{
		if (sk == CliScalarKind.Enum)
			return "enum";
		if (sk == CliScalarKind.Collection)
			return "array";
		// Parsable types have a type name too, so short and the like are integers
		if (sk is not (CliScalarKind.Primitive or CliScalarKind.Parsable or CliScalarKind.ParsableNumber))
			return "string";

		// GetSimpleTypeName returns nullable variants with a trailing '?' (e.g. "int?", "bool?")
		var t = typeName.TrimEnd('?');
		return t switch
		{
			"String" or "string" or "Char" or "char" => "string",
			"Boolean" or "bool" => "boolean",
			"Int16" or "Int32" or "Int64" or "UInt16" or "UInt32" or "UInt64" or "Byte" or "SByte" or "short" or "int" or "long" or "ushort" or "uint" or "ulong" or "byte" or "sbyte" =>
				"integer",
			"Single" or "Double" or "Decimal" or "float" or "double" or "decimal" => "number",
			_ => "string"
		};
	}

	private static string BuildConstraintsExpression(ParameterModel p)
	{
		var parts = new System.Collections.Generic.List<string>();

		if (!p.Validations.IsDefaultOrEmpty)
		{
			foreach (var v in p.Validations)
			{
				switch (v)
				{
					case RangeConstraint r:
						// cli-schema v1 allows a range with only one bound
						parts.Add($"new CliConstraintSchema(\"range\", Min: {QuoteOrNull(r.MinText)}, Max: {QuoteOrNull(r.MaxText)})");
						break;
					case TimeSpanRangeConstraint ts:
						// CliSchemaJsonWriter writes them as ISO 8601 durations
						parts.Add($"new CliConstraintSchema(\"timeSpanRange\", Min: {ts.MinLiteral}, Max: {ts.MaxLiteral})");
						break;
					case CollectionCountConstraint cc:
						var ccMin = cc.Min.HasValue ? $"\"{cc.Min.Value}\"" : "null";
						var ccMax = cc.Max.HasValue ? $"\"{cc.Max.Value}\"" : "null";
						parts.Add($"new CliConstraintSchema(\"count\", Min: {ccMin}, Max: {ccMax})");
						break;
					case StringLengthConstraint sl:
						var slMin = sl.Min.HasValue ? $"\"{sl.Min.Value}\"" : "null";
						var slMax = sl.Max.HasValue ? $"\"{sl.Max.Value}\"" : "null";
						parts.Add($"new CliConstraintSchema(\"length\", Min: {slMin}, Max: {slMax})");
						break;
					case RegexConstraint re:
						parts.Add($"new CliConstraintSchema(\"regex\", Pattern: {Quote(re.Pattern)})");
						break;
					case AllowedValuesConstraint av:
						parts.Add($"new CliConstraintSchema(\"allowed\", Values: {InlineStringArray(ConstantsAsTyped(p, av.Values))})");
						break;
					case DeniedValuesConstraint dv:
						parts.Add($"new CliConstraintSchema(\"denied\", Values: {InlineStringArray(ConstantsAsTyped(p, dv.Values))})");
						break;
					case EmailConstraint:
						parts.Add("new CliConstraintSchema(\"email\")");
						break;
					case UrlConstraint:
						parts.Add("new CliConstraintSchema(\"url\")");
						break;
					case UriSchemeConstraint us:
						parts.Add($"new CliConstraintSchema(\"uriScheme\", Values: {InlineStringArray(us.Schemes)})");
						break;
					case FileExtensionsConstraint fe:
						parts.Add($"new CliConstraintSchema(\"fileExtensions\", Values: {InlineStringArray(fe.Extensions.Select(static e => "." + e))})");
						break;
					case ExistingPathConstraint:
						parts.Add("new CliConstraintSchema(\"existing\")");
						break;
					case NonExistingPathConstraint:
						parts.Add("new CliConstraintSchema(\"nonExisting\")");
						break;
					case RejectSymbolicLinksConstraint:
						parts.Add("new CliConstraintSchema(\"rejectSymbolicLinks\")");
						break;
					// [Files], [Directories] and [AllowEmpty] are Argh behaviours, not cli-schema v1 constraint kinds, so
					// like expandUserProfile they are left out. The match count is a plain count constraint.
					case GlobKindConstraint:
					case GlobAllowEmptyConstraint:
						break;
					case GlobMatchCountConstraint gm:
						var gmMin = gm.Min.HasValue ? $"\"{gm.Min.Value}\"" : "null";
						var gmMax = gm.Max.HasValue ? $"\"{gm.Max.Value}\"" : "null";
						parts.Add($"new CliConstraintSchema(\"count\", Min: {gmMin}, Max: {gmMax})");
						break;
				}
			}
		}

		// enumValues is for the type enum only; a collection of enums is an array of strings
		var restricted = !p.Validations.IsDefaultOrEmpty && p.Validations.Any(static v => v is AllowedValuesConstraint);
		if (p.IsCollection && !restricted && ElementEnumValues(p).ToList() is { Count: > 0 } members)
			parts.Add($"new CliConstraintSchema(\"allowed\", Values: {InlineStringArray(members)})");

		// expandUserProfile is an Argh path-expansion behaviour, not a cli-schema constraint kind — omit it

		if (parts.Count == 0)
			return "null";

		return $"new CliConstraintSchema[] {{ {string.Join(", ", parts)} }}";
	}
}
