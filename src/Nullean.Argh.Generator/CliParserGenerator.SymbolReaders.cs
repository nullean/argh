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
	private static bool HasDefaultCommandAttribute(IMethodSymbol method)
	{
		foreach (var ad in method.GetAttributes())
		{
			if (ad.AttributeClass?.Name == "DefaultCommandAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() == "Nullean.Argh")
				return true;
		}

		return false;
	}

	private static bool HasCommandIntrinsicAttribute(IMethodSymbol method)
	{
		foreach (var ad in method.GetAttributes())
		{
			if (ad.AttributeClass?.Name == "CommandIntrinsicAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() == "Nullean.Argh")
				return true;
		}

		return false;
	}

	private static (bool HideHelp, bool HideSchema) GetHiddenFlags(ISymbol symbol)
	{
		foreach (var ad in AttributesOf(symbol))
		{
			if (ad.AttributeClass?.Name == "HiddenAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() == "Nullean.Argh")
			{
				bool help = true, schema = false;
				foreach (var na in ad.NamedArguments)
				{
					if (na.Key == "Help" && na.Value.Value is bool h)
						help = h;
					if (na.Key == "Schema" && na.Value.Value is bool s)
						schema = s;
				}
				return (help, schema);
			}
		}

		return (false, false);
	}

	private static string? TryGetCommandNameAttribute(IMethodSymbol method)
	{
		foreach (var ad in method.GetAttributes())
		{
			if (
				ad.AttributeClass?.Name == "CommandNameAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() ==
					"Nullean.Argh" && ad.ConstructorArguments.Length >= 1 && ad.ConstructorArguments[0].Value is string name && !string.IsNullOrWhiteSpace(name)
			)
				return name;
		}

		return null;
	}

	private static ImmutableArray<string> TryGetCommandAliasesFromAttribute(IMethodSymbol method)
	{
		foreach (var ad in method.GetAttributes())
		{
			if (
				ad.AttributeClass?.Name == "CommandNameAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() ==
					"Nullean.Argh" && ad.ConstructorArguments.Length >= 2
			)
			{
				var aliasArg = ad.ConstructorArguments[1];
				if (aliasArg.Kind == TypedConstantKind.Array)
				{
					var builder = ImmutableArray.CreateBuilder<string>();
					foreach (var v in aliasArg.Values)
					{
						if (v.Value is string s && !string.IsNullOrWhiteSpace(s))
							builder.Add(s);
					}
					return builder.ToImmutable();
				}
			}
		}

		return ImmutableArray<string>.Empty;
	}

	private static (string? VarName, bool TreatEmptyAsUnset) GetEnvAttribute(ISymbol symbol)
	{
		foreach (var ad in AttributesOf(symbol))
		{
			if (
				ad.AttributeClass?.Name == "EnvAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() ==
					"Nullean.Argh" && ad.ConstructorArguments.Length >= 1 && ad.ConstructorArguments[0].Value is string varName &&
				!string.IsNullOrWhiteSpace(varName)
			)
			{
				var treatEmpty = true;
				foreach (var na in ad.NamedArguments)
				{
					if (na.Key == "TreatEmptyAsUnset" && na.Value.Value is bool b)
						treatEmpty = b;
				}
				return (varName, treatEmpty);
			}
		}
		return (null, true);
	}

	private static (bool IsDeprecated, string? Message) TryGetObsoleteAttribute(ISymbol symbol)
	{
		foreach (var ad in AttributesOf(symbol))
		{
			if (ad.AttributeClass?.Name is "ObsoleteAttribute" or "Obsolete" && (ad.AttributeClass.ContainingNamespace?.ToDisplayString() is "System" or ""))
			{
				var msg = ad.ConstructorArguments.Length >= 1 && ad.ConstructorArguments[0].Value is string s && !string.IsNullOrWhiteSpace(s) ? s : null;
				return (true, msg);
			}
		}

		return (false, null);
	}

	private const string DocNs = "Nullean.Argh.Documentation";

	private static CommandIntentData? TryGetCommandIntentData(IMethodSymbol method)
	{
		bool? destructive = null, idempotent = null, requiresConfirmation = null, requiresAuth = null;
		string? scope = null;

		foreach (var ad in method.GetAttributes())
		{
			if (ad.AttributeClass?.ContainingNamespace?.ToDisplayString() != DocNs)
				continue;

			switch (ad.AttributeClass.Name)
			{
				case "CommandIntentAttribute":
					{
						// Constructor arg 0 is the Intent flags enum (underlying int)
						// Destructive=1, Idempotent=2, RequiresConfirmation=4
						var flagsInt = 0;
						if (ad.ConstructorArguments.Length >= 1 && ad.ConstructorArguments[0].Value is int f)
							flagsInt = f;
						if ((flagsInt & 1) != 0)
							destructive = true;
						if ((flagsInt & 2) != 0)
							idempotent = true;
						if ((flagsInt & 4) != 0)
							requiresConfirmation = true;
						break;
					}
				case "MutationScopeAttribute":
					{
						// Constructor arg 0 is MutationScope enum: 0=File, 1=Directory, 2=Global
						if (ad.ConstructorArguments.Length >= 1 && ad.ConstructorArguments[0].Value is int s)
							scope = s switch
							{
								0 => "file",
								1 => "directory",
								2 => "global",
								_ => null
							};
						break;
					}
				case "RequiresAuthAttribute":
					requiresAuth = true;
					break;
			}
		}

		if (destructive is null && idempotent is null && requiresConfirmation is null && requiresAuth is null && scope is null)
			return null;
		return new CommandIntentData(destructive, idempotent, scope, requiresConfirmation, requiresAuth);
	}

	private static (bool IsOutput, ImmutableArray<string> ExplicitFormats) TryGetCommandOutputAttribute(ISymbol symbol)
	{
		foreach (var ad in AttributesOf(symbol))
		{
			if (ad.AttributeClass?.Name == "CommandOutputAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() == DocNs)
			{
				var formats = ImmutableArray<string>.Empty;
				if (ad.ConstructorArguments.Length >= 1 && ad.ConstructorArguments[0].Kind == TypedConstantKind.Array)
				{
					var builder = ImmutableArray.CreateBuilder<string>();
					foreach (var v in ad.ConstructorArguments[0].Values)
					{
						if (v.Value is string s && !string.IsNullOrWhiteSpace(s))
							builder.Add(s);
					}
					formats = builder.ToImmutable();
				}
				return (true, formats);
			}
		}
		return (false, ImmutableArray<string>.Empty);
	}

	private static bool HasConfirmationSkipAttribute(ISymbol symbol)
	{
		foreach (var ad in AttributesOf(symbol))
		{
			if (ad.AttributeClass?.Name == "ConfirmationSkipAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() == DocNs)
				return true;
		}
		return false;
	}

	private static bool HasDryRunAttribute(ISymbol symbol)
	{
		foreach (var ad in AttributesOf(symbol))
		{
			if (ad.AttributeClass?.Name == "DryRunAttribute" && ad.AttributeClass.ContainingNamespace?.ToDisplayString() == DocNs)
				return true;
		}
		return false;
	}

	private static CommandOutputData? BuildCommandOutputFromParameters(ImmutableArray<ParameterModel> parameters)
	{
		foreach (var p in parameters)
		{
			if (!p.IsCommandOutput)
				continue;
			var flagName = "--" + p.CliLongName;
			ImmutableArray<string> formats;
			if (!p.CommandOutputExplicitFormats.IsDefaultOrEmpty)
				formats = p.CommandOutputExplicitFormats;
			else if (p.ScalarKind == CliScalarKind.Enum && !p.EnumMemberNames.IsDefaultOrEmpty)
			{
				// Resolve CLI names the same way the help/schema emitter does
				var builder = ImmutableArray.CreateBuilder<string>(p.EnumMemberNames.Length);
				for (var i = 0; i < p.EnumMemberNames.Length; i++)
					builder.Add(ResolveEnumMemberCliName(p.EnumMemberCliNames, i, p.EnumMemberNames[i]));
				formats = builder.ToImmutable();
			}
			else
				formats = ImmutableArray<string>.Empty;
			return new CommandOutputData(formats, flagName);
		}
		return null;
	}

	/// <summary>Reads each <c>new CliEnvVar(…)</c> and <c>new CliConfigFile(…)</c> in the call's arrays or collection expressions.</summary>
	private static AIDocumentEnvironmentVariables? AnalyzeDocumentEnvironmentVariables(
		InvocationExpressionSyntax invocation,
		SemanticModel model,
		string filePath,
		int spanStart
	)
	{
		var variables = ImmutableArray.CreateBuilder<EnvVarDocEntry>();
		var configFiles = ImmutableArray.CreateBuilder<ConfigFileDocEntry>();
		foreach (var creation in invocation.ArgumentList.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
		{
			if (model.GetOperation(creation) is not IObjectCreationOperation { Type: { } type, Arguments: var arguments })
				continue;

			// Defaults that the call leaves out are arguments here too.
			object? Constant(string parameter) =>
				arguments.FirstOrDefault(a => a.Parameter?.Name == parameter)?.Value.ConstantValue is { HasValue: true } constant ? constant.Value : null;

			var description = Constant("description") as string;
			var required = Constant("required") is true;
			if (type.Name == "CliEnvVar" && Constant("name") is string name)
				variables.Add(new EnvVarDocEntry(name, description, required, Constant("defaultValue") as string));
			else if (type.Name == "CliConfigFile" && Constant("path") is string path)
				configFiles.Add(new ConfigFileDocEntry(path, description, required));
		}

		return variables.Count == 0 && configFiles.Count == 0
			? null
			: new AIDocumentEnvironmentVariables(filePath, spanStart, variables.ToImmutable(), configFiles.ToImmutable());
	}

	private static ExpressionSyntax? TryGetPropertyInitializerValueSyntax(IPropertySymbol prop)
	{
		foreach (var syntaxRef in prop.DeclaringSyntaxReferences)
		{
			if (syntaxRef.GetSyntax() is PropertyDeclarationSyntax { Initializer: { Value: var expr } })
				return expr;
			if (syntaxRef.GetSyntax() is ParameterSyntax { Default: { Value: var parameterDefault } })
				return parameterDefault;
		}

		return null;
	}

	private static ExpressionSyntax? TryGetInitializerValueSyntax(ISymbol member) => member switch
	{
		IPropertySymbol property => TryGetPropertyInitializerValueSyntax(property),
		IFieldSymbol field => TryGetFieldInitializerValueSyntax(field),
		_ => null
	};

	/// <summary>
	/// Whether a member of this compilation has an initializer that is a default. The <c>null!</c> or <c>default!</c> that only
	/// silences the compiler on a non-nullable reference isn't.
	/// </summary>
	private static bool HasInitializer(ISymbol member, ITypeSymbol type)
	{
		var value = TryGetInitializerValueSyntax(member);
		while (value is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } or ParenthesizedExpressionSyntax)
			value = value is PostfixUnaryExpressionSyntax suppressed ? suppressed.Operand : ((ParenthesizedExpressionSyntax)value).Expression;
		return value is not null &&
			!(type.IsReferenceType &&
				(value.IsKind(SyntaxKind.NullLiteralExpression) || value.IsKind(SyntaxKind.DefaultLiteralExpression) || value.IsKind(
					SyntaxKind.DefaultExpression
				)));
	}

	/// <summary>The name of a member in generated code, with an <c>@</c> when it's a C# keyword.</summary>
	private static string Identifier(string name) => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;

	private static ExpressionSyntax? TryGetFieldInitializerValueSyntax(IFieldSymbol field)
	{
		foreach (var syntaxRef in field.DeclaringSyntaxReferences)
		{
			if (syntaxRef.GetSyntax() is VariableDeclaratorSyntax { Initializer: { Value: var expr } })
				return expr;
		}

		return null;
	}

	/// <summary>
	/// Some initializer shapes yield a bare enum member name (e.g. <c>Information</c>). Emit must use a type-qualified form.
	/// </summary>
	private static string? QualifyOptionsEnumDefaultLiteral(string? literal, CliScalarKind sk, string? enumFq, ImmutableArray<string> enumMembers)
	{
		if (literal is null || sk != CliScalarKind.Enum || string.IsNullOrEmpty(enumFq))
			return literal;
		if (literal.StartsWith("global::", StringComparison.Ordinal) || literal.StartsWith("(", StringComparison.Ordinal))
			return literal;
		if (literal.Contains("::", StringComparison.Ordinal))
			return literal;
		foreach (var m in enumMembers)
		{
			if (!string.Equals(m, literal, StringComparison.Ordinal))
				continue;
			return enumFq + "." + Identifier(literal);
		}

		return literal;
	}

	private static bool EnumConstantValuesEqual(object fieldConst, object literalConst)
	{
		if (Equals(fieldConst, literalConst))
			return true;
		try
		{
			return Convert.ToDecimal(fieldConst, CultureInfo.InvariantCulture) == Convert.ToDecimal(literalConst, CultureInfo.InvariantCulture);
		}
		catch
		{
			return false;
		}
	}

	private static string? TryFormatInitializerOperation(IOperation? op, INamedTypeSymbol? enumTypeHint = null, ITypeSymbol? targetType = null)
	{
		// The compiler folds `= -1.5`, `= 60 * 60` and `= double.NaN`; the literal takes the member's type (`= 5` on a long is 5L)
		if (op?.ConstantValue is { HasValue: true, Value: { } folded })
		{
			if (ConvertNumeric(folded, UnwrapNullable(targetType)) is { } number)
				return FormatNumericLiteral(number);
			// The value of a named constant: its name may be private.
			if (FormatTextLiteral(folded) is { } text)
				return text;
		}

		while (op is IConversionOperation conv)
			op = conv.Operand;
		while (op is IParenthesizedOperation paren)
			op = paren.Operand;

		switch (op)
		{
			case IFieldReferenceOperation { Field: { ContainingType.TypeKind: TypeKind.Enum } ef }:
				return ef.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			case IFieldReferenceOperation { Field: { HasConstantValue: true, Type: { TypeKind: TypeKind.Enum } constantType } constant }:
				return constantType
					.GetMembers()
					.OfType<IFieldSymbol>()
					.FirstOrDefault(m => m.HasConstantValue && Equals(m.ConstantValue, constant.ConstantValue))?.ToDisplayString(
					SymbolDisplayFormat.FullyQualifiedFormat
				);
			case IFieldReferenceOperation { Field: { HasConstantValue: true } constant }:
				return FormatNumericLiteral(constant.ConstantValue);
			case ILiteralOperation lit when lit.ConstantValue.HasValue && lit.ConstantValue.Value is { } v:
				{
					var enm = lit.Type is INamedTypeSymbol litEnum && litEnum.TypeKind == TypeKind.Enum
						? litEnum
						: enumTypeHint is { TypeKind: TypeKind.Enum } hintEnum ? hintEnum : null;
					if (enm is not null)
					{
						foreach (var m in enm.GetMembers())
						{
							if (m is not IFieldSymbol fld || !fld.HasConstantValue)
								continue;
							if (EnumConstantValuesEqual(fld.ConstantValue, lit.ConstantValue.Value))
								return fld.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
						}

						return null;
					}

					return FormatTextLiteral(v) ?? FormatNumericLiteral(v) ?? "default";
				}
			default:
				return null;
		}
	}

	private static string? FormatTextLiteral(object value) => value switch
	{
		string or char => SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false),
		bool b => BoolLiteral(b),
		_ => null
	};

	/// <summary>
	/// Resolves a <see cref="SemanticModel"/> for <paramref name="tree"/> even when it does not belong to
	/// <paramref name="compilation"/> directly. In multi-project solution builds (e.g. Rider/VS design-time
	/// builds, which use <see cref="CompilationReference"/> instead of metadata for ProjectReferences), a
	/// symbol's <c>DeclaringSyntaxReferences</c> can point at a syntax tree that only lives in a *referenced*
	/// project's compilation. Calling <c>compilation.GetSemanticModel</c> on such a tree throws
	/// <see cref="ArgumentException"/> ("SyntaxTree is not part of the compilation"). We walk compilation
	/// references to find the compilation that actually owns the tree, and return <c>null</c> if none does
	/// (e.g. plain metadata references) so callers can degrade gracefully instead of crashing the generator.
	/// </summary>
	private static SemanticModel? TryGetSemanticModelForSyntaxTree(Compilation compilation, SyntaxTree tree)
	{
		if (compilation.ContainsSyntaxTree(tree))
			return compilation.GetSemanticModel(tree);

		foreach (var reference in compilation.References)
		{
			if (reference is not CompilationReference compilationReference)
				continue;
			var model = TryGetSemanticModelForSyntaxTree(compilationReference.Compilation, tree);
			if (model is not null)
				return model;
		}

		return null;
	}

	private static string? TryFormatOptionsInitializerExpression(Compilation compilation, ExpressionSyntax expr, ITypeSymbol? enumTypeHint = null)
	{
		var model = TryGetSemanticModelForSyntaxTree(compilation, expr.SyntaxTree);
		if (model is null)
			return null;
		var hint = enumTypeHint is INamedTypeSymbol namedHint && namedHint.TypeKind == TypeKind.Enum ? namedHint : null;
		var fromOp = TryFormatInitializerOperation(model.GetOperation(expr), hint, enumTypeHint);
		if (fromOp is not null)
			return fromOp;

		// Fallback when IOperation shape is unexpected (e.g. some enum constant shapes in property initializers).
		var sym = model.GetSymbolInfo(expr).Symbol;
		if (sym is IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } ef)
			return ef.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

		return null;
	}

	private static string? TryGetInitializerLiteral(ISymbol member, ITypeSymbol type, Compilation compilation) =>
		TryGetInitializerValueSyntax(member) is { } expr ? TryFormatOptionsInitializerExpression(compilation, expr, type) : null;

	/// <summary>
	/// Where the default of a member of <paramref name="BoundType"/> comes from: <paramref name="Member"/>, which for an overridden
	/// property is the last override.
	/// </summary>
	private sealed record DefaultSource(ISymbol Member, INamedTypeSymbol BoundType);

	/// <summary>
	/// The members of a type and its base types, those of the base first. One that a derived type overrides keeps its place, attributes
	/// and docs, but takes the default of the override. One that is hidden with <c>new</c> is replaced.
	/// </summary>
	private static List<(ISymbol Member, DefaultSource Default)> MembersBaseFirst(INamedTypeSymbol type, Func<ISymbol, bool> isBindable, StringComparer names)
	{
		var chain = new Stack<INamedTypeSymbol>();
		for (var t = type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
			chain.Push(t);

		var members = new List<(ISymbol Member, DefaultSource Default)>();
		foreach (var member in chain.SelectMany(static t => t.GetMembers()).Where(isBindable))
		{
			var source = new DefaultSource(member, type);
			var i = members.FindIndex(m => names.Equals(m.Member.Name, member.Name));
			if (i < 0)
				members.Add((member, source));
			else if (member.IsOverride)
				members[i] = (members[i].Member, source);
			else if (!SymbolEqualityComparer.Default.Equals(members[i].Member.ContainingType, member.ContainingType))
				members[i] = (member, source);
		}
		return members;
	}

	private static bool IsBindableOption(ISymbol member) =>
		member is { DeclaredAccessibility: Accessibility.Public, IsStatic: false } and (IFieldSymbol or IPropertySymbol
		{
			IsIndexer: false,
			GetMethod: not null,
			SetMethod: not null
		});

	private static ParameterModel FromOption(ISymbol member, DefaultSource source, Compilation compilation) =>
		member is IPropertySymbol property
			? ParameterModel.FromOptionsProperty(property, source, compilation)
			: ParameterModel.FromOptionsField((IFieldSymbol)member, source, compilation);

	/// <summary>
	/// Whether a constructor of the type, or of a base type, may give a member another value than its initializer does. Goes by syntax, as
	/// a false alarm only means that the default is read at run time.
	/// </summary>
	private static bool IsSetByConstructor(DefaultSource source)
	{
		for (var type = source.BoundType; type is not null; type = type.BaseType)
			foreach (var constructor in type.InstanceConstructors)
				if (
					constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is ConstructorDeclarationSyntax syntax &&
					!(constructor.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(constructor.Parameters[0].Type, type)) && ConstructorEffects.Of(
						syntax
					).Overlaps([source.Member.Name, ConstructorEffects.Any])
				)
					return true;

		// A derived record gives the positional members of its base in `: Base(5)`.
		return !SymbolEqualityComparer.Default.Equals(source.Member.ContainingType, source.BoundType) && source
			.Member
			.DeclaringSyntaxReferences
			.FirstOrDefault()?.GetSyntax() is ParameterSyntax;
	}

	private static OptionsTypeModel? BuildOptionsTypeModel(INamedTypeSymbol type, Compilation compilation)
	{
		var members = type
			.GetMembers()
			.Where(IsBindableOption)
			.Select(member => FromOption(member, new DefaultSource(member, type), compilation))
			.ToImmutableArray();

		var typeFq = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		var typeMetaName = GetMetadataNameStatic(type);
		var baseNames = CollectBaseTypeMetadataNames(type);
		var flattenedMembers = BuildFlattenedOptionsMembers(type, compilation);
		var bestCtorParamOrder = ComputeBestCtorParamOrder(type, flattenedMembers);
		var isPublic = type.DeclaredAccessibility == Accessibility.Public;
		var isGeneric = type.TypeParameters.Length > 0;

		if (members.IsEmpty)
			return new OptionsTypeModel(
				typeFq,
				typeMetaName,
				baseNames,
				ImmutableArray<ParameterModel>.Empty,
				flattenedMembers,
				bestCtorParamOrder,
				isPublic,
				isGeneric
			);

		return new OptionsTypeModel(typeFq, typeMetaName, baseNames, members, flattenedMembers, bestCtorParamOrder, isPublic, isGeneric);
	}

	private static ImmutableArray<ParameterModel> BuildFlattenedOptionsMembers(INamedTypeSymbol type, Compilation compilation) =>
		MembersBaseFirst(type, IsBindableOption, StringComparer.OrdinalIgnoreCase).Select(m => FromOption(m.Member, m.Default, compilation)).ToImmutableArray();

	/// <summary>Pre-computes the parameter name order for the best public non-empty constructor (for symbol-free emit).</summary>
	private static ImmutableArray<string>? ComputeBestCtorParamOrder(INamedTypeSymbol type, ImmutableArray<ParameterModel> members)
	{
		if (members.IsDefaultOrEmpty)
			return null;
		var byName = new HashSet<string>(members.Select(m => m.SymbolName), StringComparer.OrdinalIgnoreCase);
		IMethodSymbol? bestCtor = null;
		foreach (var ctor in type.InstanceConstructors)
		{
			if (ctor.DeclaredAccessibility != Accessibility.Public)
				continue;
			if (ctor.Parameters.Length == 0)
				continue;
			if (!ctor.Parameters.All(p => byName.Contains(p.Name)))
				continue;
			if (bestCtor is null || ctor.Parameters.Length > bestCtor.Parameters.Length)
				bestCtor = ctor;
		}
		if (bestCtor is null)
			return null;
		// A constructor that leaves members over is only needed when there is no parameterless one.
		if (bestCtor.Parameters.Length != members.Length && type.InstanceConstructors.Any(IsPublicParameterless))
			return null;
		var b = ImmutableArray.CreateBuilder<string>(bestCtor.Parameters.Length);
		foreach (var p in bestCtor.Parameters)
			b.Add(p.Name);
		return b.MoveToImmutable();
	}

	private static bool IsPublicParameterless(IMethodSymbol ctor) => ctor.DeclaredAccessibility == Accessibility.Public && ctor.Parameters.IsEmpty;

	private static string GetMetadataNameStatic(ITypeSymbol t) => t.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

	private static ImmutableArray<string> CollectBaseTypeMetadataNames(INamedTypeSymbol type)
	{
		var b = ImmutableArray.CreateBuilder<string>();
		var current = type.BaseType;
		while (current is not null && current.SpecialType != SpecialType.System_Object)
		{
			b.Add(GetMetadataNameStatic(current));
			current = current.BaseType;
		}
		foreach (var iface in type.AllInterfaces)
			b.Add(GetMetadataNameStatic(iface));
		return b.ToImmutable();
	}

	private static bool IsInjectedType(ITypeSymbol type)
	{
		if (type is INamedTypeSymbol named && named.TypeKind == TypeKind.Struct)
		{
			var fq = named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			return fq == "global::System.Threading.CancellationToken";
		}

		return false;
	}

	private static bool IsInjected(IParameterSymbol p) => IsInjectedType(p.Type);

	private static bool HasArgumentAttribute(IParameterSymbol p)
	{
		foreach (var attr in AttributesOf(p))
		{
			if (attr.AttributeClass?.Name == "ArgumentAttribute")
				return true;
		}

		return false;
	}

	private static bool HasArgumentAttribute(IPropertySymbol p)
	{
		foreach (var attr in p.GetAttributes())
		{
			if (attr.AttributeClass?.Name == "ArgumentAttribute")
				return true;
		}

		return false;
	}

	private static bool HasAsParametersAttribute(IParameterSymbol p)
	{
		foreach (var attr in p.GetAttributes())
		{
			if (attr.AttributeClass?.Name == "AsParametersAttribute")
				return true;
		}

		return false;
	}

	private static string? GetAsParametersPrefix(IParameterSymbol p)
	{
		foreach (var attr in p.GetAttributes())
		{
			if (attr.AttributeClass?.Name != "AsParametersAttribute")
				continue;
			if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string s && !string.IsNullOrWhiteSpace(s))
				return s.Trim();
		}

		return null;
	}

	private static bool TryUnwrapCollectionType(ITypeSymbol type, out ITypeSymbol elementType)
	{
		elementType = null!;
		switch (type)
		{
			case IArrayTypeSymbol { IsSZArray: true } arr:
				elementType = arr.ElementType;
				return true;
			case INamedTypeSymbol named:
				{
					var def = named.OriginalDefinition;
					var fq = def.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
					if (
						fq is "global::System.Collections.Generic.IEnumerable<T>" or "global::System.Collections.Generic.IReadOnlyList<T>" or "global::System.Collections.Generic.IReadOnlyCollection<T>" or "global::System.Collections.Generic.IReadOnlySet<T>" or "global::System.Collections.Generic.ICollection<T>" or "global::System.Collections.Generic.IList<T>" or "global::System.Collections.Generic.ISet<T>" or "global::System.Collections.Generic.List<T>" or "global::System.Collections.Generic.HashSet<T>" or "global::System.Collections.Immutable.ImmutableArray<T>"
					)
					{
						if (named.TypeArguments.Length == 1)
						{
							elementType = named.TypeArguments[0];
							return true;
						}
					}

					return false;
				}
			default:
				return false;
		}
	}

	/// <summary>
	/// The attributes of a parameter or member. A constructor parameter also has those of the property it initializes, so
	/// <c>[property: Range(1, 5)]</c> on a positional record counts like <c>[Range(1, 5)]</c>, which wins when both are there.
	/// </summary>
	private static ImmutableArray<AttributeData> AttributesOf(ISymbol symbol)
	{
		var own = symbol.GetAttributes();
		if (
			symbol is not IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } ctor } ||
			TryFindCtorMirroredProperty(ctor.ContainingType, symbol.Name)?.GetAttributes() is not { IsEmpty: false } mirrored
		)
			return own;

		return own.AddRange(mirrored.Where(m => !own.Any(o => SymbolEqualityComparer.Default.Equals(o.AttributeClass, m.AttributeClass))));
	}

	private static string? TryGetCollectionSeparatorFromAttribute(ISymbol symbol)
	{
		foreach (var attr in AttributesOf(symbol))
		{
			if (attr.AttributeClass?.Name != "CollectionSyntaxAttribute")
				continue;
			foreach (var na in attr.NamedArguments)
			{
				if (na.Key == "Separator" && na.Value.Value is string s && s.Length > 0)
					return s;
			}
		}

		return null;
	}

	private static IPropertySymbol? TryFindCtorMirroredProperty(INamedTypeSymbol type, string ctorParameterName)
	{
		foreach (var member in type.GetMembers())
		{
			if (member is not IPropertySymbol prop)
				continue;
			if (!string.Equals(prop.Name, ctorParameterName, StringComparison.OrdinalIgnoreCase))
				continue;
			return prop;
		}

		return null;
	}

	private static IMethodSymbol? TryGetPrimaryConstructor(INamedTypeSymbol type)
	{
		IMethodSymbol? best = null;
		foreach (var m in type.GetMembers())
		{
			if (m is not IMethodSymbol { MethodKind: MethodKind.Constructor } ctor)
				continue;
			if (ctor.IsStatic)
				continue;
			if (ctor.DeclaredAccessibility != Accessibility.Public)
				continue;
			if (best is null || ctor.Parameters.Length > best.Parameters.Length)
				best = ctor;
		}

		return best;
	}

	private static bool IsInitOnlySettable(IPropertySymbol prop)
	{
		if (prop.IsStatic)
			return false;
		if (prop.GetMethod is null)
			return false;
		var set = prop.SetMethod;
		if (set is null)
			return false;
		return set.IsInitOnly;
	}

	/// <summary>Properties eligible for [AsParameters] object-initializer binding (init or normal setter).</summary>
	private static bool IsSettableForAsParameters(IPropertySymbol prop)
	{
		if (prop.IsStatic)
			return false;
		if (prop.GetMethod is null)
			return false;
		return prop.SetMethod is not null;
	}
}
