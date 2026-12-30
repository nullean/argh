using System.ComponentModel;
using System.Globalization;
#if NET8_0_OR_GREATER
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
#endif

namespace Nullean.Argh.Runtime;

/// <summary>
/// Parses built-in value types with <see cref="ArghRuntime.ParserOptions"/>. Called from generated code; not intended for app code.
/// </summary>
/// <remarks>
/// There is no overload for <c>DateOnly</c>: an app that targets .NET 6 or 7 gets the netstandard2.0 build of this library, which
/// can't name that type, so generated code parses it itself.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArghValueParser
{
	/// <summary>Parses an <see cref="int"/>.</summary>
	public static bool TryParse(string? text, out int value) =>
		int.TryParse(text, ArghRuntime.ParserOptions.NumberStyles, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a <see cref="long"/>.</summary>
	public static bool TryParse(string? text, out long value) =>
		long.TryParse(text, ArghRuntime.ParserOptions.NumberStyles, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a <see cref="byte"/>: digits only, whatever the number styles.</summary>
	public static bool TryParse(string? text, out byte value) => byte.TryParse(text, NumberStyles.Integer, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a <see cref="float"/>.</summary>
	public static bool TryParse(string? text, out float value) =>
		float.TryParse(text, ArghRuntime.ParserOptions.NumberStyles, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a <see cref="double"/>.</summary>
	public static bool TryParse(string? text, out double value) =>
		double.TryParse(text, ArghRuntime.ParserOptions.NumberStyles, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a <see cref="decimal"/>.</summary>
	public static bool TryParse(string? text, out decimal value) =>
		decimal.TryParse(text, ArghRuntime.ParserOptions.NumberStyles, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a <see cref="DateTime"/>.</summary>
	public static bool TryParse(string? text, out DateTime value) =>
		DateTime.TryParse(text, ArghRuntime.ParserOptions.Culture, ArghRuntime.ParserOptions.DateTimeStyles, out value);

	/// <summary>Parses a <see cref="DateTimeOffset"/>.</summary>
	public static bool TryParse(string? text, out DateTimeOffset value) =>
		DateTimeOffset.TryParse(text, ArghRuntime.ParserOptions.Culture, ArghRuntime.ParserOptions.DateTimeStyles, out value);

	/// <summary>Parses a <see cref="TimeSpan"/>, including the compact forms of <see cref="ArghTimeSpan"/> such as <c>5m</c>.</summary>
	public static bool TryParse(string? text, out TimeSpan value) => ArghTimeSpan.TryParse(text, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a <see cref="char"/>.</summary>
	public static bool TryParse(string? text, out char value) => char.TryParse(text, out value);

	/// <summary>Parses a <see cref="Guid"/>.</summary>
	public static bool TryParse(string? text, out Guid value) => Guid.TryParse(text, out value);

#if NET8_0_OR_GREATER
	/// <summary>Parses a type that implements <see cref="IParsable{TSelf}"/>, explicitly or not.</summary>
	public static bool TryParseParsable<T>(string? text, [MaybeNullWhen(false)] out T value) where T : IParsable<T> =>
		T.TryParse(text, ArghRuntime.ParserOptions.Culture, out value);

	/// <summary>Parses a number type that has no overload of its own, such as <see cref="short"/>.</summary>
	public static bool TryParseNumber<T>(string? text, [MaybeNullWhen(false)] out T value) where T : INumberBase<T> =>
		T.TryParse(text, ArghRuntime.ParserOptions.NumberStyles, ArghRuntime.ParserOptions.Culture, out value);
#endif
}
