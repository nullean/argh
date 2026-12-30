using System.Linq;
using System.Text.Json;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Completions;

public class SchemaTests
{
	[Test]
	public void Schema_is_plain_ascii_and_decodes_to_the_original_text()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		var json = CliHostRunner.StdoutText(result);
		json.Where(c => c > 0x7E).Should().BeEmpty(@"non-ASCII text must be written as \uXXXX escapes");
		json.Should().Contain(@"caf\u00e9").And.Contain(@"\ud83d\ude00");

		using var doc = JsonDocument.Parse(json);
		var cmd = doc.RootElement.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "non-ascii-docs");
		cmd.GetProperty("notes").GetString().Should().Be("Remarks: naïve café, 日本語, 😀. Entities: é 🚀.");
		var speed = cmd.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "speed");
		speed.GetProperty("summary").GetString().Should().Be("Speed — fast or slow, 速い, 🚀.");

		var ns = doc.RootElement.GetProperty("namespaces").EnumerateArray().Single(n => n.GetProperty("segment").GetString() == "unicode");
		var commands = ns.GetProperty("commands").EnumerateArray().ToArray();
		commands.Select(c => c.GetProperty("name").GetString()).Should().BeEquivalentTo("café", "日本語");
		var cafe = commands.Single(c => c.GetProperty("name").GetString() == "café");
		cafe.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()).Should().Equal("kafé");
	}

	[Test]
	public void The_usage_of_a_default_handler_is_what_a_user_types()
	{
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(CliHostRunner.Run("__schema")));
		var ns = doc.RootElement.GetProperty("namespaces").EnumerateArray().Single(n => n.GetProperty("segment").GetString() == "storage");
		ns.GetProperty("defaultCommand").GetProperty("usage").GetString().Should().Be(CliHostPaths.CliHostAssemblyName + " storage");
	}

	[Test]
	public void Schema_stdout_is_json_with_expected_shape()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		var stdout = CliHostRunner.StdoutText(result);
		stdout.Should().NotBeNullOrWhiteSpace();

		using var doc = JsonDocument.Parse(stdout);
		var root = doc.RootElement;
		root.GetProperty("schemaVersion").GetInt32().Should().Be(1);
		root.GetProperty("name").GetString().Should().NotBeNullOrWhiteSpace();
		// UseSchemaVersion("9.9.9-test") is called in CliRegistrationModule — the schema must reflect the override.
		root.GetProperty("version").GetString().Should().Be("9.9.9-test");
		// description is optional per the meta-schema; absent when null rather than present as null
		root.TryGetProperty("description", out var descProp);
		if (descProp.ValueKind != JsonValueKind.Undefined)
			descProp.ValueKind.Should().NotBe(JsonValueKind.Null);
		root
			.GetProperty("reservedMetaCommands")
			.EnumerateArray()
			.Select(e => e.GetString())
			.Should()
			.Contain(new[] { "__complete", "__completion", "__schema", "__powershell-module" });
		root.GetProperty("globalOptions").ValueKind.Should().Be(JsonValueKind.Array);
		// rootDefault is optional; absent when the app has no MapRoot default handler
		root.TryGetProperty("rootDefault", out var rootDefaultProp);
		if (rootDefaultProp.ValueKind != JsonValueKind.Undefined)
			rootDefaultProp.ValueKind.Should().Be(JsonValueKind.Object);
		root.GetProperty("commands").ValueKind.Should().Be(JsonValueKind.Array);
		root.GetProperty("namespaces").ValueKind.Should().Be(JsonValueKind.Array);
	}

	[Test]
	public void Schema_uses_json_schema_type_primitives_not_csharp_names()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		// validate-range has an int? port parameter → type should be "integer"
		var validateRange = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "validate-range");
		var portParam = validateRange.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "port");
		portParam.GetProperty("type").GetString().Should().Be("integer");
	}

	[Test]
	public void Schema_validate_range_command_has_range_constraint_on_port()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");
		var validateRange = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "validate-range");
		validateRange.ValueKind.Should().Be(JsonValueKind.Object);

		var portParam = validateRange.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "port");
		portParam.ValueKind.Should().Be(JsonValueKind.Object);

		portParam.GetProperty("validations").ValueKind.Should().Be(JsonValueKind.Array);
		var constraint = portParam.GetProperty("validations").EnumerateArray().First();
		constraint.GetProperty("kind").GetString().Should().Be("range");
		constraint.GetProperty("min").GetString().Should().Be("1");
		constraint.GetProperty("max").GetString().Should().Be("65535");
	}

	[Test]
	public void Schema_validate_allowed_command_has_allowed_constraint_with_values()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");
		var validateAllowed = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "validate-allowed");
		validateAllowed.ValueKind.Should().Be(JsonValueKind.Object);

		var envParam = validateAllowed.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "env");
		envParam.ValueKind.Should().Be(JsonValueKind.Object);

		var constraint = envParam.GetProperty("validations").EnumerateArray().First();
		constraint.GetProperty("kind").GetString().Should().Be("allowed");
		constraint.GetProperty("values").EnumerateArray().Select(v => v.GetString()).Should().Equal("dev", "staging", "prod");
	}

	[Test]
	public void Schema_allowed_and_denied_values_are_what_a_user_types()
	{
		ConstraintValues("quote", "allowed").Should().Equal("plain", "say \"hi\"", @"C:\temp\", "it's");
		ConstraintValues("other", "denied").Should().Equal("\"quoted\"");
		ConstraintValues("tone", "allowed").Should().Equal("fire-red", "green");

		static string?[] ConstraintValues(string parameter, string kind)
		{
			var constraint = SchemaParameter("schema-quoted-values", parameter).GetProperty("validations").EnumerateArray().Single();
			constraint.GetProperty("kind").GetString().Should().Be(kind);
			return constraint.GetProperty("values").EnumerateArray().Select(v => v.GetString()).ToArray();
		}
	}

	[Test]
	public void Schema_command_with_aliases_exposes_aliases_array()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		// renamed-cmd has [CommandName("renamed-cmd", "rc")]
		var renamedCmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "renamed-cmd");
		renamedCmd.ValueKind.Should().Be(JsonValueKind.Object);
		renamedCmd.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()).Should().BeEquivalentTo(new[] { "rc" });
	}

	[Test]
	public void Schema_command_without_aliases_omits_aliases_field()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		var helloCmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "hello");
		helloCmd.ValueKind.Should().Be(JsonValueKind.Object);
		helloCmd.TryGetProperty("aliases", out _).Should().BeFalse();
	}

	[Test]
	public void Schema_hidden_command_has_hidden_true()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		var hiddenCmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "hidden-cmd");
		hiddenCmd.ValueKind.Should().Be(JsonValueKind.Object);
		hiddenCmd.GetProperty("hidden").GetBoolean().Should().BeTrue();

		var visibleCmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "visible-cmd");
		visibleCmd.ValueKind.Should().Be(JsonValueKind.Object);
		visibleCmd.TryGetProperty("hidden", out _).Should().BeFalse();
	}

	[Test]
	public void Schema_hidden_parameter_has_hidden_true()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		var cmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-hidden-param");
		cmd.ValueKind.Should().Be(JsonValueKind.Object);

		var internalIdParam = cmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "internal-id");
		internalIdParam.ValueKind.Should().Be(JsonValueKind.Object);
		internalIdParam.GetProperty("hidden").GetBoolean().Should().BeTrue();

		var nameParam = cmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "name");
		nameParam.ValueKind.Should().Be(JsonValueKind.Object);
		nameParam.TryGetProperty("hidden", out _).Should().BeFalse();
	}

	[Test]
	public void Schema_hidden_namespace_appears_in_schema_without_hidden_flag()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var namespaces = doc.RootElement.GetProperty("namespaces");

		// [Hidden] default: Help=true, Schema=false — namespace appears in schema, no hidden:true marker
		var hiddenNs = namespaces.EnumerateArray().FirstOrDefault(n => n.GetProperty("segment").GetString() == "schema-hidden-ns");
		hiddenNs.ValueKind.Should().Be(JsonValueKind.Object);
		hiddenNs.TryGetProperty("hidden", out _).Should().BeFalse();
	}

	[Test]
	public void Schema_default_value_is_emitted_for_parameters_with_defaults()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		var cmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-default-value");
		cmd.ValueKind.Should().Be(JsonValueKind.Object);

		var levelParam = cmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "level");
		levelParam.ValueKind.Should().Be(JsonValueKind.Object);
		levelParam.GetProperty("defaultValue").GetString().Should().Be("3");
	}

	[Test]
	public void Schema_repeatable_collection_has_repeatable_true()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		// "tags" command has List<string> tags = repeated flag
		var tagsCmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "tags");
		tagsCmd.ValueKind.Should().Be(JsonValueKind.Object);

		var tagsParam = tagsCmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "tags");
		tagsParam.ValueKind.Should().Be(JsonValueKind.Object);
		tagsParam.GetProperty("repeatable").GetBoolean().Should().BeTrue();
		tagsParam.GetProperty("type").GetString().Should().Be("array");
		tagsParam.GetProperty("elementType").GetString().Should().Be("string");
	}

	[Test]
	public void Schema_separator_collection_has_separator_field()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		var cmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-separator-list");
		cmd.ValueKind.Should().Be(JsonValueKind.Object);

		var idsParam = cmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "ids");
		idsParam.ValueKind.Should().Be(JsonValueKind.Object);
		idsParam.GetProperty("separator").GetString().Should().Be(",");
		idsParam.GetProperty("type").GetString().Should().Be("array");
		idsParam.GetProperty("elementType").GetString().Should().Be("integer");
		idsParam.TryGetProperty("repeatable", out _).Should().BeFalse();
	}

	[Test]
	public void Schema_enum_parameter_has_type_enum_and_enum_values()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var commands = doc.RootElement.GetProperty("commands");

		// "enum-cmd" has an enum parameter
		var enumCmd = commands.EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "enum-cmd");
		enumCmd.ValueKind.Should().Be(JsonValueKind.Object);

		var enumParam = enumCmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("type").GetString() == "enum");
		enumParam.ValueKind.Should().Be(JsonValueKind.Object);
		enumParam.GetProperty("enumValues").EnumerateArray().Should().NotBeEmpty();
	}

	[Test]
	[Arguments("enum-cmd", "colour", "flag", "red blue")]
	[Arguments("enum-value-cmd", "palette", "flag", "fire-red ocean-blue green")]
	[Arguments("copy-variadic", "mode", "positional", "red blue")]
	[Arguments(null, "severity", "flag", "trace information warning")]
	[Arguments("as-params-referenced-dto", "source", "flag", "file remote")]
	public void Schema_enum_parameter_lists_cli_values_in_declaration_order(string? command, string parameter, string role, string expected)
	{
		var param = SchemaParameter(command, parameter);
		param.GetProperty("role").GetString().Should().Be(role);
		param.GetProperty("type").GetString().Should().Be("enum");
		param.GetProperty("enumValues").EnumerateArray().Select(v => v.GetString()).Should().Equal(expected.Split(' '));
	}

	[Test]
	public void Schema_enum_default_value_uses_cli_name()
	{
		var param = SchemaParameter(null, "severity");
		param.GetProperty("defaultValue").GetString().Should().Be("information");
		param.GetProperty("required").GetBoolean().Should().BeFalse();
	}

	[Test]
	public void Schema_nullable_cross_assembly_enum_is_optional_without_default()
	{
		var param = SchemaParameter("as-params-referenced-dto", "source");
		param.GetProperty("required").GetBoolean().Should().BeFalse();
		param.TryGetProperty("defaultValue", out _).Should().BeFalse();
	}

	/// <summary>A parameter of a command, or a global option when <paramref name="command"/> is <see langword="null"/>.</summary>
	private static JsonElement SchemaParameter(string? command, string parameter)
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var parameters = command is null
			? doc.RootElement.GetProperty("globalOptions")
			: doc.RootElement.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("name").GetString() == command).GetProperty("parameters");
		return parameters.EnumerateArray().Single(p => p.GetProperty("name").GetString() == parameter).Clone();
	}

	[Test]
	public void Schema_deprecated_command_without_message_emits_deprecated_true()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var cmd = doc.RootElement.GetProperty("commands").EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-deprecated-simple");
		cmd.ValueKind.Should().Be(JsonValueKind.Object);
		cmd.TryGetProperty("deprecated", out var dep).Should().BeTrue();
		// No message/since/removedIn → emits the boolean true per cli-schema oneOf
		dep.ValueKind.Should().Be(JsonValueKind.True);
	}

	[Test]
	public void Schema_deprecated_command_with_message_emits_deprecated_message()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var cmd = doc
			.RootElement
			.GetProperty("commands")
			.EnumerateArray()
			.FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-deprecated-with-message");
		cmd.ValueKind.Should().Be(JsonValueKind.Object);
		cmd.TryGetProperty("deprecated", out var dep).Should().BeTrue();
		dep.GetProperty("message").GetString().Should().Contain("schema-deprecated-replacement");
	}

	[Test]
	public void Schema_deprecated_parameter_emits_deprecated_with_message()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var cmd = doc.RootElement.GetProperty("commands").EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-deprecated-param");
		var oldNameParam = cmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "old-name");
		oldNameParam.TryGetProperty("deprecated", out var dep).Should().BeTrue();
		dep.GetProperty("message").GetString().Should().Contain("--name");
	}

	[Test]
	public void Schema_command_with_intent_emits_intent_object()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var cmd = doc
			.RootElement
			.GetProperty("commands")
			.EnumerateArray()
			.FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-intent-destructive");
		cmd.ValueKind.Should().Be(JsonValueKind.Object);
		var intent = cmd.GetProperty("intent");
		intent.GetProperty("destructive").GetBoolean().Should().BeTrue();
		intent.GetProperty("requiresConfirmation").GetBoolean().Should().BeTrue();
		intent.GetProperty("requiresAuth").GetBoolean().Should().BeTrue();
		intent.GetProperty("scope").GetString().Should().Be("global");
		intent.TryGetProperty("idempotent", out _).Should().BeFalse();
	}

	[Test]
	public void Schema_confirmationSkip_parameter_has_correct_role()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var cmd = doc
			.RootElement
			.GetProperty("commands")
			.EnumerateArray()
			.FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-intent-destructive");
		var yesParam = cmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "yes");
		yesParam.GetProperty("role").GetString().Should().Be("confirmationSkip");
	}

	[Test]
	public void Schema_dryRun_parameter_has_correct_role()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var cmd = doc.RootElement.GetProperty("commands").EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-intent-read");
		var dryRunParam = cmd.GetProperty("parameters").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "dry-run");
		dryRunParam.GetProperty("role").GetString().Should().Be("dryRun");
	}

	[Test]
	public void Schema_command_with_output_formats_emits_output_object()
	{
		var result = CliHostRunner.Run("__schema");
		result.ExitCode.Should().Be(0);
		using var doc = JsonDocument.Parse(CliHostRunner.StdoutText(result));
		var cmd = doc.RootElement.GetProperty("commands").EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == "schema-output-formats");
		cmd.ValueKind.Should().Be(JsonValueKind.Object);
		var output = cmd.GetProperty("output");
		output.GetProperty("formatFlag").GetString().Should().Be("--format");
		var formats = output.GetProperty("formats").EnumerateArray().Select(f => f.GetString()).ToArray();
		formats.Should().BeEquivalentTo(new[] { "json", "table", "csv" });
	}

	[Test]
	public void Version_flag_emits_full_informational_version_not_major_only()
	{
		var result = CliHostRunner.Run("--version");
		result.ExitCode.Should().Be(0);
		var stdout = CliHostRunner.StdoutText(result).Trim();
		stdout.Should().NotBeNullOrWhiteSpace();
		// --version must NOT be truncated to major-only; it should contain at least one dot or plus sign.
		stdout.Should().MatchRegex(@"[\.\+]", "--version output must be the full informational version, not just the major");
	}
}
