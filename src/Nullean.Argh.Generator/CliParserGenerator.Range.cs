using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private const string RangeAttributeFq = "global::System.ComponentModel.DataAnnotations.RangeAttribute";

	/// <summary>A <c>[Range]</c>. The bounds are C# literals; null means no limit on that side.</summary>
	private sealed record RangeConstraint(string? MinLiteral, string? MaxLiteral) : ValidationConstraint
	{
		public string? MinText => MinLiteral is null ? null : NumericLiteralText(MinLiteral);

		public string? MaxText => MaxLiteral is null ? null : NumericLiteralText(MaxLiteral);

		/// <summary>The bound in the parsing culture (see <see cref="CultureText"/>).</summary>
		public string? MinHelpText => MinLiteral is null ? null : CultureText(MinLiteral);

		/// <inheritdoc cref="MinHelpText"/>
		public string? MaxHelpText => MaxLiteral is null ? null : CultureText(MaxLiteral);
	}

	/// <summary>
	/// Reads a <c>[Range]</c>. A bound at or beyond the limits of the parameter's type, an infinity or <c>NaN</c> means "no limit".
	/// Returns null when that leaves no limit, or when a bound can't be read; <paramref name="report"/> then gets the reason and the
	/// argument at fault.
	/// </summary>
	private static RangeConstraint? TryBuildRangeConstraint(AttributeData attr, ISymbol host, Action<string, SyntaxNode?>? report = null)
	{
		var args = attr.ConstructorArguments;
		var type = BoundType(host);
		var limits = type is null ? null : NumericLimits(type);
		var syntax = (attr.ApplicationSyntaxReference?.GetSyntax() as AttributeSyntax)?.ArgumentList?.Arguments
			.Where(static a => a.NameEquals is null && a.NameColon is null)
			.Select(static a => a.Expression)
			.ToList();

		ExpressionSyntax? syntaxAt(int i) => syntax is not null && syntax.Count == args.Length ? syntax[i] : null;

		object? min;
		object? max;
		if (args.Length == 3)
		{
			var operand = args[0].Value as ITypeSymbol;
			if (operand is null || NumericLimits(operand) is null)
			{
				report?.Invoke($"typeof({operand?.ToDisplayString()}) isn't a C# number type.", syntaxAt(0));
				return null;
			}

			if (limits is null)
			{
				report?.Invoke($"the parameter isn't a C# number type but {type?.ToDisplayString()}.", syntaxAt(0));
				return null;
			}

			min = boundFromText(1);
			max = boundFromText(2);
			if (min is null || max is null)
				return null;

			object? boundFromText(int i)
			{
				var text = (args[i].Value as string)?.Trim() ?? "";
				if (ParseNumericInvariant(text, operand) is not { } parsed)
				{
					report?.Invoke($"\"{args[i].Value}\" isn't a valid {operand.ToDisplayString()} (bounds use the invariant culture).", syntaxAt(i));
					return null;
				}

				// C# compares a decimal only with a decimal or an integer, so a decimal on either side decides the literal's type
				if (type!.SpecialType == SpecialType.System_Decimal)
					return ParseNumericInvariant(text, type) ?? parsed;
				return parsed is decimal && type.SpecialType is SpecialType.System_Double or SpecialType.System_Single
					? Convert.ToDouble(parsed, CultureInfo.InvariantCulture)
					: parsed;
			}
		}
		else if (args.Length == 2)
		{
			min = boundFromConstant(0);
			max = boundFromConstant(1);

			// RangeAttribute has no decimal constructor: the source text keeps a decimal bound exact, so 0.1 is 0.1m
			object? boundFromConstant(int i) =>
				type?.SpecialType == SpecialType.System_Decimal && args[i].Value is double
					? DecimalFromLiteral(syntaxAt(i)) ?? ConvertNumeric(args[i].Value, type) ?? args[i].Value
					: args[i].Value;
		}
		else
			return null;

		var noMin = min is double.NaN or double.NegativeInfinity || (limits is { } lo && CompareNumbers(min!, lo.Min) <= 0);
		var noMax = max is double.NaN or double.PositiveInfinity || (limits is { } hi && CompareNumbers(max!, hi.Max) >= 0);
		return noMin && noMax ? null : new RangeConstraint(noMin ? null : FormatNumericLiteral(min), noMax ? null : FormatNumericLiteral(max));
	}

	private static object? DecimalFromLiteral(ExpressionSyntax? expression)
	{
		var negative = expression.IsKind(SyntaxKind.UnaryMinusExpression);
		if (expression is PrefixUnaryExpressionSyntax unary)
			expression = unary.Operand;
		return expression.IsKind(SyntaxKind.NumericLiteralExpression) && decimal.TryParse(
			((LiteralExpressionSyntax)expression!).Token.Text.Replace("_", "").TrimEnd('d', 'D'),
			NumberStyles.Float,
			CultureInfo.InvariantCulture,
			out var value
		) ? negative ? -value : value : null;
	}

	/// <summary>Reports each <c>[Range]</c> whose bounds can't be checked (AGH0047).</summary>
	private static void ReportRangeAttributeIssues(ISymbol host, DiagnosticAccumulator? acc, Location? fallbackLocation)
	{
		if (acc is null)
			return;
		foreach (var attr in AttributesOf(host))
		{
			if (attr.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) != RangeAttributeFq)
				continue;
			TryBuildRangeConstraint(
				attr,
				host,
				(reason, at) => acc.Add(
					InvalidRangeBounds,
					at?.GetLocation() ?? host.Locations.FirstOrDefault(static l => l.IsInSource) ?? fallbackLocation ?? Location.None,
					host.Name,
					reason
				)
			);
		}
	}

	/// <summary>The type, <c>[Range]</c> and <c>[Env]</c> diagnostics of an options type's own and inherited members.</summary>
	private static void ReportOptionsMemberIssues(INamedTypeSymbol type, DiagnosticAccumulator acc, Location location)
	{
		for (var t = type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
		{
			foreach (var member in t.GetMembers())
			{
				if (member.DeclaredAccessibility != Accessibility.Public || member.IsStatic)
					continue;
				if (member is IFieldSymbol field)
					ParameterModel.ReportTypeIssues(field, field.Type, acc, location, out _);
				else if (member is IPropertySymbol { GetMethod: not null, SetMethod: not null } property)
				{
					ParameterModel.ReportTypeIssues(property, property.Type, acc, location, out _);
					ReportEnvironmentOnlyIssues(property, property.Type, acc, location);
				}
			}
		}
	}
}
