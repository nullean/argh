using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	/// <summary>The options generated code parses values with, set by <c>UseParserOptions</c>.</summary>
	private const string ParserOptionsExpr = "global::Nullean.Argh.Runtime.ArghRuntime.ParserOptions";

	// ── parsing ─────────────────────────────────────────────────────────────

	/// <summary>
	/// The C# type of a built-in value type or <c>IParsable&lt;T&gt;</c> that is parsed with the parser options, or null when
	/// <paramref name="p"/> isn't one. <c>int?</c> and the like give the non-nullable type.
	/// </summary>
	private static string? ParsedValueType(ParameterModel p) => p.ScalarKind switch
	{
		CliScalarKind.Parsable or CliScalarKind.ParsableNumber => p.CustomValueTypeFq,
		CliScalarKind.Primitive when p.Special == BoolSpecialKind.None => p.TypeName.TrimEnd('?') switch
		{
			"int" or "long" or "float" or "double" or "decimal" or "byte" or "char" => p.TypeName.TrimEnd('?'),
			"DateTime" or "DateTimeOffset" or "TimeSpan" or "DateOnly" or "TimeOnly" or "Guid" => "global::System." + p.TypeName.TrimEnd('?'),
			_ => null,
		},
		_ => null,
	};

	/// <summary>The call that parses <paramref name="text"/> as the <see cref="ParsedValueType"/> of <paramref name="p"/>, into a new local.</summary>
	private static string ValueTryParse(ParameterModel p, string valueType, string text, string local) => p.ScalarKind switch
	{
		CliScalarKind.Parsable => $"global::Nullean.Argh.Runtime.ArghValueParser.TryParseParsable<{valueType}>({text}, out var {local})",
		CliScalarKind.ParsableNumber => $"global::Nullean.Argh.Runtime.ArghValueParser.TryParseNumber<{valueType}>({text}, out var {local})",
		_ => ValueTryParse(valueType, text, $"{valueType} {local}"),
	};

	/// <summary>The call that parses <paramref name="text"/> as a built-in value type. <paramref name="outArgument"/> must have that type.</summary>
	private static string ValueTryParse(string valueType, string text, string outArgument) =>
		valueType is "global::System.DateOnly" or "global::System.TimeOnly"
			// Not in Core, whose netstandard2.0 build can't name them. They fail to parse with any style but the whitespace ones.
			? $"{valueType}.TryParse({text}, {ParserOptionsExpr}.Culture, {ParserOptionsExpr}.DateTimeStyles & global::System.Globalization.DateTimeStyles.AllowWhiteSpaces, out {outArgument})"
			: $"global::Nullean.Argh.Runtime.ArghValueParser.TryParse({text}, out {outArgument})";

	/// <summary>Parses a <c>T</c> or <c>T?</c>. Both use the same call and error message; <c>T?</c> is null when there is no text.</summary>
	private static void EmitValueParseFromString(
		CodeWriter w,
		ParameterModel p,
		string valueType,
		string rawExpr,
		string targetVar,
		bool outVarKeyword,
		ParseFailure failure
	)
	{
		var parsed = ParamTemp(p, "value");

		void EmitParse() =>
			EmitParseError(w, $"!{ValueTryParse(p, valueType, rawExpr, parsed)}", InvalidValueError(p.TypeName.TrimEnd('?'), p, rawExpr), p, failure);

		if (!p.TypeName.EndsWith("?", StringComparison.Ordinal))
		{
			EmitParse();
			EmitAssign(w, outVarKeyword, targetVar, parsed);
			return;
		}

		var nullable = ParamTemp(p, "nullable");
		w.Line($"{valueType}? {nullable} = null;");
		using (w.If($"{rawExpr} is not null"))
		{
			EmitParse();
			w.Line($"{nullable} = {parsed};");
		}

		EmitAssign(w, outVarKeyword, targetVar, nullable);
	}

	/// <summary>
	/// The declared type of the local that holds a custom parser: the interface it is called through, so explicit implementations work.
	/// </summary>
	private static string CustomParserLocalType(ParameterModel p) =>
		p.ParserValueTypeFq is { } parsed ? $"global::Nullean.Argh.Parsing.IArgumentParser<{parsed}>" : "var";

	/// <summary>
	/// The <c>T</c> of the <c>IArgumentParser&lt;T&gt;</c> to call the <c>[ArgumentParser]</c> on <paramref name="symbol"/> through: the value's
	/// own type or, for a <c>Nullable&lt;T&gt;</c> value, <c>T</c> when the parser doesn't implement that. Null without a parser, and for a
	/// parser that implements neither.
	/// </summary>
	private static string? ParserValueType(ISymbol symbol, ITypeSymbol valueType)
	{
		var attribute = symbol.GetAttributes().FirstOrDefault(
			a => a.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::Nullean.Argh.ArgumentParserAttribute"
		);
		if (attribute is null || attribute.ConstructorArguments.Length == 0 || attribute.ConstructorArguments[0].Value is not INamedTypeSymbol parser)
			return null;

		var parsedTypes = parser
			.AllInterfaces
			.Where(i => i.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::Nullean.Argh.Parsing.IArgumentParser<T>")
			.Select(i => i.TypeArguments[0])
			.ToList();
		var underlying = valueType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
			? nullable.TypeArguments[0]
			: null;
		var match = parsedTypes.FirstOrDefault(t => SymbolEqualityComparer.Default.Equals(t, valueType)) ?? parsedTypes.FirstOrDefault(
			t => SymbolEqualityComparer.Default.Equals(t, underlying)
		);
		return match?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
	}

	// ── numbers in help and errors ──────────────────────────────────────────

	// Control characters can't occur in XML docs, so they can't clash with text from the user's source
	private const char CultureTextStart = '\u0001';
	private const char CultureTextEnd = '\u0002';

	private static readonly Regex CultureTextPattern = new("\u0001(?<number>[^\u0002]*)\u0002", RegexOptions.CultureInvariant);

	/// <summary>
	/// A number, as a C# expression, in help or error text that generated code formats with the parsing culture, so users see it the way they type it.
	/// The text must be emitted with <see cref="EscapeForHelpInterpolation"/> or <see cref="HelpTextLiteral"/>, which expand it.
	/// </summary>
	private static string CultureText(string number) => $"{CultureTextStart}{number}{CultureTextEnd}";

	private static bool IsNumber(ParameterModel p) =>
		p is { ScalarKind: CliScalarKind.Primitive, Special: BoolSpecialKind.None } && IsNumericTypeName(p.TypeName.TrimEnd('?'));

	/// <summary>Attribute constants as help and errors show them: numbers are <see cref="CultureText"/>, the rest is <see cref="ConstantsAsTyped"/>.</summary>
	private static IEnumerable<string> ConstantsForHelp(ParameterModel p, IEnumerable<string> values, IEnumerable<string> literals) =>
		IsNumber(p) || p.ScalarKind == CliScalarKind.ParsableNumber ? literals.Select(literal => CultureText(literal)) : ConstantsAsTyped(p, values);

	/// <summary>Turns each <see cref="CultureText"/> in escaped text into an interpolation hole that formats the number at runtime.</summary>
	private static string ExpandCultureText(string escaped) =>
		escaped.IndexOf(CultureTextStart) < 0
			? escaped
			: CultureTextPattern.Replace(escaped, m => $"{{({m.Groups["number"].Value}).ToString({ParserOptionsExpr}.Culture)}}");

	/// <summary>A C# string literal for help or error text, interpolated when it holds <see cref="CultureText"/>.</summary>
	private static string HelpTextLiteral(string text) =>
		text.IndexOf(CultureTextStart) < 0 ? $"\"{Escape(text)}\"" : $"$\"{EscapeForHelpInterpolation(text)}\"";
}
