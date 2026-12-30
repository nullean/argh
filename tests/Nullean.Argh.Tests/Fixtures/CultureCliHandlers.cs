using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Nullean.Argh.Parsing;

namespace Nullean.Argh.Tests.Fixtures;

/// <summary>Options of the <c>culture</c> namespace: they parse before and after the command.</summary>
internal sealed class CultureOptions : TestGlobalCliOptions
{
	/// <summary>A whole number.</summary>
	public int Limit { get; set; } = 1;

	/// <summary>A number.</summary>
	public double Factor { get; set; } = 1.5;

	/// <summary>An optional number.</summary>
	public double? Ratio { get; set; }

	/// <summary>An optional day.</summary>
	public DateOnly? Since { get; set; }

	/// <summary>A custom type.</summary>
	[ArgumentParser(typeof(OptionsNameParser))]
	public string? Mark { get; set; }
}

/// <summary>[AsParameters] DTO with a member of every type that parses with the parser options.</summary>
internal sealed class CultureArgs
{
	public decimal Amount { get; init; }
	public int? Count { get; init; }
	public long? Big { get; init; }
	public float? Single { get; init; }
	public double? Scale { get; init; }
	public DateTime? When { get; init; }
	public DateTimeOffset? At { get; init; }
	public DateOnly? Day { get; init; }
	public TimeSpan? Wait { get; init; }
	public List<decimal>? Amounts { get; init; }

	[ArgumentParser(typeof(OptionsNameParser))]
	public string? Tag { get; init; }
}

/// <summary>[AsParameters] DTO with <c>Point?</c> members for both ways a custom parser can support them.</summary>
internal sealed class OptionalPointArgs
{
	[ArgumentParser(typeof(CliTestHandlers.PointParser))]
	public CliTestHandlers.Point? Near { get; init; }

	[ArgumentParser(typeof(NullablePointParser))]
	public CliTestHandlers.Point? Either { get; init; }
}

/// <summary>Appends the options it was given to the value: <c>x@de-DE/Float</c>.</summary>
internal sealed class OptionsNameParser : IArgumentParser<string>
{
	public bool TryParse(string raw, ParserOptions options, out string value)
	{
		value = $"{raw}@{(options.Culture.Name.Length == 0 ? "invariant" : options.Culture.Name)}/{options.NumberStyles}";
		return true;
	}
}

/// <summary>A <c>Point?</c> must use the <c>IArgumentParser&lt;Point?&gt;</c>, which maps <c>none</c> to null; the other one rejects everything.</summary>
internal sealed class NullablePointParser : IArgumentParser<CliTestHandlers.Point>, IArgumentParser<CliTestHandlers.Point?>
{
	bool IArgumentParser<CliTestHandlers.Point>.TryParse(string raw, ParserOptions options, out CliTestHandlers.Point value)
	{
		value = default;
		return false;
	}

	bool IArgumentParser<CliTestHandlers.Point?>.TryParse(string raw, ParserOptions options, out CliTestHandlers.Point? value)
	{
		value = null;
		if (raw == "none")
			return true;
		if (!new CliTestHandlers.PointParser().TryParse(raw, options, out var point))
			return false;
		value = point;
		return true;
	}
}

internal static class CultureCliHandlers
{
	/// <summary>Echo the values that were given, in the invariant culture.</summary>
	/// <param name="o">Namespace options.</param>
	/// <param name="args">A value of every type that parses with the parser options.</param>
	/// <param name="envAmount">A number from the environment.</param>
	public static void Values(CultureOptions o, [AsParameters] CultureArgs args, [Env("ARGH_TEST_AMOUNT")] decimal? envAmount = null) =>
		Write(
			("amount", args.Amount),
			("count", args.Count),
			("big", args.Big),
			("single", args.Single),
			("scale", args.Scale),
			("when", args.When),
			("at", args.At),
			("day", args.Day),
			("wait", args.Wait),
			("amounts", args.Amounts is null ? null : string.Join(";", args.Amounts.Select(Text))),
			("tag", args.Tag),
			("env", envAmount)
		);

	/// <summary>Echo the namespace options in the invariant culture.</summary>
	public static void Options(CultureOptions o) => Write(("limit", o.Limit), ("factor", o.Factor), ("ratio", o.Ratio), ("since", o.Since), ("mark", o.Mark));

	/// <summary>Echo ok when every number is allowed.</summary>
	/// <param name="o">Namespace options.</param>
	/// <param name="rate">One of a fixed list.</param>
	/// <param name="step">Anything but one value.</param>
	/// <param name="ratio">A bounded value.</param>
	public static void Limits(
		CultureOptions o,
		[Argument, Range(0.5, 9.5)] double ratio,
		[AllowedValues(1.5, 2.5)] double rate = 1.5,
		[DeniedValues(0.5)] double? step = null
	) => Console.Out.WriteLine("ok");

	/// <summary>Echo optional points.</summary>
	public static void Points(
		CultureOptions o,
		[AsParameters] OptionalPointArgs args,
		[ArgumentParser(typeof(CliTestHandlers.PointParser))] CliTestHandlers.Point? at = null
	) => Write(("at", at), ("near", args.Near), ("either", args.Either));

	private static void Write(params (string Name, object? Value)[] values) =>
		Console.Out.WriteLine(string.Join("|", values.Where(v => v.Value is not null).Select(v => $"{v.Name}={Text(v.Value)}")));

	private static string Text(object? value) => value switch
	{
		CliTestHandlers.Point p => $"{p.X},{p.Y}",
		DateTime or DateTimeOffset or DateOnly => ((IFormattable)value).ToString("o", CultureInfo.InvariantCulture),
		_ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
	};

	private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
