using System.Collections.Immutable;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary>
/// Types that implement <c>IParsable&lt;T&gt;</c> are parsed with it, after
/// <c>[ArgumentParser]</c> and the built-in kinds.
/// </summary>
public class ParsableGeneratorTests
{
	private const string AppSource =
		"""
		using System;
		using System.Diagnostics.CodeAnalysis;
		using System.Globalization;
		using Nullean.Argh;
		using Nullean.Argh.Builder;
		using Nullean.Argh.Parsing;

		namespace App
		{
			public readonly record struct OrderId(int Number) : IParsable<OrderId>
			{
				public static OrderId Parse(string s, IFormatProvider? provider) => new(int.Parse(s, provider));
				public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out OrderId result)
				{
					var ok = int.TryParse(s, NumberStyles.Integer, provider, out var n);
					result = new OrderId(n);
					return ok;
				}
			}

			public sealed class Hidden : IParsable<Hidden>
			{
				static Hidden IParsable<Hidden>.Parse(string s, IFormatProvider? provider) => new();
				static bool IParsable<Hidden>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out Hidden result)
				{
					result = new Hidden();
					return true;
				}
			}

			public sealed class OrderIdParser : IArgumentParser<OrderId>
			{
				public bool TryParse(string raw, ParserOptions options, out OrderId value)
				{
					value = new OrderId(1);
					return true;
				}
			}

			public static class Commands
			{
				public static void Run(OrderId plain, Hidden hidden, [ArgumentParser(typeof(OrderIdParser))] OrderId viaParser, ushort port, int count = 1) { }
			}

			public static class Program
			{
				public static void Configure(IArghBuilder app) => app.Map("run", Commands.Run);
			}
		}
		""";

	[Test]
	public void An_ArgumentParser_wins_over_IParsable_and_built_in_kinds_keep_their_own_parsing()
	{
		var generated = Generate(out _);

		generated.Should().Contain("TryParseParsable<global::App.OrderId>(");
		generated.Should().Contain("TryParseParsable<global::App.Hidden>(");
		generated.Should().Contain("new global::App.OrderIdParser()");
		// viaParser doesn't use OrderId's own TryParse
		generated.Split("TryParseParsable<global::App.OrderId>(").Should().HaveCount(2);
		// ushort implements INumberBase, so the number styles reach it, and int keeps its own overload
		generated.Should().Contain("TryParseNumber<ushort>(");
		generated.Should().NotContain("TryParseNumber<int>").And.NotContain("TryParseParsable<int>");
	}

	[Test]
	public void Explicit_implementations_compile()
	{
		Generate(out var output);

		// ArghTypeBindingExtensions.g.cs uses C# 14 extension blocks, which the Roslyn version these tests reference can't parse.
		var errors = output
			.GetDiagnostics()
			.Where(d => d.Severity == DiagnosticSeverity.Error)
			.Where(d => d.Location.SourceTree?.FilePath.EndsWith("ArghTypeBindingExtensions.g.cs", StringComparison.Ordinal) != true)
			.ToList();
		errors.Should().BeEmpty();
	}

	private static string Generate(out Compilation output)
	{
		var parseOptions = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER"]);
		var tree = CSharpSyntaxTree.ParseText(SourceText.From(AppSource, Encoding.UTF8), parseOptions, path: "Program.cs");
		var compilation = CSharpCompilation.Create(
			"App",
			new[] { tree },
			BuildReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);
		var userErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
		userErrors.Should().BeEmpty();

		GeneratorDriver driver = CSharpGeneratorDriver.Create(new[] { new CliParserGenerator().AsSourceGenerator() }, parseOptions: parseOptions);
		driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out output, out _);
		var result = driver.GetRunResult().Results.Single();
		result.Exception.Should().BeNull();
		return string.Concat(result.GeneratedSources.Select(static s => s.SourceText.ToString()));
	}

	private static ImmutableArray<MetadataReference> BuildReferences()
	{
		var builder = ImmutableArray.CreateBuilder<MetadataReference>();
		foreach (var path in ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator))
			builder.Add(MetadataReference.CreateFromFile(path));
		builder.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location));
		builder.Add(MetadataReference.CreateFromFile(typeof(Nullean.Argh.Runtime.ArghRuntime).Assembly.Location));
		return builder.ToImmutable();
	}
}
