using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	/// <summary>
	/// A C# literal that keeps the exact type of a numeric constant: a suffix where C# has one (<c>1.5d</c>, <c>1.5m</c>, <c>5L</c>),
	/// a cast where it doesn't (<c>(short)(-5)</c>), and the named constant for non-finite values (<c>global::System.Double.NaN</c>).
	/// Invariant culture, round-trip precision. Null for a value that isn't a C# number.
	/// </summary>
	private static string? FormatNumericLiteral(object? value) => value switch
	{
		int i => i.ToString(CultureInfo.InvariantCulture),
		long l => l.ToString(CultureInfo.InvariantCulture) + "L",
		uint u => u.ToString(CultureInfo.InvariantCulture) + "U",
		ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
		short s => $"(short)({s.ToString(CultureInfo.InvariantCulture)})",
		ushort us => $"(ushort)({us.ToString(CultureInfo.InvariantCulture)})",
		byte b => $"(byte)({b.ToString(CultureInfo.InvariantCulture)})",
		sbyte sb => $"(sbyte)({sb.ToString(CultureInfo.InvariantCulture)})",
		float f => FloatLiteral(f),
		double d => DoubleLiteral(d),
		decimal m => m.ToString(CultureInfo.InvariantCulture) + "m",
		_ => null,
	};

	private static string DoubleLiteral(double d)
	{
		if (NonFiniteName(d) is { } name)
			return "global::System.Double." + name;
		if (d.Equals(0d) && BitConverter.DoubleToInt64Bits(d) < 0)
			return "-0d";
		// "R" doesn't always round-trip on .NET Framework, which runs the generator in Visual Studio
		var text = d.ToString("R", CultureInfo.InvariantCulture);
		if (!double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture).Equals(d))
			text = d.ToString("G17", CultureInfo.InvariantCulture);
		return text + "d";
	}

	private static string FloatLiteral(float f)
	{
		if (NonFiniteName(f) is { } name)
			return "global::System.Single." + name;
		if (f.Equals(0f) && BitConverter.DoubleToInt64Bits(f) < 0)
			return "-0f";
		var text = f.ToString("R", CultureInfo.InvariantCulture);
		if (!float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture).Equals(f))
			text = f.ToString("G9", CultureInfo.InvariantCulture);
		return text + "f";
	}

	private static string? NonFiniteName(double d) =>
		double.IsNaN(d) ? "NaN" : double.IsPositiveInfinity(d) ? "PositiveInfinity" : double.IsNegativeInfinity(d) ? "NegativeInfinity" : null;

	private static readonly Regex NumericLiteralPattern = new(
		@"^(?:\([a-z]+\)\((?<value>-?[0-9]+)\)|(?<value>-?[0-9][0-9.E+\-]*)(?:UL|L|U|m|d|f)?)$",
		RegexOptions.CultureInvariant
	);

	/// <summary>
	/// The number a literal from <see cref="FormatNumericLiteral"/> stands for, as help and <c>__schema</c> show it: without suffix or
	/// cast. Other text is returned as is.
	/// </summary>
	private static string NumericLiteralText(string literal)
	{
		if (literal.StartsWith("global::System.Double.", StringComparison.Ordinal) || literal.StartsWith("global::System.Single.", StringComparison.Ordinal))
			return literal.Substring(literal.LastIndexOf('.') + 1).Replace("PositiveInfinity", "Infinity").Replace("NegativeInfinity", "-Infinity");
		var match = NumericLiteralPattern.Match(literal);
		return match.Success ? match.Groups["value"].Value : literal;
	}

	/// <summary>
	/// <paramref name="value"/> in the numeric type <paramref name="target"/>, or null when that loses something. A <c>double</c> becomes
	/// the nearest <c>float</c> or <c>decimal</c>, because 0.1 in an attribute on a <c>float</c> means 0.1f.
	/// </summary>
	private static object? ConvertNumeric(object? value, ITypeSymbol? target)
	{
		if (target is null || ClrNumericType(target) is not { } clrType || FormatNumericLiteral(value) is null)
			return null;
		if (value!.GetType() == clrType)
			return value;
		try
		{
			// Through the text: how Convert.ChangeType rounds a double to a decimal depends on the .NET version that runs the generator
			if (clrType == typeof(decimal) && value is double or float)
				return NonFiniteName(Convert.ToDouble(value, CultureInfo.InvariantCulture)) is null
					? decimal.Parse(NumericLiteralText(FormatNumericLiteral(value)!), NumberStyles.Float, CultureInfo.InvariantCulture)
					: null;

			var converted = Convert.ChangeType(value, clrType, CultureInfo.InvariantCulture);
			var back = Convert.ChangeType(converted, value.GetType(), CultureInfo.InvariantCulture);
			return back.Equals(value) || (value is double d && converted is float && Math.Abs(d) <= float.MaxValue) ? converted : null;
		}
		catch (Exception e) when (e is OverflowException or InvalidCastException)
		{
			return null;
		}
	}

	/// <summary>
	/// Parses <paramref name="text"/> as the number type <paramref name="target"/> with the invariant culture. Null when it isn't one:
	/// <c>"1e3"</c> and <c>"1.0"</c> are valid integers, <c>"1.5"</c> isn't.
	/// </summary>
	private static object? ParseNumericInvariant(string text, ITypeSymbol target)
	{
		const NumberStyles styles = NumberStyles.Float;
		var culture = CultureInfo.InvariantCulture;
		try
		{
			return target.SpecialType switch
			{
				SpecialType.System_Int32 => int.Parse(text, styles, culture),
				SpecialType.System_Int64 => long.Parse(text, styles, culture),
				SpecialType.System_UInt32 => uint.Parse(text, styles, culture),
				SpecialType.System_UInt64 => ulong.Parse(text, styles, culture),
				SpecialType.System_Int16 => short.Parse(text, styles, culture),
				SpecialType.System_UInt16 => ushort.Parse(text, styles, culture),
				SpecialType.System_Byte => byte.Parse(text, styles, culture),
				SpecialType.System_SByte => sbyte.Parse(text, styles, culture),
				SpecialType.System_Single => float.Parse(text, styles, culture),
				SpecialType.System_Double => double.Parse(text, styles, culture),
				SpecialType.System_Decimal => decimal.Parse(text, styles, culture),
				_ => null,
			};
		}
		catch (Exception e) when (e is OverflowException or FormatException)
		{
			return null;
		}
	}

	private static Type? ClrNumericType(ITypeSymbol type) => NumericLimits(type)?.Min.GetType();

	/// <summary>The smallest and largest value of a C# number type, or null for another type.</summary>
	private static (object Min, object Max)? NumericLimits(ITypeSymbol type) => type.SpecialType switch
	{
		SpecialType.System_Int32 => (int.MinValue, int.MaxValue),
		SpecialType.System_Int64 => (long.MinValue, long.MaxValue),
		SpecialType.System_UInt32 => (uint.MinValue, uint.MaxValue),
		SpecialType.System_UInt64 => (ulong.MinValue, ulong.MaxValue),
		SpecialType.System_Int16 => (short.MinValue, short.MaxValue),
		SpecialType.System_UInt16 => (ushort.MinValue, ushort.MaxValue),
		SpecialType.System_Byte => (byte.MinValue, byte.MaxValue),
		SpecialType.System_SByte => (sbyte.MinValue, sbyte.MaxValue),
		SpecialType.System_Single => (float.MinValue, float.MaxValue),
		SpecialType.System_Double => (double.MinValue, double.MaxValue),
		SpecialType.System_Decimal => (decimal.MinValue, decimal.MaxValue),
		_ => null,
	};

	/// <summary>
	/// Compares integers and decimals exactly. With a <c>double</c> or <c>float</c> on either side it compares as <c>double</c>, so
	/// <c>long.MaxValue</c> passed to the <c>double</c> constructor of <c>[Range]</c> still equals <c>long.MaxValue</c>.
	/// </summary>
	private static int CompareNumbers(object a, object b) =>
		a is double or float || b is double or float
			? Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture))
			: Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture));

	/// <summary>The type one value of a parameter, property or field binds to: that of an element for a collection, and without <c>Nullable&lt;T&gt;</c>.</summary>
	private static ITypeSymbol? BoundType(ISymbol host)
	{
		var type = host switch
		{
			IParameterSymbol p => p.Type,
			IPropertySymbol p => p.Type,
			IFieldSymbol f => f.Type,
			_ => null
		};
		return UnwrapNullable(type is not null && TryUnwrapCollectionType(type, out var element) ? element : type);
	}

	/// <summary>Attribute constants as C# literals. A number takes the type of <paramref name="host"/>, so 1 on a <c>decimal</c> is 1m.</summary>
	private static ImmutableArray<string> ConstantLiterals(ImmutableArray<TypedConstant> constants, ISymbol host)
	{
		var type = BoundType(host);
		return constants.Select(
			c => c.Kind == TypedConstantKind.Primitive && FormatNumericLiteral(ConvertNumeric(c.Value, type) ?? c.Value) is { } number
				? number
				: c.ToCSharpString()
		).ToImmutableArray();
	}

	private static ITypeSymbol? UnwrapNullable(ITypeSymbol? type) =>
		type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;
}
