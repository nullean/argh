using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Help;

public class RootAndNamespaceHelpTests
{
	private static string TrimLines(string s) => string.Join("\n", s.Split('\n').Select(l => l.TrimEnd()));

	[Test]
	public void RootHelp_does_not_list_nested_blob_command()
	{
		var result = CliHostRunner.Run(new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, "--help");
		result.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(result));
		var expected = ($"""
			Usage: {CliHostPaths.CliHostAssemblyName} <namespace|command> [options]

			 (default command)
			   Integration-test default when no sub-command is given at the app root.
			   Root default remarks for help layout tests.

			Global options:
			  -h, --help           Show help.
			  --version            Show version.
			  -v, --verbose
			  --severity <enum>    Enum default for global-flag parsing regression. [default: information]
			                       One of: <trace|information|warning>
			  -m, --mode <string>  Test-only global mode label (non-bool global short-option coverage). [default: ]

			Namespaces:
			  alias-followed  Root alias followed by additional mapped command classes.
			  alias-scope     Root-alias integration test namespace.
			  billing         Billing commands
			  bind            Binding type coverage
			  culture         Values that parse with the parser options.
			  env-ns          Env binding namespace options tests.
			  glob            Glob binding tests.
			  numbers         Numeric defaults and limits.
			  parsable        Types that bind through IParsable.
			  scalars-ns      Special scalar types as namespace options.
			  storage         Commands under storage. Nested BlobCommands must be registered
			                  explicitly via MapNamespace<BlobCommands>.
			  support         Support commands
			  unicode         Commands with non-ASCII names.
			  xml-docs        Commands whose docs use every tag, over two lines.

			Commands:
			  archive-files-variadic                        Variadic positional FileInfo
			                                                array with [Existing] +
			                                                [FileExtensions]; reports every
			                                                failing item.
			  archive-variadic                              Archive files with count
			                                                constraints.
			  as-params-collection-syntax
			  as-params-optional-collection-syntax
			  as-params-referenced-dto
			  as-params-scalars
			  as-params-tag-set
			  as-params-with-ct
			  brace-doc                                     Regression: braces in XML docs
			                                                must not become C# interpolation
			                                                in generated help.
			  build                                         Integration-test default when no
			                                                sub-command is given at the app
			                                                root.
			  color-set
			  compile-variadic                              Compile sources: variadic
			                                                positional with a flag after.
			  copy-variadic                                 Copy files using a variadic
			                                                positional with an enum arg
			                                                before it.
			  count-cmd
			  cross-assembly-echo
			  deploy
			  dir-cmd
			  doc-lambda                                    Documented handler for
			                                                lambda-style Map (XML appears in
			                                                help).
			  dry-run-cmd
			  enum-cmd                                      Enum and short options.
			  enum-value-cmd                                Enum with custom CLI value
			                                                strings via EnumValueAttribute.
			  env-bool                                      Echo a boolean flag that
			                                                supports env var fallback.
			  env-cmd                                       Echo a token from either the
			                                                flag or an env var fallback.
			  env-global                                    Echo global option api-url which
			                                                is env-bound to TEST_API_URL.
			  env-required                                  Echo a required value that can
			                                                come from an env var.
			  exit-code-cmd
			  exit-code-lambda
			  experimental-api                              Uses an experimental enum member
			                                                through the generated code.
			  ext-ns-as-params-echo                         Echo verbose and tag from an
			                                                [AsParameters] DTO in an
			                                                unrelated external namespace.
			  file-cmd
			  fsi-any                                       Any path, bound to a FileInfo or
			                                                DirectoryInfo.
			  fsi-existing                                  An existing file or directory.
			  fsi-non-existing                              A path that does not exist yet.
			  fsi-optional                                  Optional path.
			  fsi-variadic                                  Variadic mixed files and
			                                                directories.
			  hello                                         Greet someone by name.
			  lambda-cmd
			  local-names                                   Parameters named like generated
			                                                locals, and two of each parse
			                                                kind in one method.
			  local-names-dto                               Two members of one DTO that use
			                                                the same custom parser.
			  local-names-temps                             Parameters named like another
			                                                parameter plus a parse
			                                                temporary's name.
			  long-name-override                            Long name override: param is
			                                                named 'tags' but flag is --tag.
			  mixed-variadic                                Mixed: scalar positional then
			                                                flags then variadic positional
			                                                (C# params must be last).
			  multi-enum-as-params
			  nin-hello                                     Greet by name without a
			                                                global-options handler parameter
			                                                (-m still parses).
			  non-ascii-docs                                XML docs with non-ASCII text in
			                                                the remarks and parameters.
			  nullable-numeric-as-params
			  opt-tag-set
			  optional-uri-as-params
			  other
			  param-comment-record
			  ping
			  point-as-params-cmd
			  point-cmd
			  prop-doc-as-params
			  rc                                            Shortcut for 'renamed-cmd'.
			  renamed-cmd
			  schema-default-value                          Schema test: command with a
			                                                default value on --level.
			  schema-deprecated-param                       A command with a deprecated
			                                                parameter via [AsParameters].
			  schema-deprecated-simple                      A command that is deprecated
			                                                without a message.
			  schema-deprecated-with-message                A command that is deprecated
			                                                with a migration message.
			  schema-hidden-param                           Schema test: command with a
			                                                hidden parameter.
			  schema-intent-destructive                     Deletes all resources
			                                                permanently.
			  schema-intent-read                            Lists resources safely.
			  schema-output-formats                         Reports status in multiple
			                                                formats.
			  schema-quoted-values                          Schema test: allowed and denied
			                                                values containing quotes, a
			                                                backslash and an apostrophe.
			  schema-separator-list                         Schema test: command with a
			                                                separator-based collection on
			                                                --ids.
			  severity-cmd
			  tag-set
			  tag-set-parser
			  tag-set-parser-opt
			  tags
			  temporal-cmd
			  time-only-cmd
			  union-format-arg                              Output in a specific format
			                                                (argument mode: <format-case>
			                                                [--pretty] ...).
			  union-format-flag                             Output in a specific format
			                                                (flag mode: --format <case>).
			  union-shape                                   Draw a shape (union case
			                                                properties of enum, float,
			                                                decimal and default-true bool
			                                                types).
			  union-target                                  Publish to a target (union case
			                                                properties without a default).
			  union-target-arg                              Publish to a target (argument
			                                                mode).
			  uri-cmd
			  validate-allowed                              Validate allowed values on
			                                                --env.
			  validate-dto                                  Validate DTO fields with range
			                                                constraint.
			  validate-email                                Validate email format on
			                                                --address.
			  validate-email-opt                            Optional nullable mailbox
			                                                (email).
			  validate-existing-directories                 Require every directory in a
			                                                repeatable flag collection to
			                                                exist.
			  validate-existing-directory                   Require directory to exist.
			  validate-existing-directory-opt               Optional directory: [Existing]
			                                                skips when omitted.
			  validate-existing-file                        Require path to reference an
			                                                existing file.
			  validate-existing-file-extensions-collection  Combine [Existing] and
			                                                [FileExtensions] on a
			                                                collection: every failing item
			                                                is reported, not just the first.
			  validate-existing-files                       Require every file in a
			                                                repeatable flag collection to
			                                                exist.
			  validate-expand-home-file                     Expand ~ profile prefix before
			                                                binding FileInfo.
			  validate-file-extensions-collection           File extension constraint
			                                                applied per-item to a FileInfo
			                                                collection.
			  validate-length                               Validate string length on
			                                                --name.
			  validate-no-symlink-file                      Existing file that must not be a
			                                                symbolic link.
			  validate-no-symlink-file-opt                  Optional file:
			                                                [RejectSymbolicLinks] skips when
			                                                omitted.
			  validate-non-existing-file                    Require path to reference a
			                                                non-existing file path.
			  validate-non-existing-file-opt                Optional file path:
			                                                [NonExisting] skips when
			                                                omitted.
			  validate-non-nullable-range                   Validate numeric range on
			                                                non-nullable --page-per with
			                                                default.
			  validate-range                                Validate numeric range on
			                                                --port.
			  validate-regex                                Validate regex pattern on
			                                                --slug.
			  validate-timespan-range                       Validate TimeSpan inclusive
			                                                range.
			  validate-uri-scheme                           Validate URI scheme restriction
			                                                on --endpoint.
			  validate-uri-scheme-opt                       Optional nullable HTTPS
			                                                endpoint.
			  visible-cmd                                   A command that is visible.
			""").ReplaceLineEndings("\n").TrimEnd('\r', '\n') + "\n";
		TrimLines(text).Should().Be(TrimLines(expected));
		var fromCommands = text.Substring(text.IndexOf("Commands:", StringComparison.Ordinal));
		fromCommands.Should().NotContain("blob");
	}

	[Test]
	public void StorageHelp_lists_blob_namespace_and_not_flat_hello()
	{
		var result = CliHostRunner.Run(new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, "storage", "--help");
		result.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(result));
		var expected = ($"""
			Usage: {CliHostPaths.CliHostAssemblyName} storage <command> [options]

			 (default command)
			   Integration-test default when only the storage namespace is selected.
			   Namespace default remarks for help layout tests.

			Global options:
			  -h, --help           Show help.
			  -v, --verbose        
			  --severity <enum>    Enum default for global-flag parsing regression. [default: information]
			                       One of: <trace|information|warning>
			  -m, --mode <string>  Test-only global mode label (non-bool global short-option coverage). [default: ]

			'storage' options:
			  --prefix <string>    [default: ]

			Namespaces:
			  storage blob

			Commands:
			  storage list
			""").ReplaceLineEndings("\n").TrimEnd('\r', '\n') + "\n";
		TrimLines(text).Should().Be(TrimLines(expected));
		text.Should().NotContain("hello");
	}

	[Test]
	public void RootHelp_does_not_list_hidden_namespaces()
	{
		var result = CliHostRunner.Run(new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, "--help");
		result.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(result));
		text.Should().NotContain("schema-hidden-ns");
		text.Should().NotContain("schema-hidden-schema-ns");
	}

	[Test]
	public void Hidden_namespace_is_still_callable()
	{
		var result = CliHostRunner.Run("schema-hidden-ns", "internal-cmd");
		result.ExitCode.Should().Be(0);
		CliHostRunner.StdoutText(result).Should().Contain("internal");
	}
}
