using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Nullean.Argh.Runtime;

/// <summary>Sets the parser options before <c>Main</c> from <c>ARGH_TEST_CULTURE</c>, <c>ARGH_TEST_NUMBER_STYLES</c> and <c>ARGH_TEST_DATE_STYLES</c>.</summary>
internal static class TestHostParserOptions
{
	[ModuleInitializer]
	[SuppressMessage("Usage", "CA2255", Justification = "Test host only: the options must be set before the CLI runs.")]
	internal static void Apply()
	{
		// The machine's culture must never matter
		if (Environment.GetEnvironmentVariable("ARGH_TEST_CURRENT_CULTURE") is { Length: > 0 } current)
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(current);
		if (Environment.GetEnvironmentVariable("ARGH_TEST_CULTURE") is { Length: > 0 } culture)
			ArghRuntime.ParserOptions.Culture = CultureInfo.GetCultureInfo(culture);
		if (Environment.GetEnvironmentVariable("ARGH_TEST_NUMBER_STYLES") is { Length: > 0 } numberStyles)
			ArghRuntime.ParserOptions.NumberStyles = Enum.Parse<NumberStyles>(numberStyles);
		if (Environment.GetEnvironmentVariable("ARGH_TEST_DATE_STYLES") is { Length: > 0 } dateStyles)
			ArghRuntime.ParserOptions.DateTimeStyles = Enum.Parse<DateTimeStyles>(dateStyles);
	}
}
