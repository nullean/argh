namespace Nullean.Argh.Parsing;

/// <summary>Parses a CLI string into a custom type (implemented by the user; invoked from generated code).</summary>
public interface IArgumentParser<T>
{
	/// <summary>Parses <paramref name="raw"/>, a value from the command line or an environment variable.</summary>
	/// <param name="raw">The value to parse.</param>
	/// <param name="options">
	/// The options set with <c>UseParserOptions</c> (invariant culture by default). Use them for culture-sensitive parsing, so
	/// custom types parse like the built-in ones.
	/// </param>
	/// <param name="value">The parsed value.</param>
	/// <returns><see langword="true"/> when <paramref name="raw"/> is valid.</returns>
	bool TryParse(string raw, ParserOptions options, out T value);
}
