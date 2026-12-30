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
		/// <summary>True for a help-only row describing one union case property (e.g. <c>--json-pretty</c>).</summary>
		bool IsUnionCaseProp = false,
		string? EnvVarName = null,
		bool EnvTreatEmptyAsUnset = true
	)
	{
		// ── shared helpers ──────────────────────────────────────────────────────

		private static ImmutableArray<EnumMemberDoc> TryGetEnumDocs(ITypeSymbol type)
		{
			var t = type;
			if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nul)
				t = nul.TypeArguments[0];
			return t is INamedTypeSymbol en ? GetEnumMemberDocs(en) : default;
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
			char? flagShortOpt = null,
			ImmutableArray<string> synopsisAliasesFromSummary = default,
			bool isVariadic = false,
			DiagnosticAccumulator? reportAcc = null,
			Location? reportFallbackLocation = null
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
			if (
				reportAcc is not null && reportFallbackLocation is not null && elemSk == CliScalarKind.Primitive && elemTn ==
					"string" && IsUnsupportedScalarType(elementType, isCollectionElement: true)
			)
				reportAcc.Add(
					UnsupportedParameterType,
					reportFallbackLocation,
					symbolName,
					collectionType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
				);
			var eCliMem = elemSk == CliScalarKind.Enum ? TryGetEnumCliNames(elementType) : default;
			var elemEnumDocs = elemSk == CliScalarKind.Enum ? TryGetEnumDocs(elementType) : default;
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
			var required = isSeparateType
				? ComputeRequiredForOptionsType(collectionType, BoolSpecialKind.None)
				: ComputeRequired((IParameterSymbol)attributeHost, BoolSpecialKind.None);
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
			var collValidations = ReadValidationConstraints(
				attributeHost,
				CliScalarKind.Collection,
				"values",
				isCollection: true,
				filesystemScalarKind: elemSk
			);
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

		public static ParameterModel From(IParameterSymbol p, DiagnosticAccumulator? reportAcc = null, Location? reportFallbackLocation = null)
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
					reportFallbackLocation: reportFallbackLocation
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
			{
				ReportFilesystemPathAttributeIssues(p, sk, p.Name, reportAcc, reportFallbackLocation);
				if (
					reportFallbackLocation is not null && sk == CliScalarKind.Primitive && bs == BoolSpecialKind.None && typeName.TrimEnd('?') ==
						"string" && IsUnsupportedScalarType(p.Type, isCollectionElement: false)
				)
					reportAcc.Add(
						UnsupportedParameterType,
						reportFallbackLocation,
						p.Name,
						p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
					);
				ReportRangeAttributeIssues(p, reportAcc, reportFallbackLocation);
			}

			var required = ComputeRequired(p, bs);
			var defLit = TryGetDefaultLiteral(p, bs);
			var enumDocs = sk == CliScalarKind.Enum ? TryGetEnumDocs(p.Type) : default;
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

		public static ParameterModel FromOptionsProperty(IPropertySymbol prop, Compilation? compilation = null, string? defaultValueLiteral = null)
		{
			var rawSummary = Documentation.GetPropertySummaryLine(prop, compilation, TryExtractFullDocumentationFromPropertyTrivia(prop));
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
					flagShortOpt: doc.ShortOpt,
					synopsisAliasesFromSummary: doc.Aliases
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
			// A property initializer supplies a CLI default: the flag is not required on the command line.
			// For cross-assembly types, DeclaringSyntaxReferences is empty so we can't read the initializer
			// expression from syntax. Mark the property as using a runtime default instead of "required".
			var isCrossAssemblyDefault = defaultValueLiteral is null && prop.DeclaringSyntaxReferences.IsEmpty;
			var required = !isCrossAssemblyDefault && ComputeRequiredForOptionsType(prop.Type, bs) && defaultValueLiteral is null;
			var enumDocs = sk == CliScalarKind.Enum ? TryGetEnumDocs(prop.Type) : default;
			var enumCliNames = sk == CliScalarKind.Enum ? TryGetEnumCliNames(prop.Type) : default;
			var validations = ReadValidationConstraints(prop, sk, typeName);
			var defLit = QualifyOptionsEnumDefaultLiteral(defaultValueLiteral, sk, enumFq, enumMembers);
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
				UsesRuntimeDefault: isCrossAssemblyDefault,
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

		public static ParameterModel FromOptionsField(IFieldSymbol field, Compilation? compilation = null, string? defaultValueLiteral = null)
		{
			var rawSummary = Documentation.GetFieldSummaryLine(field, compilation, TryExtractFullDocumentationFromFieldTrivia(field));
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
					flagShortOpt: doc.ShortOpt,
					synopsisAliasesFromSummary: doc.Aliases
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
			var isCrossAssemblyDefault = defaultValueLiteral is null && field.DeclaringSyntaxReferences.IsEmpty;
			var required = !isCrossAssemblyDefault && ComputeRequiredForOptionsType(field.Type, bs) && defaultValueLiteral is null;
			var enumCliNames = sk == CliScalarKind.Enum ? TryGetEnumCliNames(field.Type) : default;
			var validations = ReadValidationConstraints(field, sk, typeName);
			var defLit = QualifyOptionsEnumDefaultLiteral(defaultValueLiteral, sk, enumFq, enumMembers);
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
				EnumMemberCliNames: enumCliNames,
				ExpandUserProfileBeforeBind: expandProf,
				Validations: validations,
				ParserValueTypeFq: ParserValueType(field, field.Type),
				IsHidden: _fieldHideHelp,
				IsHiddenInSchema: _fieldHideSchema,
				UsesRuntimeDefault: isCrossAssemblyDefault,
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
			var bs = ClassifyBool(cp.Type);
			var cli = namePrefix + Naming.ToCliLongName(cp.Name);
			var local = SafeLocalName(methodParamName + "__" + cp.Name);
			var desc = Documentation.GetParamDocFromType(containingType, cp.Name, compilation, TryExtractFullDocumentationFromTypeTrivia(containingType));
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
					reportFallbackLocation: cp.Locations.FirstOrDefault() ?? reportFallbackLocation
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
			ReportRangeAttributeIssues(cp, reportAcc, reportFallbackLocation);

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
			var bs = ClassifyBool(prop.Type);
			var local = SafeLocalName(methodParamName + "__" + prop.Name);
			var rawSummary = Documentation.GetPropertySummaryLine(prop, compilation, TryExtractFullDocumentationFromPropertyTrivia(prop));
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
					flagShortOpt: doc.ShortOpt,
					synopsisAliasesFromSummary: doc.Aliases,
					isVariadic: isVariadicProp,
					reportAcc: reportAcc,
					reportFallbackLocation: prop.Locations.FirstOrDefault() ?? reportFallbackLocation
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
			ReportRangeAttributeIssues(prop, reportAcc, reportFallbackLocation);

			var defaultValueLiteral = compilation is not null ? TryGetOptionsPropertyDefaultLiteral(prop, compilation) : null;
			// Cross-assembly [AsParameters] types: syntax refs empty, can't read initializer.
			var isCrossAssemblyDefault = defaultValueLiteral is null && prop.DeclaringSyntaxReferences.IsEmpty;
			var required = !isCrossAssemblyDefault && ComputeRequiredForOptionsType(prop.Type, bs) && defaultValueLiteral is null;
			var defLit = QualifyOptionsEnumDefaultLiteral(defaultValueLiteral, sk, enumFq, enumMembers);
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
				EnumMemberCliNames: enumCliNames,
				AsParametersOwnerParamName: methodParamName,
				AsParametersMemberOrder: memberOrder,
				AsParametersTypeFq: typeFq,
				AsParametersUseInit: true,
				AsParametersClrName: prop.Name,
				ExpandUserProfileBeforeBind: expandProf,
				Validations: validations,
				ParserValueTypeFq: ParserValueType(prop, prop.Type),
				UsesRuntimeDefault: isCrossAssemblyDefault,
				IsNullableAnnotated: prop.Type.NullableAnnotation == NullableAnnotation.Annotated ||
					prop.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T },
				IsConfirmationSkip: HasConfirmationSkipAttribute(prop),
				IsDryRun: HasDryRunAttribute(prop),
				IsCommandOutput: isOutputProp,
				CommandOutputExplicitFormats: outputFormatsProp,
				IsDeprecated: isDeprecatedProp,
				DeprecationMessage: deprecationMsgProp,
				EnvVarName: initPropEnvVar,
				EnvTreatEmptyAsUnset: initPropEnvEmpty
			);
		}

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

		private static ImmutableArray<EnumMemberDoc> GetEnumMemberDocs(INamedTypeSymbol enumType)
		{
			var b = ImmutableArray.CreateBuilder<EnumMemberDoc>();
			foreach (var m in enumType.GetMembers())
			{
				if (m is not IFieldSymbol { HasConstantValue: true, IsImplicitlyDeclared: false } field)
					continue;
				var xml = field.GetDocumentationCommentXml();
				if (string.IsNullOrWhiteSpace(xml))
					continue;
				try
				{
					var doc = System.Xml.Linq.XDocument.Parse("<root>" + xml + "</root>", System.Xml.Linq.LoadOptions.PreserveWhitespace);
					var summary = Documentation.FlattenBlockPublic(doc.Root?.Element("summary")).Replace("\r\n", "\n").Trim();
					if (!string.IsNullOrWhiteSpace(summary))
						b.Add(new EnumMemberDoc(field.Name, summary));
				}
				catch { }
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
		/// True when <paramref name="type"/> fell through the scalar classification as the "string" fallback although it is not
		/// a string, and no conversion from the parsed string can exist, so the generated handler call would not compile.
		/// Class and interface types are deliberately not reported for a bare parameter: they may be options types
		/// that are spliced in later, or a type that string converts to (<c>object</c>, <c>IComparable</c>).
		/// </summary>
		private static bool IsUnsupportedScalarType(ITypeSymbol type, bool isCollectionElement)
		{
			var t = type;
			if (t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nn)
				t = nn.TypeArguments[0];
			if (t.SpecialType == SpecialType.System_String || t.TypeKind is TypeKind.Enum or TypeKind.Error or TypeKind.TypeParameter)
				return false;
			if (GetSimpleTypeName(t) != "string")
				return false;
			if (isCollectionElement)
				return true;
			return t.TypeKind is TypeKind.Struct or TypeKind.Delegate or TypeKind.Array or TypeKind.Pointer or TypeKind.FunctionPointer;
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
						return enumFq + "." + field.Name;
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
