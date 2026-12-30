using System.Globalization;

namespace Nullean.Argh.Help;

/// <summary>
/// The width of text in a terminal, where Chinese, Japanese and Korean characters and emoji take two columns and combining
/// marks none. The source generator compiles this file too.
/// </summary>
internal static class TextWidth
{
	public static int Of(string text)
	{
		var width = 0;
		for (var i = 0; i < text.Length; i++)
		{
			var isPair = char.IsSurrogatePair(text, i);
			width += Of(isPair ? char.ConvertToUtf32(text, i) : text[i], CharUnicodeInfo.GetUnicodeCategory(text, i));
			if (isPair)
				i++;
		}

		return width;
	}

	/// <summary><paramref name="text"/> with spaces up to <paramref name="width"/> columns.</summary>
	public static string PadRight(string text, int width) => text + new string(' ', Math.Max(0, width - Of(text)));

	private static int Of(int codePoint, UnicodeCategory category) =>
		category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format ? 0 : IsWide(codePoint) ? 2 : 1;

	/// <summary>The blocks with East Asian Width W or F.</summary>
	private static bool IsWide(int c) =>
		c is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF and not 0x303F or >= 0xA960 and <= 0xA97F or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE6F or >= 0xFF01 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1F64F or >= 0x1F900 and <= 0x1F9FF or >= 0x20000 and <= 0x3FFFD;
}
