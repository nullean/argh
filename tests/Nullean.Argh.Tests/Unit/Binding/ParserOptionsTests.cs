using System.Globalization;
using AwesomeAssertions;
using Nullean.Argh.Parsing;
using Nullean.Argh.Runtime;
using Nullean.Argh.Tests.Fixtures;

namespace Nullean.Argh.Tests.Unit.Binding;

/// <summary><see cref="ArghRuntime.ParserOptions"/> and the <c>TryParseArgh</c> overloads that take options.</summary>
[NotInParallel]
public class ParserOptionsTests
{
	private static readonly ParserOptions German = new() { Culture = CultureInfo.GetCultureInfo("de-DE") };

	[After(Test)]
	public void RestoreDefaults() => ArghRuntime.ParserOptions = null!;

	[Test]
	public void Defaults()
	{
		ArghRuntime.ParserOptions.Culture.Should().BeSameAs(CultureInfo.InvariantCulture);
		ArghRuntime.ParserOptions.NumberStyles.Should().Be(NumberStyles.Float);
		ArghRuntime.ParserOptions.DateTimeStyles.Should().Be(DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces);
	}

	[Test]
	public void A_utc_date_stays_utc_by_default()
	{
		CultureArgs.TryParseArgh(["--amount", "1", "--when", "2024-06-15T14:30:00Z"], out var args).Should().BeTrue();
		args!.When!.Value.Kind.Should().Be(DateTimeKind.Utc);
	}

	[Test]
	public void TryParseArgh_takes_options_for_one_call()
	{
		CultureArgs.TryParseArgh(["--amount", "1,5", "--tag", "x"], German, out var member).Should().BeTrue();
		member!.Amount.Should().Be(1.5m);
		member.Tag.Should().Be("x@de-DE/Float");
		CultureArgs.TryParseArghExact(["--amount", "2,5"], German, out var exact).Should().BeTrue();
		exact!.Amount.Should().Be(2.5m);
		typeof(CultureArgs).TryParseArgh<CultureArgs>(["--amount", "3,5"], German, out var byType).Should().BeTrue();
		byType!.Amount.Should().Be(3.5m);
		typeof(CultureArgs).TryParseArghExact<CultureArgs>(["--amount", "4,5"], German, out var exactByType).Should().BeTrue();
		exactByType!.Amount.Should().Be(4.5m);

		ArghRuntime.ParserOptions.Culture.Should().BeSameAs(CultureInfo.InvariantCulture);
		CultureArgs.TryParseArgh(["--amount", "1.5"], out var invariant).Should().BeTrue();
		invariant!.Amount.Should().Be(1.5m);
	}

	[Test]
	public void The_app_sets_the_options_and_UseCulture_keeps_the_styles()
	{
		new ArghApp().UseParserOptions(new ParserOptions { NumberStyles = NumberStyles.Integer, DateTimeStyles = DateTimeStyles.AdjustToUniversal });
		new ArghApp().UseCulture(CultureInfo.GetCultureInfo("de-DE"));

		ArghRuntime.ParserOptions.Culture.Name.Should().Be("de-DE");
		ArghRuntime.ParserOptions.NumberStyles.Should().Be(NumberStyles.Integer);
		ArghRuntime.ParserOptions.DateTimeStyles.Should().Be(DateTimeStyles.AdjustToUniversal);
	}
}
