using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Nullean.Argh.Tests.Fixtures;

internal enum NumberLevel
{
	Low = 0,
	High = 10,
}

[Flags]
internal enum NumberAccess
{
	None = 0,
	Read = 1,
	Write = 2,
}

/// <summary>Options of the <c>numbers</c> namespace: defaults and limits that need typed literals.</summary>
internal sealed class NumberOptions : TestGlobalCliOptions
{
	/// <summary>Both bounds.</summary>
	[Range(1, 10)]
	public int Shards { get; set; } = 3;

	/// <summary>A negative default.</summary>
	public double Offset { get; set; } = -1.5;

	/// <summary>A decimal default.</summary>
	public decimal Fee { get; set; } = 0.25m;

	/// <summary>A denied value.</summary>
	[DeniedValues(13)]
	public int? Lucky { get; set; }
}

internal static class NumberCliHandlers
{
	/// <summary>Echo numbers and enums that all have defaults.</summary>
	public static void Defaults(
		NumberOptions o,
		decimal money = 1.50m,
		float factor = 0.5f,
		long count = 5,
		double missing = double.NaN,
		int? unset = null,
		NumberLevel? level = null,
		NumberAccess access = NumberAccess.Read | NumberAccess.Write
	) =>
		Console.Out.WriteLine(
			string.Create(
				CultureInfo.InvariantCulture,
				$"numbers:{money}|{factor}|{count}|{missing}|{unset}|{level}|{(int)access}|{o.Shards}|{o.Offset}|{o.Fee}|{o.Lucky}"
			)
		);

	/// <summary>Echo ok when every value is in range.</summary>
	public static void Limits(
		NumberOptions o,
		[Range(1, long.MaxValue)] long? atLeast = null,
		[Range(double.MinValue, 100)] double? atMost = null,
		[Range(int.MinValue, int.MaxValue)] int? any = null,
		[Range(0.1, 0.3)] decimal? exact = null,
		[Range(typeof(decimal), "1", "2.5")] decimal? text = null,
		[AllowedValues(double.NaN, 1.5)] double? allowed = null,
		[AllowedValues(NumberLevel.High)] NumberLevel? level = null
	) => Console.Out.WriteLine("limits:ok");
}
