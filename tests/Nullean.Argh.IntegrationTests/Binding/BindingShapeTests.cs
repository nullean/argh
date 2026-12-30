using System.Linq;
using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Binding;

/// <summary>Collection shapes and the Guid, char and byte scalars, bound through the <c>bind</c> namespace of the CLI host.</summary>
public class BindingShapeTests
{
	private const string GuidText = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

	private static string Stdout(params string[] args)
	{
		var result = CliHostRunner.Run(args);
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		return CliHostRunner.StdoutText(result).Trim();
	}

	private static string Stdout(IReadOnlyDictionary<string, string> env, params string[] args)
	{
		var result = CliHostRunner.Run(env, args);
		result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
		return CliHostRunner.StdoutText(result).Trim();
	}

	private static string Failure(params string[] args)
	{
		var result = CliHostRunner.Run(args);
		result.ExitCode.Should().Be(2);
		return ConsoleOutput.Normalize(CliHostRunner.StderrText(result));
	}

	// ── collection shapes ────────────────────────────────────────────────

	[Test]
	[Arguments("ilist", "ilist:3,1,2:3")]
	[Arguments("icollection", "icollection:3,1,2:3")]
	[Arguments("ireadonlycollection", "ireadonlycollection:3,1,2:3")]
	[Arguments("immutable-array", "immutablearray:3,1,2:3")]
	[Arguments("ienumerable", "ienumerable:3,1,2")]
	[Arguments("iset", "iset:1,2,3:3")]
	[Arguments("hashset", "hashset:1,2,3:3")]
	public void Repeated_flag_binds_into_every_collection_shape(string command, string expected) =>
		Stdout("bind", command, "--values", "3", "--values", "1", "--values", "2").Should().Be(expected);

	[Test]
	[Arguments("iset")]
	[Arguments("hashset")]
	public void Set_shapes_reject_duplicate_values(string command)
	{
		var err = Failure("bind", command, "--values", "1", "--values", "1");
		err.Should().Contain("duplicate value '1' for --values");
	}

	[Test]
	public void Set_of_enums_binds_by_member_name() => Stdout("bind", "iset-enum", "--colors", "blue", "--colors", "red").Should().Be("iset-enum:Red,Blue");

	[Test]
	public void Set_of_enums_rejects_an_unknown_member() => Failure("bind", "iset-enum", "--colors", "purple").Should().Contain("--colors");

	[Test]
	public void Element_parse_error_names_the_flag_and_value()
	{
		var err = Failure("bind", "immutable-array", "--values", "1", "--values", "x");
		err.Should().Contain("Error: invalid int for --values: 'x'.");
	}

	[Test]
	public void Missing_required_collection_flag_is_an_error() => Failure("bind", "ilist").Should().Contain("missing required flag --values");

	[Test]
	public void CollectionSyntax_separator_binds_immutable_array() =>
		Stdout("bind", "immutable-array-sep", "--names", "a,b,c").Should().Be("immutablearray-sep:a,b,c");

	[Test]
	public void CollectionSyntax_separator_binds_hash_set_and_rejects_duplicates()
	{
		Stdout("bind", "hashset-sep", "--values", "3,1,2").Should().Be("hashset-sep:1,2,3");
		Failure("bind", "hashset-sep", "--values", "1,1").Should().Contain("duplicate value '1' for --values");
	}

	[Test]
	public void Optional_list_is_null_when_unset_and_filled_when_given()
	{
		Stdout("bind", "opt-ilist").Should().Be("opt-ilist:null");
		Stdout("bind", "opt-ilist", "--values", "4", "--values", "5").Should().Be("opt-ilist:4,5");
	}

	[Test]
	public void Optional_set_is_null_when_unset_and_filled_when_given()
	{
		Stdout("bind", "opt-iset").Should().Be("opt-iset:null");
		Stdout("bind", "opt-iset", "--values", "5", "--values", "4").Should().Be("opt-iset:4,5");
	}

	[Test]
	public void Optional_immutable_array_is_empty_when_unset_and_filled_when_given()
	{
		Stdout("bind", "opt-immutable-array").Should().Be("opt-immutablearray:empty");
		Stdout("bind", "opt-immutable-array", "--values", "4", "--values", "5").Should().Be("opt-immutablearray:4,5");
	}

	// ── count constraints ────────────────────────────────────────────────

	[Test]
	[Arguments("min-ienumerable", "must have at least 2 items")]
	[Arguments("min-icollection", "must have at least 2 items")]
	[Arguments("min-hashset", "must have at least 2 items")]
	[Arguments("min-ireadonlycollection", "must have at least 2 items")]
	public void MinLength_rejects_too_few_items(string command, string message) =>
		Failure("bind", command, "--values", "1").Should().Contain($"--values: {message}.");

	[Test]
	[Arguments("min-ienumerable", "min-ienumerable:1,2")]
	[Arguments("min-icollection", "min-icollection:1,2")]
	[Arguments("min-hashset", "min-hashset:1,2")]
	[Arguments("min-ireadonlycollection", "min-ireadonlycollection:1,2")]
	public void MinLength_accepts_enough_items(string command, string expected) =>
		Stdout("bind", command, "--values", "1", "--values", "2").Should().Be(expected);

	[Test]
	public void MaxLength_on_ienumerable_and_immutable_array_rejects_too_many_items()
	{
		Failure("bind", "max-ienumerable", "--values", "1", "--values", "2", "--values", "3").Should().Contain("--values: must have at most 2 items.");
		Failure("bind", "max-immutable-array", "--values", "1", "--values", "2", "--values", "3").Should().Contain("--values: must have at most 2 items.");
		Stdout("bind", "max-immutable-array", "--values", "1", "--values", "2").Should().Be("max-immutablearray:1,2");
		Stdout("bind", "max-ienumerable", "--values", "1").Should().Be("max-ienumerable:1");
	}

	// ── Guid ─────────────────────────────────────────────────────────────

	[Test]
	public void Guid_binds_in_any_standard_format()
	{
		Stdout("bind", "guid", "--id", GuidText).Should().Be($"guid:{GuidText}");
		Stdout("bind", "guid", "--id", GuidText.ToUpperInvariant()).Should().Be($"guid:{GuidText}");
		Stdout("bind", "guid", "--id", GuidText.Replace("-", "")).Should().Be($"guid:{GuidText}");
	}

	[Test]
	public void Guid_with_garbage_exits_2_with_the_standard_scalar_error()
	{
		var err = Failure("bind", "guid", "--id", "nope");
		err.Should().Contain("Error: invalid Guid for --id: 'nope'.");
		err.Should().Contain("--id <guid>");
	}

	[Test]
	public void Optional_guid_is_null_when_unset_and_parsed_when_given()
	{
		Stdout("bind", "opt-guid").Should().Be("opt-guid:null");
		Stdout("bind", "opt-guid", "--id", GuidText).Should().Be($"opt-guid:{GuidText}");
		Failure("bind", "opt-guid", "--id", "nope").Should().Contain("Error: invalid Guid for --id: 'nope'.");
	}

	[Test]
	public void Guid_positional_binds_and_rejects_garbage()
	{
		Stdout("bind", "guid-arg", GuidText).Should().Be($"guid-arg:{GuidText}");
		Failure("bind", "guid-arg", "nope").Should().Contain("Error: invalid Guid for --id: 'nope'.");
	}

	[Test]
	public void Guid_flag_falls_back_to_its_env_var()
	{
		var env = new Dictionary<string, string> { ["ARGH_BIND_GUID"] = GuidText };
		Stdout(env, "bind", "guid-env").Should().Be($"guid-env:{GuidText}");
		Stdout("bind", "guid-env").Should().Be("guid-env:null");
	}

	[Test]
	public void Guid_list_binds_each_element_and_reports_the_bad_one()
	{
		Stdout("bind", "guid-list", "--ids", GuidText, "--ids", GuidText).Should().Be($"guid-list:{GuidText},{GuidText}");
		Failure("bind", "guid-list", "--ids", GuidText, "--ids", "x").Should().Contain("Error: invalid Guid for --ids: 'x'.");
	}

	[Test]
	public void Guid_variadic_positional_binds_all_items()
	{
		Stdout("bind", "guid-variadic", GuidText, GuidText).Should().Be("guid-variadic:2");
		var result = CliHostRunner.Run("bind", "guid-variadic", GuidText, "x");
		result.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(result)).Should().Contain("Error: invalid Guid for --ids: 'x'.");
	}

	// ── char ─────────────────────────────────────────────────────────────

	[Test]
	public void Char_binds_a_single_character()
	{
		Stdout("bind", "char", "--letter", "x").Should().Be("char:x");
		// The host writes in the console code page when a test sets one, and Stdout decodes UTF-8
		var codePage = Environment.GetEnvironmentVariable("ARGH_TEST_CONSOLE_CODEPAGE");
		if (string.IsNullOrEmpty(codePage) || codePage == "65001")
			Stdout("bind", "opt-char", "--letter", "é").Should().Be("opt-char:é");
		Stdout("bind", "opt-char").Should().Be("opt-char:null");
	}

	[Test]
	[Arguments("")]
	[Arguments("ab")]
	public void Char_rejects_anything_but_one_character(string raw)
	{
		var err = Failure("bind", "char", "--letter", raw);
		err.Should().Contain($"Error: invalid char for --letter: '{raw}'.");
		Failure("bind", "opt-char", "--letter", "ab").Should().Contain("Error: invalid char for --letter: 'ab'.");
	}

	// ── byte ─────────────────────────────────────────────────────────────

	[Test]
	public void Byte_binds_within_range_and_uses_defaults()
	{
		Stdout("bind", "byte", "--level", "255").Should().Be("byte:255");
		Stdout("bind", "opt-byte", "--level", "0").Should().Be("opt-byte:0");
		Stdout("bind", "opt-byte").Should().Be("opt-byte:null");
		Stdout("bind", "byte-default").Should().Be("byte-default:7,");
		Stdout("bind", "byte-default", "--level", "9", "--sep", ";").Should().Be("byte-default:9;");
	}

	[Test]
	[Arguments("256")]
	[Arguments("-1")]
	[Arguments("1.5")]
	[Arguments("1.0")]
	[Arguments("1e1")]
	[Arguments("abc")]
	public void Byte_rejects_out_of_range_and_non_integers(string raw)
	{
		Failure("bind", "byte", "--level", raw).Should().Contain($"Error: invalid byte for --level: '{raw}'.");
		Failure("bind", "opt-byte", "--level", raw).Should().Contain($"Error: invalid byte for --level: '{raw}'.");
	}

	[Test]
	public void Byte_and_char_collections_bind_element_wise()
	{
		Stdout("bind", "byte-array", "--bytes", "1", "--bytes", "255").Should().Be("byte-array:1,255");
		Failure("bind", "byte-array", "--bytes", "256").Should().Contain("Error: invalid byte for --bytes: '256'.");
		Stdout("bind", "char-set", "--letters", "b", "--letters", "a").Should().Be("char-set:ab");
		Failure("bind", "char-set", "--letters", "a", "--letters", "a").Should().Contain("duplicate value 'a' for --letters");
	}

	// ── help ─────────────────────────────────────────────────────────────

	[Test]
	public void Help_shows_type_hints_for_the_new_scalars()
	{
		var result = CliHostRunner.Run(new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, "bind", "guid", "--help");
		result.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(result)).Should().Contain("--id <guid>");
		Failure("bind", "byte").Should().Contain("--level <byte>");
		Failure("bind", "char").Should().Contain("--letter <char>");
	}

	// ── schema ───────────────────────────────────────────────────────────

	private static JsonElement SchemaParameter(JsonDocument doc, string command, string parameter)
	{
		var cmd = doc
			.RootElement
			.GetProperty("namespaces")
			.EnumerateArray()
			.First(n => n.GetProperty("segment").GetString() == "bind")
			.GetProperty("commands")
			.EnumerateArray()
			.First(c => c.GetProperty("name").GetString() == command);
		return cmd.GetProperty("parameters").EnumerateArray().First(p => p.GetProperty("name").GetString() == parameter);
	}

	[Test]
	[Arguments("guid", "id", "string", null)]
	[Arguments("char", "letter", "string", null)]
	[Arguments("byte", "level", "integer", null)]
	[Arguments("guid-list", "ids", "array", "string")]
	[Arguments("byte-array", "bytes", "array", "integer")]
	[Arguments("immutable-array", "values", "array", "integer")]
	public void Schema_maps_new_types_to_json_schema_primitives(string command, string parameter, string type, string? elementType)
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));

		var p = SchemaParameter(doc, command, parameter);
		p.GetProperty("type").GetString().Should().Be(type);
		if (elementType is not null)
		{
			p.GetProperty("elementType").GetString().Should().Be(elementType);
			p.GetProperty("repeatable").GetBoolean().Should().BeTrue();
		}
	}
}
