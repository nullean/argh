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
	private sealed record ParameterModel(
		string SymbolName,
		string LocalVarName,
		string CliLongName,
		ParameterKind Kind,
		BoolSpecialKind Special,
		CliScalarKind ScalarKind,
		string TypeName,
		string? EnumTypeFq,
		EquatableArray<string> EnumMemberNames,
		string? ParserTypeFq,
		string? CustomValueTypeFq,
		bool IsRequired,
		string? DefaultValueLiteral,
		string Description,
		char? ShortOpt,
		EquatableArray<string> Aliases,
		bool IsCollection = false,
		string? CollectionSeparator = null,
		CliScalarKind ElementScalarKind = CliScalarKind.Primitive,
		string ElementTypeName = "string",
		string? ElementEnumTypeFq = null,
		EquatableArray<string> ElementEnumMemberNames = default,
		EquatableArray<string> EnumMemberCliNames = default,
		EquatableArray<string> ElementEnumMemberCliNames = default,
		string? ElementParserTypeFq = null,
		string? ElementCustomValueTypeFq = null,
		/// <summary>The declared element type of a collection, such as <c>int?</c>.</summary>
		string? ElementTypeFq = null,
		/// <summary>The <c>T</c> of the <c>IArgumentParser&lt;T&gt;</c> the custom parser is called through (see <see cref="ParserValueType"/>).</summary>
		string? ParserValueTypeFq = null,
		string? FullDeclaredTypeFq = null,
		string? AsParametersOwnerParamName = null,
		int AsParametersMemberOrder = -1,
		string? AsParametersTypeFq = null,
		bool AsParametersUseInit = false,
		string? AsParametersClrName = null,
		bool CollectionTargetIsArray = false,
		bool CollectionTargetIsSet = false,
		/// <summary>True when the declared collection type is <c>ImmutableArray&lt;T&gt;</c> (built with <c>CreateRange</c>; counted with <c>Length</c>).</summary>
		bool CollectionTargetIsImmutableArray = false,
		/// <summary>True when the declared collection type is <c>IEnumerable&lt;T&gt;</c>, which has no <c>Count</c> member to check count constraints against.</summary>
		bool CollectionTargetIsEnumerable = false,
		/// <summary>True when the declared collection type uses NRT annotation (e.g. <c>IReadOnlySet&lt;int&gt;?</c>). Optional params with this shape default to null when no values were parsed.</summary>
		bool DeclaredNullableAnnotated = false,
		bool ElementIsValueType = false,
		EquatableArray<EnumMemberDoc> EnumMemberDocs = default,
		EquatableArray<EnumMemberDoc> ElementEnumMemberDocs = default,
		bool ExpandUserProfileBeforeBind = false,
		EquatableArray<ValidationConstraint> Validations = default,
		bool IsHidden = false,
		bool IsHiddenInSchema = false,
		bool IsVariadic = false,
		/// <summary>
		/// True when the property is from a cross-assembly type (DeclaringSyntaxReferences empty) and has no
		/// detectable static default. The emit uses <c>new T().PropName</c> at runtime for the initial value.
		/// </summary>
		bool UsesRuntimeDefault = false,
		/// <summary>The type whose initializer or constructor sets the default of <see cref="UsesRuntimeDefault"/>.</summary>
		string? RuntimeDefaultTypeFq = null,
		/// <summary>The member has the C# <c>required</c> modifier, so a <c>new T()</c> that leaves it out doesn't compile.</summary>
		bool HasRequiredModifier = false,
		/// <summary>
		/// True when the source property/parameter is a nullable reference type (NRT, e.g. <c>string?</c>,
		/// <c>FileInfo?</c>) as opposed to a value-type <c>Nullable&lt;T&gt;</c> (e.g. <c>int?</c>).
		/// Used by <see cref="GetCSharpCliType"/> to emit <c>string?</c> even when <see cref="UsesRuntimeDefault"/>
		/// is true, preventing CS8600 when the runtime default for a nullable property is <c>null</c>.
		/// </summary>
		bool IsNullableAnnotated = false,
		bool IsConfirmationSkip = false,
		bool IsDryRun = false,
		bool IsCommandOutput = false,
		EquatableArray<string> CommandOutputExplicitFormats = default,
		bool IsDeprecated = false,
		string? DeprecationMessage = null,
		// ── Union support ───────────────────────────────────────────────────────
		/// <summary>Fully-qualified name of the union type (e.g. <c>My.Ns.OutputFormat</c>). Null when not a union.</summary>
		string? UnionTypeFq = null,
		/// <summary>Ordered list of cases in the union (each case may have zero or more properties).</summary>
		EquatableArray<UnionCaseInfo> UnionCases = default,
		/// <summary>When true the union case is selected positionally (like <c>[Argument]</c>); when false (default) selected via <c>--format &lt;case&gt;</c>.</summary>
		bool UnionIsArgument = false,
		/// <summary>
		/// True when this parameter is a complex class type (e.g. global-options DTO) that the generator
		/// will later promote to <see cref="ParameterKind.OptionsInjected"/>. At the per-invocation
		/// analysis step the kind is still <see cref="ParameterKind.Flag"/>; this flag lets the argument-
		/// order validator skip it so it does not trigger AGH0003.
		/// </summary>
		bool IsOptionsInjectionCandidate = false,
		/// <summary>The type, when the parameter can only bind if it turns out to be an options type.</summary>
		string? UnsupportedType = null,
		/// <summary>True for a help-only row describing one union case property (e.g. <c>--json-pretty</c>).</summary>
		bool IsUnionCaseProp = false,
		string? EnvVarName = null,
		bool EnvTreatEmptyAsUnset = true
	)
	{
		// ── shared helpers ──────────────────────────────────────────────────────

		private static ImmutableArray<EnumMemberDoc> TryGetEnumDocs(ITypeSymbol type, Compilation? compilation)
		{
			var t = type;
			if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nul)
				t = nul.TypeArguments[0];
			return t is INamedTypeSymbol en ? GetEnumMemberDocs(en, compilation) : default;
		}

		private static void ClassifyScalarUnified(
			ITypeSymbol type,
			ISymbol attributeHost,
			BoolSpecialKind bs,
			bool isSeparateType,
			out CliScalarKind sk,
			out string typeName,
			out string? enumFq,
			out ImmutableArray<string> enumMembers,
			out string? parserFq,
			out string? customValueTypeFq
		)
		{
			if (isSeparateType)
				ClassifyScalarForType(type, attributeHost, bs, out sk, out typeName, out enumFq, out enumMembers, out parserFq, out customValueTypeFq);
			else
				ClassifyScalar((IParameterSymbol)attributeHost, bs, out sk, out typeName, out enumFq, out enumMembers, out parserFq, out customValueTypeFq);
		}

		private static ParameterModel BuildCollectionParameterModel(
			ITypeSymbol collectionType,
			ITypeSymbol elementType,
			ISymbol attributeHost,
			ParameterKind kind,
			string cliLongName,
			string localVarName,
			string symbolName,
			bool isSeparateType,
			string? defaultLiteral,
			string description,
			AsParametersMeta? asParams,
			DefaultSource? defaultSource = null,
			char? flagShortOpt = null,
			ImmutableArray<string> synopsisAliasesFromSummary = default,
			bool isVariadic = false,
			DiagnosticAccumulator? reportAcc = null,
			Location? reportFallbackLocation = null,
			Compilation? compilation = null
		)
		{
			ClassifyScalarForType(
				elementType,
				attributeHost,
				BoolSpecialKind.None,
				out var elemSk,
				out var elemTn,
				out var eFq,
				out var eMem,
				out var pFq,
				out var cFq
			);
			var eCliMem = elemSk == CliScalarKind.Enum ? TryGetEnumCliNames(elementType) : default;
			var elemEnumDocs = elemSk == CliScalarKind.Enum ? TryGetEnumDocs(elementType, compilation) : default;
			if (reportAcc is not null)
				ReportFilesystemPathAttributeIssues(
					attributeHost,
					CliScalarKind.Collection,
					symbolName,
					reportAcc,
					reportFallbackLocation,
					filesystemScalarKind: elemSk
				);
			var sep = TryGetCollectionSeparatorFromAttribute(attributeHost);
			// A constructor parameter's only default is null, which its declared type shows already.
			var (required, usesRuntimeDefault, _) = defaultSource is not null
				? ReadDefault(defaultSource, collectionType, BoolSpecialKind.None, null)
				: (ComputeRequired((IParameterSymbol)attributeHost, BoolSpecialKind.None), false, null);
			var defFq = (collectionType as INamedTypeSymbol)?.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? "";
			var synopsisAliasesResolved = synopsisAliasesFromSummary.IsDefault ? ImmutableArray<string>.Empty : synopsisAliasesFromSummary;
			var fq = collectionType.ToDisplayString(FullyQualifiedFormatWithNullableRefAnnotations);
			// With nullable disabled, `string[] tags = null` is oblivious but means what `string[]? tags = null` means:
			// null when no values are given. Its generated local gets the `?` so the null stays warning-free.
			var obliviousNullDefault = collectionType.NullableAnnotation == NullableAnnotation.None &&
				attributeHost is IParameterSymbol { HasExplicitDefaultValue: true, ExplicitDefaultValue: null };
			if (obliviousNullDefault)
				fq += "?";
			var declaredNullableAnnotated = collectionType.NullableAnnotation == NullableAnnotation.Annotated || obliviousNullDefault;
			var collValidations = ReadValidationConstraints(attributeHost, CliScalarKind.Collection, elemTn, isCollection: true, elementScalarKind: elemSk);
			var expandProfileElem = TryReadExpandUserProfileBeforeBind(attributeHost, elemSk);
			// Variadic positionals and params arrays always allow zero items by C# params convention.
			// Minimum count enforcement is handled via CollectionCountConstraint ([MinLength]).
			if (isVariadic || attributeHost is IParameterSymbol { IsParams: true })
				required = false;
			var (isOutputColl, outputFormatsColl) = TryGetCommandOutputAttribute(attributeHost);
			var (isDeprecatedColl, deprecationMsgColl) = TryGetObsoleteAttribute(attributeHost);
			var (_colHideHelp, _colHideSchema) = GetHiddenFlags(attributeHost);
			var (envVar, envTreatEmptyAsUnset) = GetEnvAttribute(attributeHost);
			return new ParameterModel(
				symbolName,
				localVarName,
				cliLongName,
				kind,
				BoolSpecialKind.None,
				CliScalarKind.Collection,
				"values",
				null,
				ImmutableArray<string>.Empty,
				null,
				null,
				required,
				defaultLiteral,
				description,
				flagShortOpt,
				synopsisAliasesResolved,
				IsCollection: true,
				CollectionSeparator: sep,
				ElementScalarKind: elemSk,
				ElementTypeName: elemTn,
				ElementEnumTypeFq: eFq,
				ElementEnumMemberNames: eMem,
				ElementEnumMemberCliNames: eCliMem,
				ElementParserTypeFq: pFq,
				ElementCustomValueTypeFq: cFq,
				ElementTypeFq: elementType.ToDisplayString(FullyQualifiedFormatWithNullableRefAnnotations),
				UsesRuntimeDefault: usesRuntimeDefault,
				RuntimeDefaultTypeFq: usesRuntimeDefault ? RuntimeDefaultType(defaultSource!) : null,
				HasRequiredModifier: attributeHost is not IParameterSymbol && IsRequiredMember(attributeHost),
				FullDeclaredTypeFq: fq,
				CollectionTargetIsArray: collectionType is IArrayTypeSymbol,
				CollectionTargetIsSet: defFq is "global::System.Collections.Generic.IReadOnlySet<T>" or "global::System.Collections.Generic.ISet<T>" or "global::System.Collections.Generic.HashSet<T>",
				CollectionTargetIsImmutableArray: defFq == "global::System.Collections.Immutable.ImmutableArray<T>",
				CollectionTargetIsEnumerable: defFq == "global::System.Collections.Generic.IEnumerable<T>",
				DeclaredNullableAnnotated: declaredNullableAnnotated,
				ElementIsValueType: elementType.IsValueType,
				ElementEnumMemberDocs: elemEnumDocs,
				AsParametersOwnerParamName: asParams?.OwnerParamName,
				AsParametersMemberOrder: asParams?.MemberOrder ?? -1,
				AsParametersTypeFq: asParams?.TypeFq,
				AsParametersUseInit: asParams?.UseInit ?? false,
				AsParametersClrName: asParams?.ClrName,
				ExpandUserProfileBeforeBind: expandProfileElem,
				Validations: collValidations,
				IsHidden: _colHideHelp,
				IsHiddenInSchema: _colHideSchema,
				IsVariadic: isVariadic,
				IsConfirmationSkip: HasConfirmationSkipAttribute(attributeHost),
				IsDryRun: HasDryRunAttribute(attributeHost),
				IsCommandOutput: isOutputColl,
				CommandOutputExplicitFormats: outputFormatsColl,
				IsDeprecated: isDeprecatedColl,
				DeprecationMessage: deprecationMsgColl,
				EnvVarName: envVar,
				EnvTreatEmptyAsUnset: envTreatEmptyAsUnset
			);
		}

		// ── five factory methods ─────────────────────────────────────────────

		public static ParameterModel From(
			IParameterSymbol p,
			DiagnosticAccumulator? reportAcc = null,
			Location? reportFallbackLocation = null,
			Compilation? compilation = null
		)
		{
			var isArg = HasArgumentAttribute(p);

			if (IsInjectedStatic(p))
				return new ParameterModel(
					p.Name,
					SafeLocalName(p.Name),
					Naming.ToCliLongName(p.Name),
					ParameterKind.Injected,
					BoolSpecialKind.None,
					CliScalarKind.Primitive,
					"CancellationToken",
					null,
					ImmutableArray<string>.Empty,
					null,
					null,
					false,
					null,
					"",
					null,
					ImmutableArray<string>.Empty
				);

			var kind = isArg ? ParameterKind.Positional : ParameterKind.Flag;
			ReportEnvironmentOnlyIssues(p, p.Type, reportAcc, reportFallbackLocation);
			ReportTypeIssues(p, p.Type, reportAcc, reportFallbackLocation, out var unsupportedType, isParameter: true);
			var bs = ClassifyBool(p.Type);
			if (TryUnwrapCollectionType(p.Type, out var elemType) && bs == BoolSpecialKind.None && TryParserTypeFqFromSymbol(p) is null)
			{
				var isVariadic = isArg && p.Type is IArrayTypeSymbol;
				var defLitColl = TryGetDefaultLiteral(p, BoolSpecialKind.None);
				return BuildCollectionParameterModel(
					p.Type,
					elemType,
					p,
					kind,
					Naming.ToCliLongName(p.Name),
					SafeLocalName(p.Name),
					p.Name,
					isSeparateType: false,
					defLitColl,
					"",
					asParams: null,
					isVariadic: isVariadic,
					reportAcc: reportAcc,
					reportFallbackLocation: reportFallbackLocation,
					compilation: compilation
				);
			}

			ClassifyScalarUnified(
				p.Type,
				p,
				bs,
				isSeparateType: false,
				out var sk,
				out var typeName,
				out var enumFq,
				out var enumMembers,
				out var parserFq,
				out var customValFq
			);
			if (reportAcc is not null)
				ReportFilesystemPathAttributeIssues(p, sk, p.Name, reportAcc, reportFallbackLocation);

			var required = ComputeRequired(p, bs);
			var defLit = TryGetDefaultLiteral(p, bs);
			var enumDocs = sk == CliScalarKind.Enum ? TryGetEnumDocs(p.Type, compilation) : default;
			var enumCliNames = sk == CliScalarKind.Enum ? TryGetEnumCliNames(p.Type) : default;
			var validations = ReadValidationConstraints(p, sk, typeName);
			var expandProf = TryReadExpandUserProfileBeforeBind(p, sk);
			var (isOutputP, outputFormatsP) = TryGetCommandOutputAttribute(p);
			var (isDeprecatedP, deprecationMsgP) = TryGetObsoleteAttribute(p);
			// Union fields
			var unionTypeFq = sk == CliScalarKind.Union && p.Type is INamedTypeSymbol unionT
				? unionT.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
				: null;
			var unionCases = sk == CliScalarKind.Union && p.Type is INamedTypeSymbol unionT2 ? GetUnionCasesFromSymbol(unionT2) : default;
			var unionIsArg = sk == CliScalarKind.Union && isArg;
			// Complex class types (e.g. global-options DTOs) fall through to Primitive/string; mark them
			// so the argument-order validator can skip them (they become OptionsInjected in the collect step).
			var isOIC = sk == CliScalarKind.Primitive && bs == BoolSpecialKind.None && p.Type is { TypeKind: TypeKind.Class, SpecialType: SpecialType.None };
			var (_paramHideHelp, _paramHideSchema) = GetHiddenFlags(p);
			var (_paramEnvVar, _paramEnvEmpty) = GetEnvAttribute(p);
			return new ParameterModel(
				p.Name,
				SafeLocalName(p.Name),
				Naming.ToCliLongName(p.Name),
				EnvironmentOnlyOr(kind, p, sk),
				bs,
				sk,
				typeName,
				enumFq,
				enumMembers,
				parserFq,
				customValFq,
				required,
				defLit,
				"",
				null,
				ImmutableArray<string>.Empty,
				EnumMemberCliNames: enumCliNames,
				EnumMemberDocs: enumDocs,
				ExpandUserProfileBeforeBind: expandProf,
				Validations: validations,
				ParserValueTypeFq: ParserValueType(p, p.Type),
				IsHidden: _paramHideHelp,
				IsHiddenInSchema: _paramHideSchema,
				UnsupportedType: unsupportedType,
				IsConfirmationSkip: HasConfirmationSkipAttribute(p),
				IsDryRun: HasDryRunAttribute(p),
				IsCommandOutput: isOutputP,
				CommandOutputExplicitFormats: outputFormatsP,
				IsDeprecated: isDeprecatedP,
				DeprecationMessage: deprecationMsgP,
				UnionTypeFq: unionTypeFq,
				UnionCases: unionCases,
				UnionIsArgument: unionIsArg,
				IsOptionsInjectionCandidate: isOIC,
				// Level? keeps its ? even with a default, so an unset value binds null rather than the enum's zero
				IsNullableAnnotated: IsNullableValueType(p.Type),
				EnvVarName: _paramEnvVar,
				EnvTreatEmptyAsUnset: _paramEnvEmpty
			);
		}

		public static ParameterModel FromOptionsProperty(IPropertySymbol prop, DefaultSource source, Compilation compilation)
		{
			var rawSummary = Documentation.GetSummaryLine(prop, compilation);
			var doc = ParseOptionsFlagDocumentation(rawSummary);
			var derivedLongNameProp = Naming.ToCliLongName(prop.Name);
			var effectiveLongNameProp = doc.ExplicitLongName ?? derivedLongNameProp;
			var bs = ClassifyBool(prop.Type);
			if (TryUnwrapCollectionType(prop.Type, out var elemType) && bs == BoolSpecialKind.None && TryParserTypeFqFromSymbol(prop) is null)
			{
				return BuildCollectionParameterModel(
					prop.Type,
					elemType,
					prop,
					ParameterKind.Flag,
					effectiveLongNameProp,
					SafeLocalName(prop.Name),
					prop.Name,
					isSeparateType: true,
					defaultLiteral: null,
					doc.Description,
					asParams: null,
					defaultSource: source,
					flagShortOpt: doc.ShortOpt,
					synopsisAliasesFromSummary: doc.Aliases,
					compilation: compilation
				);
			}

			ClassifyScalarUnified(
				prop.Type,
				prop,
				bs,
				isSeparateType: true,
				out var sk,
				out var typeName,
				out var enumFq,
				out var enumMembers,
				out var parserFq,
				out var customValFq
			);
			var (required, usesRuntimeDefault, defaultLiteral) = ReadDefault(source, prop.Type, bs, compilation);
			var enumDocs = sk == CliScalarKind.Enum ? TryGetEnumDocs(prop.Type, compilation) : default;
			var enumCliNames = sk == CliScalarKind.Enum ? TryGetEnumCliNames(prop.Type) : default;
			var validations = ReadValidationConstraints(prop, sk, typeName);
			var defLit = QualifyOptionsEnumDefaultLiteral(defaultLiteral, sk, enumFq, enumMembers);
			var expandProf = TryReadExpandUserProfileBeforeBind(prop, sk);
			var unionTypeFqProp = sk == CliScalarKind.Union && prop.Type is INamedTypeSymbol unionTp
				? unionTp.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
				: null;
			var unionCasesProp = sk == CliScalarKind.Union && prop.Type is INamedTypeSymbol unionTp2 ? GetUnionCasesFromSymbol(unionTp2) : default;
			var (_propHideHelp, _propHideSchema) = GetHiddenFlags(prop);
			var (_propEnvVar, _propEnvEmpty) = GetEnvAttribute(prop);
			return new ParameterModel(
				prop.Name,
				SafeLocalName(prop.Name),
				effectiveLongNameProp,
				EnvironmentOnlyOr(ParameterKind.Flag, prop, sk),
				bs,
				sk,
				typeName,
				enumFq,
				enumMembers,
				parserFq,
				customValFq,
				required,
				defLit,
				doc.Description,
				doc.ShortOpt,
				doc.Aliases,
				EnumMemberCliNames: enumCliNames,
				EnumMemberDocs: enumDocs,
				ExpandUserProfileBeforeBind: expandProf,
				Validations: validations,
				ParserValueTypeFq: ParserValueType(prop, prop.Type),
				IsHidden: _propHideHelp,
				IsHiddenInSchema: _propHideSchema,
				UsesRuntimeDefault: usesRuntimeDefault,
				RuntimeDefaultTypeFq: usesRuntimeDefault ? RuntimeDefaultType(source) : null,
				HasRequiredModifier: IsRequiredMember(prop),
				IsNullableAnnotated: prop.Type.NullableAnnotation == NullableAnnotation.Annotated ||
					prop.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T },
				IsConfirmationSkip: HasConfirmationSkipAttribute(prop),
				IsDryRun: HasDryRunAttribute(prop),
				IsCommandOutput: TryGetCommandOutputAttribute(prop).IsOutput,
				CommandOutputExplicitFormats: TryGetCommandOutputAttribute(prop).ExplicitFormats,
				IsDeprecated: TryGetObsoleteAttribute(prop).IsDeprecated,
				DeprecationMessage: TryGetObsoleteAttribute(prop).Message,
				UnionTypeFq: unionTypeFqProp,
				UnionCases: unionCasesProp,
				EnvVarName: _propEnvVar,
				EnvTreatEmptyAsUnset: _propEnvEmpty
			);
		}

		public static ParameterModel FromOptionsField(IFieldSymbol field, DefaultSource source, Compilation compilation)
		{
			var rawSummary = Documentation.GetSummaryLine(field, compilation);
			var doc = ParseOptionsFlagDocumentation(rawSummary);
			var derivedLongNameField = Naming.ToCliLongName(field.Name);
			var effectiveLongNameField = doc.ExplicitLongName ?? derivedLongNameField;
			var bs = ClassifyBool(field.Type);
			if (TryUnwrapCollectionType(field.Type, out var elemType) && bs == BoolSpecialKind.None && TryParserTypeFqFromSymbol(field) is null)
			{
				return BuildCollectionParameterModel(
					field.Type,
					elemType,
					field,
					ParameterKind.Flag,
					effectiveLongNameField,
					SafeLocalName(field.Name),
					field.Name,
					isSeparateType: true,
					defaultLiteral: null,
					doc.Description,
					asParams: null,
					defaultSource: source,
					flagShortOpt: doc.ShortOpt,
					synopsisAliasesFromSummary: doc.Aliases,
					compilation: compilation
				);
			}

			ClassifyScalarUnified(
				field.Type,
				field,
				bs,
				isSeparateType: true,
				out var sk,
				out var typeName,
				out var enumFq,
				out var enumMembers,
				out var parserFq,
				out var customValFq
			);
			var (required, usesRuntimeDefault, defaultLiteral) = ReadDefault(source, field.Type, bs, compilation);
			var enumCliNames = sk == CliScalarKind.Enum ? TryGetEnumCliNames(field.Type) : default;
			var validations = ReadValidationConstraints(field, sk, typeName);
			var defLit = QualifyOptionsEnumDefaultLiteral(defaultLiteral, sk, enumFq, enumMembers);
			var expandProf = TryReadExpandUserProfileBeforeBind(field, sk);
			var (_fieldHideHelp, _fieldHideSchema) = GetHiddenFlags(field);
			var (_fieldEnvVar, _fieldEnvEmpty) = GetEnvAttribute(field);
			return new ParameterModel(
				field.Name,
				SafeLocalName(field.Name),
				effectiveLongNameField,
				ParameterKind.Flag,
				bs,
				sk,
				typeName,
				enumFq,
				enumMembers,
				parserFq,
				customValFq,
				required,
				defLit,
				doc.Description,
				doc.ShortOpt,
				doc.Aliases,
				EnumMemberDocs: sk == CliScalarKind.Enum ? TryGetEnumDocs(field.Type, compilation) : default,
				EnumMemberCliNames: enumCliNames,
				ExpandUserProfileBeforeBind: expandProf,
				Validations: validations,
				ParserValueTypeFq: ParserValueType(field, field.Type),
				IsHidden: _fieldHideHelp,
				IsHiddenInSchema: _fieldHideSchema,
				UsesRuntimeDefault: usesRuntimeDefault,
				RuntimeDefaultTypeFq: usesRuntimeDefault ? RuntimeDefaultType(source) : null,
				HasRequiredModifier: IsRequiredMember(field),
				IsNullableAnnotated: field.Type.NullableAnnotation == NullableAnnotation.Annotated ||
					field.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T },
				EnvVarName: _fieldEnvVar,
				EnvTreatEmptyAsUnset: _fieldEnvEmpty
			);
		}
		public static ParameterModel FromAsParametersCtorParameter(
			string methodParamName,
			string typeFq,
			INamedTypeSymbol containingType,
			IParameterSymbol cp,
			string namePrefix,
			int memberOrder,
			Compilation? compilation,
			CSharpParseOptions parseOptions,
			DiagnosticAccumulator? reportAcc = null,
			Location? reportFallbackLocation = null
		)
		{
			if (IsInjectedType(cp.Type))
			{
				var injCli = namePrefix + Naming.ToCliLongName(cp.Name);
				var injLocal = SafeLocalName(methodParamName + "__" + cp.Name);
				return new ParameterModel(
					cp.Name,
					injLocal,
					injCli,
					ParameterKind.Injected,
					BoolSpecialKind.None,
					CliScalarKind.Primitive,
					"CancellationToken",
					null,
					ImmutableArray<string>.Empty,
					null,
					null,
					false,
					null,
					"",
					null,
					ImmutableArray<string>.Empty,
					AsParametersOwnerParamName: methodParamName,
					AsParametersMemberOrder: memberOrder,
					AsParametersTypeFq: typeFq,
					AsParametersUseInit: false,
					AsParametersClrName: cp.Name
				);
			}

			var isArg = HasArgumentAttribute(cp);
			var kind = isArg ? ParameterKind.Positional : ParameterKind.Flag;
			ReportEnvironmentOnlyIssues(cp, cp.Type, reportAcc, reportFallbackLocation);
			ReportTypeIssues(cp, cp.Type, reportAcc, reportFallbackLocation, out _);
			var bs = ClassifyBool(cp.Type);
			var cli = namePrefix + Naming.ToCliLongName(cp.Name);
			var local = SafeLocalName(methodParamName + "__" + cp.Name);
			var desc = Documentation.GetParamDocFromType(containingType, cp.Name, compilation);
			if (string.IsNullOrWhiteSpace(desc))
			{
				var pxml = cp.GetDocumentationCommentXml();
				if (string.IsNullOrWhiteSpace(pxml))
					pxml = Documentation.GetDocumentationXmlFromMetadataReference(cp, compilation);
				if (!string.IsNullOrWhiteSpace(pxml))
				{
					desc = Documentation.GetParamDocFromXmlFragment(pxml, cp.Name);
					if (string.IsNullOrWhiteSpace(desc))
						desc = Documentation.GetTypeSummaryLine(pxml);
				}
			}

			if (string.IsNullOrWhiteSpace(desc))
				desc = Documentation.GetTypeSummaryLine(TryExtractDocumentationFromParameterTrivia(cp));
			var meta = new AsParametersMeta(methodParamName, memberOrder, typeFq, UseInit: false, cp.Name);
			if (TryUnwrapCollectionType(cp.Type, out var elemType) && bs == BoolSpecialKind.None && TryParserTypeFqFromSymbol(cp) is null)
			{
				var isVariadicCp = isArg && cp.Type is IArrayTypeSymbol;
				var defLitColl = TryGetDefaultLiteral(cp, BoolSpecialKind.None);
				return BuildCollectionParameterModel(
					cp.Type,
					elemType,
					cp,
					kind,
					cli,
					local,
					cp.Name,
					isSeparateType: false,
					defLitColl,
					desc,
					meta,
					isVariadic: isVariadicCp,
					reportAcc: reportAcc,
					reportFallbackLocation: cp.Locations.FirstOrDefault() ?? reportFallbackLocation,
					compilation: compilation
				);
			}

			ClassifyScalarUnified(
				cp.Type,
				cp,
				bs,
				isSeparateType: false,
				out var sk,
				out var typeName,
				out var enumFq,
				out var enumMembers,
				out var parserFq,
				out var customValFq
			);
			if (reportAcc is not null)
				ReportFilesystemPathAttributeIssues(cp, sk, cp.Name, reportAcc, cp.Locations.FirstOrDefault() ?? reportFallbackLocation);

			var required = ComputeRequired(cp, bs);
			var defLit = TryGetDefaultLiteral(cp, bs);
			var enumCliNames = sk == CliScalarKind.Enum ? TryGetEnumCliNames(cp.Type) : default;
			var validations = ReadValidationConstraints(cp, sk, typeName);
			var expandProf = TryReadExpandUserProfileBeforeBind(cp, sk);
			var (isDeprecatedCp, deprecationMsgCp) = TryGetObsoleteAttribute(cp);
			var (isOutputCp, outputFormatsCp) = TryGetCommandOutputAttribute(cp);
			var (cpEnvVar, cpEnvEmpty) = GetEnvAttribute(cp);
			return new ParameterModel(
				cp.Name,
				local,
				cli,
				EnvironmentOnlyOr(kind, cp, sk),
				bs,
				sk,
				typeName,
				enumFq,
				enumMembers,
				parserFq,
				customValFq,
				required,
				defLit,
				desc,
				null,
				ImmutableArray<string>.Empty,
				EnumMemberDocs: sk == CliScalarKind.Enum ? TryGetEnumDocs(cp.Type, compilation) : default,
				EnumMemberCliNames: enumCliNames,
				AsParametersOwnerParamName: methodParamName,
				AsParametersMemberOrder: memberOrder,
				AsParametersTypeFq: typeFq,
				AsParametersUseInit: false,
				AsParametersClrName: cp.Name,
				ExpandUserProfileBeforeBind: expandProf,
				Validations: validations,
				ParserValueTypeFq: ParserValueType(cp, cp.Type),
				IsConfirmationSkip: HasConfirmationSkipAttribute(cp),
				IsDryRun: HasDryRunAttribute(cp),
				IsCommandOutput: isOutputCp,
				CommandOutputExplicitFormats: outputFormatsCp,
				IsHidden: GetHiddenFlags(cp).HideHelp,
				IsHiddenInSchema: GetHiddenFlags(cp).HideSchema,
				IsDeprecated: isDeprecatedCp,
				DeprecationMessage: deprecationMsgCp,
				IsNullableAnnotated: IsNullableValueType(cp.Type),
				EnvVarName: cpEnvVar,
				EnvTreatEmptyAsUnset: cpEnvEmpty
			);
		}

		public static ParameterModel FromAsParametersInitProperty(
			string methodParamName,
			string typeFq,
			IPropertySymbol prop,
			DefaultSource source,
			string namePrefix,
			int memberOrder,
			Compilation? compilation,
			CSharpParseOptions parseOptions,
			DiagnosticAccumulator? reportAcc = null,
			Location? reportFallbackLocation = null
		)
		{
			if (IsInjectedType(prop.Type))
			{
				var injCli = namePrefix + Naming.ToCliLongName(prop.Name);
				var injLocal = SafeLocalName(methodParamName + "__" + prop.Name);
				return new ParameterModel(
					prop.Name,
					injLocal,
					injCli,
					ParameterKind.Injected,
					BoolSpecialKind.None,
					CliScalarKind.Primitive,
					"CancellationToken",
					null,
					ImmutableArray<string>.Empty,
					null,
					null,
					false,
					null,
					"",
					null,
					ImmutableArray<string>.Empty,
					AsParametersOwnerParamName: methodParamName,
					AsParametersMemberOrder: memberOrder,
					AsParametersTypeFq: typeFq,
					AsParametersUseInit: true,
					AsParametersClrName: prop.Name
				);
			}

			var isArg = HasArgumentAttribute(prop);
			var kind = isArg ? ParameterKind.Positional : ParameterKind.Flag;
			ReportEnvironmentOnlyIssues(prop, prop.Type, reportAcc, reportFallbackLocation);
			ReportTypeIssues(prop, prop.Type, reportAcc, reportFallbackLocation, out _);
			var bs = ClassifyBool(prop.Type);
			var local = SafeLocalName(methodParamName + "__" + prop.Name);
			var rawSummary = Documentation.GetSummaryLine(prop, compilation);
			var doc = ParseOptionsFlagDocumentation(rawSummary);
			var derivedCli = namePrefix + Naming.ToCliLongName(prop.Name);
			var cli = doc.ExplicitLongName is not null ? namePrefix + doc.ExplicitLongName : derivedCli;
			var meta = new AsParametersMeta(methodParamName, memberOrder, typeFq, UseInit: true, prop.Name);
			if (TryUnwrapCollectionType(prop.Type, out var elemType) && bs == BoolSpecialKind.None && TryParserTypeFqFromSymbol(prop) is null)
			{
				var isVariadicProp = isArg && prop.Type is IArrayTypeSymbol;
				return BuildCollectionParameterModel(
					prop.Type,
					elemType,
					prop,
					kind,
					cli,
					local,
					prop.Name,
					isSeparateType: true,
					defaultLiteral: null,
					doc.Description,
					meta,
					source,
					flagShortOpt: doc.ShortOpt,
					synopsisAliasesFromSummary: doc.Aliases,
					isVariadic: isVariadicProp,
					reportAcc: reportAcc,
					reportFallbackLocation: prop.Locations.FirstOrDefault() ?? reportFallbackLocation,
					compilation: compilation
				);
			}

			ClassifyScalarUnified(
				prop.Type,
				prop,
				bs,
				isSeparateType: true,
				out var sk,
				out var typeName,
				out var enumFq,
				out var enumMembers,
				out var parserFq,
				out var customValFq
			);
			if (reportAcc is not null)
				ReportFilesystemPathAttributeIssues(prop, sk, prop.Name, reportAcc, prop.Locations.FirstOrDefault() ?? reportFallbackLocation);

			var (required, usesRuntimeDefault, defaultLiteral) = ReadDefault(source, prop.Type, bs, compilation);
			var defLit = QualifyOptionsEnumDefaultLiteral(defaultLiteral, sk, enumFq, enumMembers);
			var enumCliNames = sk == CliScalarKind.Enum ? TryGetEnumCliNames(prop.Type) : default;
			var validations = ReadValidationConstraints(prop, sk, typeName);
			var expandProf = TryReadExpandUserProfileBeforeBind(prop, sk);
			var (isDeprecatedProp, deprecationMsgProp) = TryGetObsoleteAttribute(prop);
			var (isOutputProp, outputFormatsProp) = TryGetCommandOutputAttribute(prop);
			var (initPropEnvVar, initPropEnvEmpty) = GetEnvAttribute(prop);
			return new ParameterModel(
				prop.Name,
				local,
				cli,
				EnvironmentOnlyOr(kind, prop, sk),
				bs,
				sk,
				typeName,
				enumFq,
				enumMembers,
				parserFq,
				customValFq,
				required,
				defLit,
				doc.Description,
				doc.ShortOpt,
				doc.Aliases,
				EnumMemberDocs: sk == CliScalarKind.Enum ? TryGetEnumDocs(prop.Type, compilation) : default,
				EnumMemberCliNames: enumCliNames,
				AsParametersOwnerParamName: methodParamName,
				AsParametersMemberOrder: memberOrder,
				AsParametersTypeFq: typeFq,
				AsParametersUseInit: true,
				AsParametersClrName: prop.Name,
				ExpandUserProfileBeforeBind: expandProf,
				Validations: validations,
				ParserValueTypeFq: ParserValueType(prop, prop.Type),
				UsesRuntimeDefault: usesRuntimeDefault,
				RuntimeDefaultTypeFq: usesRuntimeDefault ? RuntimeDefaultType(source) : null,
				HasRequiredModifier: IsRequiredMember(prop),
				IsNullableAnnotated: prop.Type.NullableAnnotation == NullableAnnotation.Annotated ||
					prop.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T },
				IsConfirmationSkip: HasConfirmationSkipAttribute(prop),
				IsDryRun: HasDryRunAttribute(prop),
				IsCommandOutput: isOutputProp,
				CommandOutputExplicitFormats: outputFormatsProp,
				IsHidden: GetHiddenFlags(prop).HideHelp,
				IsHiddenInSchema: GetHiddenFlags(prop).HideSchema,
				IsDeprecated: isDeprecatedProp,
				DeprecationMessage: deprecationMsgProp,
				EnvVarName: initPropEnvVar,
				EnvTreatEmptyAsUnset: initPropEnvEmpty
			);
		}

		private static bool IsRequiredMember(ISymbol member) => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true };

		/// <summary>
		/// Whether a property or field must be given, and its default otherwise: a literal when the initializer has one and no constructor
		/// changes it, else the value it has in a new instance (<see cref="UsesRuntimeDefault"/>).
		/// </summary>
		private static (bool Required, bool RuntimeDefault, string? Literal) ReadDefault(
			DefaultSource source,
			ITypeSymbol type,
			BoolSpecialKind bs,
			Compilation? compilation
		)
		{
			var member = source.Member;
			var setByConstructor = IsSetByConstructor(source);
			if (
				compilation is not null && (!setByConstructor || IsRequiredMember(member)) && TryGetInitializerLiteral(member, type, compilation) is { } literal
			)
				return (false, false, literal);

			// The constructor's parameter decides, whatever the member's initializer makes of it.
			var parameter = ConstructorParameterOf(source);
			if (parameter is { HasExplicitDefaultValue: true })
				return (false, false, TryGetDefaultLiteral(parameter, bs));

			// The initializer of a type in another assembly isn't readable. That of a required member can't be had from an
			// instance, which needs a value for it.
			var runtimeDefault = parameter is null && !IsRequiredMember(member) &&
				(setByConstructor || member.DeclaringSyntaxReferences.IsEmpty || HasInitializer(member, type));
			return (!runtimeDefault && ComputeRequiredForOptionsType(type, bs), runtimeDefault, null);
		}

		private static string RuntimeDefaultType(DefaultSource source) =>
			(IsSetByConstructor(source) ? source.BoundType : source.Member.ContainingType).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

		/// <summary>The constructor parameter that sets a member, when the bound type has no parameterless constructor.</summary>
		private static IParameterSymbol? ConstructorParameterOf(DefaultSource source) =>
			source.BoundType.InstanceConstructors.Any(IsPublicParameterless)
				? null
				: source
					.BoundType
					.InstanceConstructors
					.Where(static c => c.DeclaredAccessibility == Accessibility.Public)
					.SelectMany(static c => c.Parameters)
					.FirstOrDefault(p => string.Equals(p.Name, source.Member.Name, StringComparison.OrdinalIgnoreCase));

		private static bool ComputeRequiredForOptionsType(ITypeSymbol type, BoolSpecialKind bs)
		{
			if (bs == BoolSpecialKind.Bool)
				return false;

			if (type.NullableAnnotation == NullableAnnotation.Annotated)
				return false;

			if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
				return false;

			if (type.IsReferenceType && type.NullableAnnotation != NullableAnnotation.Annotated)
				return true;

			return type.IsValueType && type.NullableAnnotation != NullableAnnotation.Annotated;
		}

		private static void ClassifyScalarForType(
			ITypeSymbol type,
			ISymbol attributeHost,
			BoolSpecialKind bs,
			out CliScalarKind kind,
			out string primitiveName,
			out string? enumFq,
			out ImmutableArray<string> enumMembers,
			out string? parserFq,
			out string? customValueFq
		)
		{
			enumFq = null;
			enumMembers = ImmutableArray<string>.Empty;
			parserFq = null;
			customValueFq = null;
			if (bs != BoolSpecialKind.None)
			{
				kind = CliScalarKind.Primitive;
				primitiveName = GetSimpleTypeName(type);
				return;
			}

			parserFq = TryParserTypeFqFromSymbol(attributeHost);
			if (parserFq is not null)
			{
				kind = CliScalarKind.CustomParser;
				primitiveName = "custom";
				customValueFq = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				return;
			}

			var t = type;
			if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nn)
				t = nn.TypeArguments[0];

			if (t.TypeKind == TypeKind.Enum && t is INamedTypeSymbol en)
			{
				kind = CliScalarKind.Enum;
				enumFq = en.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				enumMembers = GetEnumMemberNames(en);
				primitiveName = "enum";
				return;
			}

			if (t is INamedTypeSymbol named)
			{
				var fq = named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				if (fq == "global::System.IO.FileInfo")
				{
					kind = CliScalarKind.FileInfo;
					primitiveName = "FileInfo";
					return;
				}

				if (fq == "global::System.IO.DirectoryInfo")
				{
					kind = CliScalarKind.DirectoryInfo;
					primitiveName = "DirectoryInfo";
					return;
				}

				if (fq == "global::System.IO.FileSystemInfo")
				{
					kind = CliScalarKind.FileSystemInfo;
					primitiveName = "FileSystemInfo";
					return;
				}

				if (fq == "global::System.Uri")
				{
					kind = CliScalarKind.Uri;
					primitiveName = "Uri";
					return;
				}

				if (fq == "global::Nullean.Argh.Glob")
				{
					kind = CliScalarKind.Glob;
					primitiveName = "Glob";
					return;
				}

				if (IsUnionSymbol(named))
				{
					kind = CliScalarKind.Union;
					primitiveName = "union";
					return;
				}
			}

			if (TryClassifyParsable(type, out kind, out primitiveName, out customValueFq))
				return;

			kind = CliScalarKind.Primitive;
			primitiveName = GetSimpleTypeName(type);
		}

		/// <summary>
		/// Whether <paramref name="type"/>, or the <c>T</c> of a <c>T?</c>, has no built-in parsing and implements <c>IParsable&lt;TSelf&gt;</c>
		/// (which <c>ISpanParsable&lt;TSelf&gt;</c> derives from). Runs last, so <c>[ArgumentParser]</c> and the built-in types keep their own parsing.
		/// </summary>
		private static bool TryClassifyParsable(ITypeSymbol type, out CliScalarKind kind, out string displayName, out string? valueTypeFq)
		{
			kind = CliScalarKind.Primitive;
			displayName = "";
			valueTypeFq = null;
			var nullable = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };
			var value = nullable ? ((INamedTypeSymbol)type).TypeArguments[0] : type;
			// GetSimpleTypeName gives "string" for every type without built-in parsing
			if (value is not INamedTypeSymbol named || named.SpecialType == SpecialType.System_String || GetSimpleTypeName(named) != "string")
				return false;
			if (!ImplementsForSelf(named, "global::System.IParsable<TSelf>"))
				return false;

			kind = ImplementsForSelf(named, "global::System.Numerics.INumberBase<TSelf>") ? CliScalarKind.ParsableNumber : CliScalarKind.Parsable;
			var name = named.SpecialType == SpecialType.None ? named.Name : named.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
			displayName = nullable ? name + "?" : name;
			valueTypeFq = named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			return true;
		}

		private static bool ImplementsForSelf(INamedTypeSymbol type, string interfaceFq) =>
			type.AllInterfaces.Any(
				i => i.TypeArguments.Length == 1 && SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], type) && i.OriginalDefinition.ToDisplayString(
					SymbolDisplayFormat.FullyQualifiedFormat
				) == interfaceFq
			);

		private static string? TryParserTypeFqFromSymbol(ISymbol symbol)
		{
			foreach (var attr in symbol.GetAttributes())
			{
				if (attr.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) != "global::Nullean.Argh.ArgumentParserAttribute")
					continue;

				if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is INamedTypeSymbol parser)
					return parser.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			}

			return null;
		}

		private static void ClassifyScalar(
			IParameterSymbol p,
			BoolSpecialKind bs,
			out CliScalarKind kind,
			out string primitiveName,
			out string? enumFq,
			out ImmutableArray<string> enumMembers,
			out string? parserFq,
			out string? customValueFq
		)
		{
			enumFq = null;
			enumMembers = ImmutableArray<string>.Empty;
			parserFq = null;
			customValueFq = null;
			if (bs != BoolSpecialKind.None)
			{
				kind = CliScalarKind.Primitive;
				primitiveName = GetSimpleTypeName(p.Type);
				return;
			}

			parserFq = TryParserTypeFqFromSymbol(p);
			if (parserFq is not null)
			{
				kind = CliScalarKind.CustomParser;
				primitiveName = "custom";
				customValueFq = p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				return;
			}

			var t = p.Type;
			if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nn)
				t = nn.TypeArguments[0];

			if (t.TypeKind == TypeKind.Enum && t is INamedTypeSymbol en)
			{
				kind = CliScalarKind.Enum;
				enumFq = en.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				enumMembers = GetEnumMemberNames(en);
				primitiveName = "enum";
				return;
			}

			if (t is INamedTypeSymbol named)
			{
				var fq = named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				if (fq == "global::System.IO.FileInfo")
				{
					kind = CliScalarKind.FileInfo;
					primitiveName = "FileInfo";
					return;
				}

				if (fq == "global::System.IO.DirectoryInfo")
				{
					kind = CliScalarKind.DirectoryInfo;
					primitiveName = "DirectoryInfo";
					return;
				}

				if (fq == "global::System.IO.FileSystemInfo")
				{
					kind = CliScalarKind.FileSystemInfo;
					primitiveName = "FileSystemInfo";
					return;
				}

				if (fq == "global::System.Uri")
				{
					kind = CliScalarKind.Uri;
					primitiveName = "Uri";
					return;
				}

				if (fq == "global::Nullean.Argh.Glob")
				{
					kind = CliScalarKind.Glob;
					primitiveName = "Glob";
					return;
				}

				if (IsUnionSymbol(named))
				{
					kind = CliScalarKind.Union;
					primitiveName = "union";
					return;
				}
			}

			if (TryClassifyParsable(p.Type, out kind, out primitiveName, out customValueFq))
				return;

			kind = CliScalarKind.Primitive;
			primitiveName = GetSimpleTypeName(p.Type);
		}

		private static ImmutableArray<string> GetEnumMemberNames(INamedTypeSymbol enumType)
		{
			var b = ImmutableArray.CreateBuilder<string>();
			foreach (var m in enumType.GetMembers())
			{
				if (m is IFieldSymbol { HasConstantValue: true, IsImplicitlyDeclared: false })
					b.Add(m.Name);
			}

			return b.ToImmutable();
		}

		private static ImmutableArray<string> GetEnumMemberCliNames(INamedTypeSymbol enumType)
		{
			var hasAny = false;
			var b = ImmutableArray.CreateBuilder<string>();
			foreach (var m in enumType.GetMembers())
			{
				if (m is not IFieldSymbol { HasConstantValue: true, IsImplicitlyDeclared: false })
					continue;
				string? cliName = null;
				foreach (var attr in m.GetAttributes())
				{
					if (
						attr.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
							"global::Nullean.Argh.EnumValueAttribute" && attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string v
					)
					{
						cliName = v;
						hasAny = true;
						break;
					}
				}
				b.Add(cliName ?? m.Name.ToLowerInvariant());
			}
			return hasAny ? b.ToImmutable() : default;
		}

		private static ImmutableArray<string> TryGetEnumCliNames(ITypeSymbol type)
		{
			var t = type;
			if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nn)
				t = nn.TypeArguments[0];
			return t is INamedTypeSymbol { TypeKind: TypeKind.Enum } en ? GetEnumMemberCliNames(en) : default;
		}

		// ── Union helpers ────────────────────────────────────────────────────────

		/// <summary>Why <c>[Env(Only = true)]</c> can't bind this parameter, or <see langword="null"/> when it can.</summary>
		internal static string? EnvironmentOnlyConflict(ISymbol symbol, ITypeSymbol type)
		{
			if (symbol is IParameterSymbol p && HasArgumentAttribute(p) || symbol is IPropertySymbol prop && HasArgumentAttribute(prop))
				return "an [Argument] is given on the command line";
			if (TryParserTypeFqFromSymbol(symbol) is not null)
				return null;
			if (TryUnwrapCollectionType(type, out _) && ClassifyBool(type) == BoolSpecialKind.None)
				return "an environment variable holds one value, not a collection";
			return type is INamedTypeSymbol named && IsUnionSymbol(named) ? "a union is chosen on the command line" : null;
		}

		/// <summary>True when <paramref name="t"/> is a C# 15 union type (implements IUnion, has [Union] attribute, or matches structural pattern).</summary>
		internal static bool IsUnionSymbol(INamedTypeSymbol t)
		{
			// IUnion interface (runtime marker from lowered union keyword)
			foreach (var iface in t.AllInterfaces)
			{
				if (iface.Name == "IUnion")
					return true;
			}
			// [Union] attribute
			foreach (var attr in t.GetAttributes())
			{
				var name = attr.AttributeClass?.Name;
				if (name is "UnionAttribute" or "Union")
					return true;
			}
			// Structural: struct with object? Value property + ≥1 single-param public ctor
			if (t.TypeKind == TypeKind.Struct)
			{
				var hasValueProp = false;
				foreach (var m in t.GetMembers("Value"))
				{
					if (m is IPropertySymbol vp && vp.Type.SpecialType == SpecialType.System_Object)
					{
						hasValueProp = true;
						break;
					}
				}
				if (hasValueProp)
				{
					foreach (var ctor in t.Constructors)
					{
						if (ctor.Parameters.Length == 1 && ctor.DeclaredAccessibility == Accessibility.Public)
							return true;
					}
				}
			}
			return false;
		}

		/// <summary>Builds the <see cref="UnionCaseInfo"/> array for a union type symbol.</summary>
		private static ImmutableArray<UnionCaseInfo> GetUnionCasesFromSymbol(INamedTypeSymbol unionType)
		{
			var b = ImmutableArray.CreateBuilder<UnionCaseInfo>();
			foreach (var ctor in unionType.Constructors)
			{
				if (ctor.Parameters.Length != 1 || ctor.DeclaredAccessibility != Accessibility.Public)
					continue;
				if (ctor.Parameters[0].Type is not INamedTypeSymbol caseNamed)
					continue;
				var caseName = caseNamed.Name;
				var caseTypeFq = caseNamed.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				var caseCli = Naming.ToCliLongName(caseName);
				var props = GetUnionCasePropsFromSymbol(caseNamed, caseCli);
				b.Add(new UnionCaseInfo(caseName, caseTypeFq, caseCli, props));
			}
			return b.ToImmutable();
		}

		/// <summary>The constructor generated code calls for a union case: the public one with the most parameters.</summary>
		internal static IMethodSymbol? FindUnionCaseConstructor(INamedTypeSymbol caseType)
		{
			IMethodSymbol? primaryCtor = null;
			foreach (var ctor in caseType.Constructors)
			{
				if (ctor.DeclaredAccessibility != Accessibility.Public)
					continue;
				if (primaryCtor is null || ctor.Parameters.Length > primaryCtor.Parameters.Length)
					primaryCtor = ctor;
			}
			return primaryCtor;
		}

		/// <summary>Returns all primary-ctor parameters of a union case record that become namespaced flags.</summary>
		private static ImmutableArray<UnionCasePropInfo> GetUnionCasePropsFromSymbol(INamedTypeSymbol caseType, string caseCli)
		{
			var b = ImmutableArray.CreateBuilder<UnionCasePropInfo>();
			if (FindUnionCaseConstructor(caseType) is not { } primaryCtor)
				return b.ToImmutable();
			foreach (var param in primaryCtor.Parameters)
			{
				var bs = ClassifyBool(param.Type);
				var cliName = Naming.ToCliLongName(param.Name);
				var flagName = $"{caseCli}-{cliName}";
				// Every constructor parameter must bind: skipping one would drop a constructor argument.
				var sk = CliScalarKind.Primitive;
				var typeName = GetSimpleTypeName(param.Type);
				string? enumFq = null;
				var enumMembers = ImmutableArray<string>.Empty;
				if (param.Type is INamedTypeSymbol)
					ClassifyScalar(param, bs, out sk, out typeName, out enumFq, out enumMembers, out _, out _);
				var supported = IsSupportedUnionCasePropType(sk, bs, typeName, param.Type);
				var defLit = supported ? UnionCasePropDefaultLiteral(param, sk, bs, enumFq) : null;
				b.Add(
					new UnionCasePropInfo(
						param.Name,
						cliName,
						sk,
						bs,
						typeName,
						defLit,
						flagName,
						IsRequired: supported && ComputeRequired(param, bs),
						Validations: supported ? ReadValidationConstraints(param, sk, typeName) : default,
						EnumTypeFq: sk == CliScalarKind.Enum ? enumFq : null,
						EnumMemberNames: sk == CliScalarKind.Enum ? enumMembers : default,
						EnumMemberCliNames: sk == CliScalarKind.Enum ? TryGetEnumCliNames(param.Type) : default,
						UnsupportedTypeDisplay: supported ? null : param.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
					)
				);
			}
			return b.ToImmutable();
		}

		/// <summary>The summaries of the documented members. The members of a <c>System</c> enum, like <c>DayOfWeek</c>, go without: their names are clear.</summary>
		private static ImmutableArray<EnumMemberDoc> GetEnumMemberDocs(INamedTypeSymbol enumType, Compilation? compilation)
		{
			var b = ImmutableArray.CreateBuilder<EnumMemberDoc>();
			var ns = enumType.ContainingNamespace?.ToDisplayString() ?? "";
			if (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal))
				return b.ToImmutable();
			foreach (var m in enumType.GetMembers())
			{
				if (m is not IFieldSymbol { HasConstantValue: true, IsImplicitlyDeclared: false } field)
					continue;
				var summary = Documentation.GetSummaryLine(field, compilation);
				if (summary.Length > 0)
					b.Add(new EnumMemberDoc(field.Name, summary));
			}
			return b.ToImmutable();
		}

		private static bool IsInjectedStatic(IParameterSymbol p) => IsInjectedType(p.Type);

		private static BoolSpecialKind ClassifyBool(ITypeSymbol type)
		{
			if (type.SpecialType == SpecialType.System_Boolean)
				return BoolSpecialKind.Bool;

			if (
				type is INamedTypeSymbol
				{
					OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
				} named && named.TypeArguments[0].SpecialType == SpecialType.System_Boolean
			)
				return BoolSpecialKind.NullableBool;

			return BoolSpecialKind.None;
		}

		/// <summary>
		/// Reports a type that can't bind (AGH0041), an enum with two members of one value (AGH0055), and a <c>[Range]</c>,
		/// <c>[UriScheme]</c> or <c>[TimeSpanRange]</c> that doesn't fit the type. A class or interface may still turn out to be an
		/// options type when it's a parameter: <paramref name="unsupportedType"/> then has its name instead.
		/// </summary>
		internal static void ReportTypeIssues(
			ISymbol host,
			ITypeSymbol type,
			DiagnosticAccumulator? acc,
			Location? fallbackLocation,
			out string? unsupportedType,
			bool isParameter = false
		)
		{
			unsupportedType = null;
			if (acc is null || fallbackLocation is null)
				return;
			ReportRangeAttributeIssues(host, acc, fallbackLocation);

			// A parameter's diagnostics are at its command, a member's at the member.
			var location = isParameter ? fallbackLocation : host.Locations.FirstOrDefault(static l => l.IsInSource) ?? fallbackLocation;
			var value = BoundType(host)!;
			foreach (var attribute in AttributesOf(host))
			{
				var name = attribute.AttributeClass?.ToDisplayString();
				if (name == "Nullean.Argh.UriSchemeAttribute" && value.ToDisplayString() != "System.Uri")
					acc.Add(UriSchemeOnNonUriParam, location, host.Name);
				else if (name == "Nullean.Argh.TimeSpanRangeAttribute" && value.ToDisplayString() != "System.TimeSpan")
					acc.Add(TimeSpanRangeOnNonTimeSpanParam, location, host.Name);
			}

			if (TryParserTypeFqFromSymbol(host) is not null)
				return;

			if (value is INamedTypeSymbol { TypeKind: TypeKind.Enum } en)
			{
				var names = GetEnumMemberCliNames(en);
				var duplicate = (names.IsDefault ? GetEnumMemberNames(en) : names).GroupBy(static n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(
					static g => g.Count() > 1
				);
				if (duplicate is not null)
					acc.Add(DuplicateEnumValue, location, en.Name, duplicate.Key);
				return;
			}

			// A collection has a type of its own, and so does T?.
			var isPlain = SymbolEqualityComparer.Default.Equals(value, type);
			ClassifyScalarForType(value, host, ClassifyBool(value), out var kind, out var typeName, out _, out _, out _, out _);
			var isUnsupported = kind == CliScalarKind.Union
				? !isPlain || !isParameter
				: kind == CliScalarKind.Primitive && typeName == "string" && !ConvertsFromString(value, StringType(host));
			if (!isUnsupported)
				return;

			var display = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
			if (isPlain && isParameter && value.TypeKind is TypeKind.Class or TypeKind.Interface)
				unsupportedType = display;
			else
				acc.Add(UnsupportedParameterType, location, host.Name, display);
		}

		/// <summary>
		/// Whether a string can be passed as <paramref name="type"/>. "string" is also the fallback for a type that isn't supported,
		/// and the generated code doesn't compile when this is false. An unresolved type is the compiler's to report.
		/// </summary>
		private static bool ConvertsFromString(ITypeSymbol type, ITypeSymbol? stringType) =>
			type.SpecialType is SpecialType.System_String or SpecialType.System_Object ||
				type.TypeKind is TypeKind.Error or TypeKind.TypeParameter or TypeKind.Dynamic ||
				(stringType is not null && stringType.AllInterfaces.Contains(type, SymbolEqualityComparer.Default)) || type
				.GetMembers(WellKnownMemberNames.ImplicitConversionName)
				.OfType<IMethodSymbol>()
				.Any(static m => m.Parameters.Length == 1 && m.Parameters[0].Type.SpecialType == SpecialType.System_String);

		/// <summary><c>string</c>, as <c>object.ToString()</c> returns it.</summary>
		private static ITypeSymbol? StringType(ISymbol host)
		{
			var type = host.ContainingType;
			while (type?.BaseType is { } baseType)
				type = baseType;
			return type?.GetMembers(nameof(ToString)).OfType<IMethodSymbol>().FirstOrDefault()?.ReturnType;
		}

		private static string GetSimpleTypeName(ITypeSymbol type)
		{
			if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nn)
			{
				var inner = GetSimpleTypeName(nn.TypeArguments[0]);
				if (inner == "bool")
					return "bool?";
				return inner + "?";
			}

			if (type.SpecialType == SpecialType.System_String)
				return "string";
			if (type.SpecialType == SpecialType.System_Int32)
				return "int";
			if (type.SpecialType == SpecialType.System_Int64)
				return "long";
			if (type.SpecialType == SpecialType.System_Single)
				return "float";
			if (type.SpecialType == SpecialType.System_Double)
				return "double";
			if (type.SpecialType == SpecialType.System_Decimal)
				return "decimal";
			if (type.SpecialType == SpecialType.System_Boolean)
				return "bool";
			if (type.SpecialType == SpecialType.System_Byte)
				return "byte";
			if (type.SpecialType == SpecialType.System_Char)
				return "char";

			if (type is INamedTypeSymbol named)
			{
				var fq = named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				switch (fq)
				{
					case "global::System.DateTime":
						return "DateTime";
					case "global::System.DateTimeOffset":
						return "DateTimeOffset";
					case "global::System.TimeSpan":
						return "TimeSpan";
					case "global::System.DateOnly":
						return "DateOnly";
					case "global::System.Guid":
						return "Guid";
					case "global::System.TimeOnly":
						return "TimeOnly";
				}
			}

			return "string";
		}

		private static bool ComputeRequired(IParameterSymbol p, BoolSpecialKind bs)
		{
			if (bs == BoolSpecialKind.Bool)
				return false;

			if (p.HasExplicitDefaultValue)
				return false;

			if (p.Type.NullableAnnotation == NullableAnnotation.Annotated)
				return false;

			if (p.Type.IsReferenceType && p.Type.NullableAnnotation == NullableAnnotation.Annotated)
				return false;

			if (p.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
				return false;

			if (p.Type.IsReferenceType && p.Type.NullableAnnotation != NullableAnnotation.Annotated)
				return true;

			return p.Type.IsValueType && !p.HasExplicitDefaultValue && p.Type.NullableAnnotation != NullableAnnotation.Annotated;
		}

		private static string? TryGetDefaultLiteral(IParameterSymbol p, BoolSpecialKind bs)
		{
			if (bs == BoolSpecialKind.Bool)
				return p is { HasExplicitDefaultValue: true, ExplicitDefaultValue: true } ? "true" : "false";

			if (!p.HasExplicitDefaultValue)
				return null;

			var v = p.ExplicitDefaultValue;
			if (v is null)
				return p.Type.IsReferenceType ? "null" : "default";

			// C# converts only the literal 0 to an enum implicitly, so an enum default names its member, or casts
			if (EnumTypeOf(p.Type) is { } enumType)
			{
				var enumFq = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				foreach (var member in enumType.GetMembers())
				{
					if (member is IFieldSymbol { HasConstantValue: true } field && Equals(field.ConstantValue, v))
						return enumFq + "." + Identifier(field.Name);
				}
				return $"({enumFq})({SymbolDisplay.FormatPrimitive(v, quoteStrings: false, useHexadecimalNumbers: false)})";
			}

			return v switch
			{
				string s => SymbolDisplay.FormatPrimitive(s, quoteStrings: true, useHexadecimalNumbers: false),
				char ch => SymbolDisplay.FormatPrimitive(ch, quoteStrings: true, useHexadecimalNumbers: false),
				bool b => b ? "true" : "false",
				_ => FormatNumericLiteral(v) ?? "default"
			};
		}

		private static bool IsNullableValueType(ITypeSymbol type) => type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

		private static INamedTypeSymbol? EnumTypeOf(ITypeSymbol type) => type switch
		{
			INamedTypeSymbol { TypeKind: TypeKind.Enum } e => e,
			INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n when n.TypeArguments[0] is INamedTypeSymbol
			{
				TypeKind: TypeKind.Enum
			} e => e,
			_ => null,
		};

		/// <summary>
		/// The generated local for a user parameter or member. The prefix keeps it apart from the generator's own locals
		/// (<c>args</c>, <c>flags</c>, <c>i</c>) and from keywords, and the unchanged C# name keeps <c>fooBar</c> apart from <c>foo_bar</c>.
		/// </summary>
		private static string SafeLocalName(string name) => UserLocalPrefix + name;
	}

	/// <summary>Prefix of every generated local that holds a user parameter or member; no other generated local starts with it.</summary>
	private const string UserLocalPrefix = "__p_";

	/// <summary>
	/// A temporary the generated code needs for <paramref name="p"/>, such as its flag text or a <c>TryParse</c> out value. The role comes first
	/// and the parameter's whole local last, so a temporary is never another parameter's temporary or local. Never append to a local instead:
	/// <c>foo</c> + <c>Text</c> is also the parameter <c>fooText</c>.
	/// </summary>
	private static string ParamTemp(ParameterModel p, string role) => "__" + role + "_" + p.LocalVarName;
}
