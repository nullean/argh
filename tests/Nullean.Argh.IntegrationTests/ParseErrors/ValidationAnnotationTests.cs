using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.ParseErrors;

public class ValidationAnnotationTests
{
	private static readonly Dictionary<string, string> NoColor = new(StringComparer.Ordinal) { ["NO_COLOR"] = "1" };

	// ── [Range] ──────────────────────────────────────────────────────────────

	[Test]
	public void Range_valid_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-range", "--port", "8080");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("port:8080");
	}

	[Test]
	public void Range_too_large_returns_exit_2_with_error()
	{
		var r = CliHostRunner.Run(NoColor, "validate-range", "--port", "99999");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --port: value must be between 1 and 65535.");
	}

	[Test]
	public void Range_zero_returns_exit_2_with_error()
	{
		var r = CliHostRunner.Run(NoColor, "validate-range", "--port", "0");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --port: value must be between 1 and 65535.");
	}

	[Test]
	public void Range_error_includes_run_hint()
	{
		var r = CliHostRunner.Run(NoColor, "validate-range", "--port", "0");
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("--help' for usage.");
	}

	[Test]
	public void Range_help_shows_constraint_inline()
	{
		var r = CliHostRunner.Run(NoColor, "validate-range", "--help");
		r.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		text.Should().Contain("[range: 1-65535]");
	}

	// ── [StringLength] ───────────────────────────────────────────────────────

	[Test]
	public void StringLength_valid_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-length", "--name", "hi");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("name:hi");
	}

	[Test]
	public void StringLength_too_short_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-length", "--name", "x");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --name: value must be between 2 and 100 characters.");
	}

	[Test]
	public void StringLength_help_shows_constraint()
	{
		var r = CliHostRunner.Run(NoColor, "validate-length", "--help");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("[length: 2-100]");
	}

	// ── [RegularExpression] ──────────────────────────────────────────────────

	[Test]
	public void Regex_valid_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-regex", "--slug", "hello-world");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("slug:hello-world");
	}

	[Test]
	public void Regex_invalid_value_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-regex", "--slug", "Hello World!");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --slug: value does not match required pattern");
	}

	[Test]
	public void Regex_help_shows_pattern()
	{
		var r = CliHostRunner.Run(NoColor, "validate-regex", "--help");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("[pattern:");
	}

	// ── [AllowedValues] ──────────────────────────────────────────────────────

	[Test]
	public void AllowedValues_valid_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-allowed", "--env", "dev");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("env:dev");
	}

	[Test]
	public void AllowedValues_disallowed_value_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-allowed", "--env", "production");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --env: value must be one of: dev, staging, prod.");
	}

	[Test]
	public void AllowedValues_help_shows_allowed_values()
	{
		var r = CliHostRunner.Run(NoColor, "validate-allowed", "--help");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("[allowed: dev|staging|prod]");
	}

	[Test]
	[Arguments("say \"hi\"")]
	[Arguments(@"C:\temp\")]
	[Arguments("it's")]
	public void AllowedValues_value_with_quotes_or_backslashes_succeeds(string value)
	{
		var r = CliHostRunner.Run(NoColor, "schema-quoted-values", "--quote", value);
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain($"quote:{value}");
	}

	[Test]
	[Arguments("--quote", "nope", @"Error: --quote: value must be one of: plain, say ""hi"", C:\temp\, it's.")]
	[Arguments("--other", "\"quoted\"", @"Error: --other: value must not be: ""quoted"".")]
	[Arguments("--tone", "ocean-blue", "Error: --tone: value must be one of: fire-red, green.")]
	public void AllowedValues_and_DeniedValues_errors_list_values_as_typed(string flag, string value, string expected)
	{
		string[] valid = flag == "--quote" ? [] : ["--quote", "plain"];
		var r = CliHostRunner.Run(NoColor, ["schema-quoted-values", .. valid, flag, value]);
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain(expected);
	}

	[Test]
	public void AllowedValues_and_DeniedValues_help_shows_values_as_typed()
	{
		var r = CliHostRunner.Run(NoColor, "schema-quoted-values", "--help");
		r.ExitCode.Should().Be(0);
		var help = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		help.Should().Contain(@"[allowed: plain|say ""hi""|C:\temp\|it's]");
		help.Should().Contain(@"[denied: ""quoted""]");
		help.Should().Contain("[allowed: fire-red|green]");
	}

	// ── [EmailAddress] ───────────────────────────────────────────────────────

	[Test]
	public void Email_valid_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-email", "--address", "user@example.com");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("email:user@example.com");
	}

	[Test]
	public void Email_invalid_value_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-email", "--address", "notanemail");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --address: value is not a valid email address.");
	}

	[Test]
	public void Email_help_shows_email_constraint()
	{
		var r = CliHostRunner.Run(NoColor, "validate-email", "--help");
		r.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		text.Should().Contain("[email]");
		text.Should().Contain("--address <email>");
	}

	[Test]
	public void Nullable_optional_string_email_uses_same_email_placeholder_as_required()
	{
		var r = CliHostRunner.Run(NoColor, "validate-email-opt", "--help");
		r.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		text.Should().Contain("--mailbox <email>");
	}

	// ── [UriScheme] ──────────────────────────────────────────────────────────

	[Test]
	public void UriScheme_https_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-uri-scheme", "--endpoint", "https://example.com");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("scheme:https");
	}

	[Test]
	public void UriScheme_http_rejected_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-uri-scheme", "--endpoint", "http://example.com");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --endpoint: URI scheme must be one of: https.");
	}

	[Test]
	public void UriScheme_relative_uri_returns_exit_2_with_clean_error()
	{
		var r = CliHostRunner.Run(NoColor, "validate-uri-scheme", "--endpoint", "not-an-url");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --endpoint: URI scheme must be one of: https.");
	}

	[Test]
	public void UriScheme_help_shows_schemes_constraint()
	{
		var r = CliHostRunner.Run(NoColor, "validate-uri-scheme", "--help");
		r.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		text.Should().Contain("[schemes: https]");
		text.Should().Contain("--endpoint <url>");
	}

	[Test]
	public void Nullable_optional_uri_https_uses_same_url_placeholder_as_required()
	{
		var r = CliHostRunner.Run(NoColor, "validate-uri-scheme-opt", "--help");
		r.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		text.Should().Contain("--endpoint <url>");
	}

	// ── [Range] on non-nullable value type with default ─────────────────────

	[Test]
	public void NonNullableRange_default_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-non-nullable-range");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("page-per:20");
	}

	[Test]
	public void NonNullableRange_valid_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-non-nullable-range", "--page-per", "50");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("page-per:50");
	}

	[Test]
	public void NonNullableRange_negative_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-non-nullable-range", "--page-per", "-1");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --page-per: value must be between 0 and");
	}

	// ── [AsParameters] + [Range] ─────────────────────────────────────────────

	[Test]
	public void Dto_range_valid_value_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-dto", "--count", "50");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("dto:50");
	}

	[Test]
	public void Dto_range_out_of_range_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-dto", "--count", "150");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --count: value must be between 1 and 100.");
	}

	// ── filesystem path validations (FileInfo / DirectoryInfo) ─────────────

	[Test]
	public void ExistingFile_existing_temp_file_succeeds()
	{
		var tmp = Path.GetTempFileName();
		try
		{
			var r = CliHostRunner.Run(NoColor, "validate-existing-file", "--file", tmp);
			r.ExitCode.Should().Be(0);
			ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain($"file:{Path.GetFullPath(tmp)}");
		}
		finally
		{
			try
			{
				File.Delete(tmp);
			}
			catch { /* ignore */ }
		}
	}

	[Test]
	public void ExistingFile_missing_returns_exit_2()
	{
		var path = Path.Combine(Path.GetTempPath(), "argh-missing-existing-" + Guid.NewGuid());
		File.Exists(path).Should().BeFalse();
		var r = CliHostRunner.Run(NoColor, "validate-existing-file", "--file", path);
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --file: file does not exist.");
	}

	[Test]
	public void NonExistingFile_unused_path_succeeds()
	{
		var path = Path.Combine(Path.GetTempPath(), "argh-new-file-" + Guid.NewGuid());
		File.Exists(path).Should().BeFalse();
		try
		{
			var r = CliHostRunner.Run(NoColor, "validate-non-existing-file", "--path", path);
			r.ExitCode.Should().Be(0);
			ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain($"path:{Path.GetFullPath(path)}");
		}
		finally
		{
			if (File.Exists(path))
				File.Delete(path);
		}
	}

	[Test]
	public void NonExistingFile_conflict_with_existing_returns_exit_2()
	{
		var tmp = Path.GetTempFileName();
		try
		{
			var r = CliHostRunner.Run(NoColor, "validate-non-existing-file", "--path", tmp);
			r.ExitCode.Should().Be(2);
			ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("path already exists or is occupied by a directory.");
		}
		finally
		{
			try
			{
				File.Delete(tmp);
			}
			catch { }
		}
	}

	[Test]
	public void ExistingDirectory_temp_directory_succeeds()
	{
		var dir = Path.Combine(Path.GetTempPath(), "argh-extdir-" + Guid.NewGuid());
		Directory.CreateDirectory(dir);
		try
		{
			var r = CliHostRunner.Run(NoColor, "validate-existing-directory", "--dir", dir);
			r.ExitCode.Should().Be(0);
			ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain($"dir:{Path.GetFullPath(dir)}");
		}
		finally
		{
			try
			{
				Directory.Delete(dir);
			}
			catch { }
		}
	}

	[Test]
	public void ExistingDirectory_missing_returns_exit_2()
	{
		var path = Path.Combine(Path.GetTempPath(), "argh-missing-dir-" + Guid.NewGuid());
		Directory.Exists(path).Should().BeFalse();
		var r = CliHostRunner.Run(NoColor, "validate-existing-directory", "--dir", path);
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("Error: --dir: directory does not exist.");
	}

	[Test]
	public void ExistingDirectory_optional_omitted_does_not_run_existence_validation()
	{
		var r = CliHostRunner.Run(NoColor, "validate-existing-directory-opt");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("dir:(null)");
	}

	[Test]
	public void NonExistingFile_optional_omitted_does_not_validate()
	{
		var r = CliHostRunner.Run(NoColor, "validate-non-existing-file-opt");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("path:(null)");
	}

	[Test]
	public void NoSymlinkFile_optional_omitted_does_not_validate()
	{
		var r = CliHostRunner.Run(NoColor, "validate-no-symlink-file-opt");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("file:(null)");
	}

	[Test]
	public void ExpandHomeFile_tilde_under_profile_succeeds()
	{
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		var leaf = "argh-expand-" + Guid.NewGuid().ToString("N");
		var abs = Path.Combine(home, leaf);
		File.WriteAllText(abs, "");
		try
		{
			var prefix = OperatingSystem.IsWindows() ? $"~{Path.DirectorySeparatorChar}" : "~/";
			var r = CliHostRunner.Run(NoColor, "validate-expand-home-file", "--file", prefix + leaf);
			r.ExitCode.Should().Be(0);
			ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain($"file:{Path.GetFullPath(abs)}");
		}
		finally
		{
			try
			{
				File.Delete(abs);
			}
			catch { }
		}
	}

	[Test]
	public void NoSymlinkFile_regular_temp_file_succeeds()
	{
		var tmp = Path.GetTempFileName();
		try
		{
			var r = CliHostRunner.Run(NoColor, "validate-no-symlink-file", "--file", tmp);
			r.ExitCode.Should().Be(0);
			ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("file:");
		}
		finally
		{
			try
			{
				File.Delete(tmp);
			}
			catch { }
		}
	}

	[Test]
	public void NoSymlinkFile_symbolic_link_returns_exit_2()
	{
		var dir = Path.Combine(Path.GetTempPath(), "argh-symlink-" + Guid.NewGuid());
		Directory.CreateDirectory(dir);
		var target = Path.Combine(dir, "target.bin");
		var link = Path.Combine(dir, "link.bin");
		File.WriteAllText(target, "x");
		try
		{
			try
			{
				File.CreateSymbolicLink(link, target);
			}
			catch (IOException ex)
			{
				Console.WriteLine("skip symlink test: " + ex.Message);
				return;
			}

			var r = CliHostRunner.Run(NoColor, "validate-no-symlink-file", "--file", link);
			r.ExitCode.Should().Be(2);
			ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("must not be a symbolic link or reparse point.");
		}
		finally
		{
			try
			{
				Directory.Delete(dir, recursive: true);
			}
			catch { }
		}
	}

	[Test]
	public void ExistingFile_help_lists_existence_annotation()
	{
		var r = CliHostRunner.Run(NoColor, "validate-existing-file", "--help");
		r.ExitCode.Should().Be(0);
		var text = ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));
		text.Should().Contain("[existing]");
	}

	// ── filesystem path validations on collections (List<>/array of FileInfo/DirectoryInfo) ─

	[Test]
	public void ExistingFiles_all_present_succeeds()
	{
		var a = Path.GetTempFileName();
		var b = Path.GetTempFileName();
		try
		{
			var r = CliHostRunner.Run(NoColor, "validate-existing-files", "--files", a, "--files", b);
			r.ExitCode.Should().Be(0);
			ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("files:");
		}
		finally
		{
			try
			{
				File.Delete(a);
			}
			catch { }
			try
			{
				File.Delete(b);
			}
			catch { }
		}
	}

	[Test]
	public void ExistingFiles_multiple_missing_reports_every_failure_not_just_first()
	{
		var missing1 = Path.Combine(Path.GetTempPath(), "argh-missing-1-" + Guid.NewGuid());
		var missing2 = Path.Combine(Path.GetTempPath(), "argh-missing-2-" + Guid.NewGuid());
		var r = CliHostRunner.Run(NoColor, "validate-existing-files", "--files", missing1, "--files", missing2);
		r.ExitCode.Should().Be(2);
		var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
		stderr.Should().Contain(missing1).And.Contain(missing2);
		stderr.Should().Contain("file does not exist.");
	}

	[Test]
	public void ExistingDirectories_missing_one_of_two_reports_only_the_missing_one()
	{
		var okDir = Path.Combine(Path.GetTempPath(), "argh-okdir-" + Guid.NewGuid());
		Directory.CreateDirectory(okDir);
		var missingDir = Path.Combine(Path.GetTempPath(), "argh-missingdir-" + Guid.NewGuid());
		try
		{
			var r = CliHostRunner.Run(NoColor, "validate-existing-directories", "--dirs", okDir, "--dirs", missingDir);
			r.ExitCode.Should().Be(2);
			var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
			stderr.Should().Contain(missingDir);
			stderr.Should().NotContain($"{okDir}: directory does not exist");
		}
		finally
		{
			try
			{
				Directory.Delete(okDir);
			}
			catch { }
		}
	}

	[Test]
	public void FileExtensionsCollection_all_matching_extension_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "validate-file-extensions-collection", "--files", "a.txt", "--files", "b.json");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("files:a.txt,b.json");
	}

	[Test]
	public void FileExtensionsCollection_wrong_extension_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "validate-file-extensions-collection", "--files", "a.txt", "--files", "b.png");
		r.ExitCode.Should().Be(2);
		var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
		stderr.Should().Contain("b.png").And.Contain("extension must be one of: txt, json.");
	}

	[Test]
	public void ExistingFileExtensionsCollection_reports_both_missing_and_wrong_extension_failures_together()
	{
		var okFile = Path.GetTempFileName();
		try
		{
			var missing = Path.Combine(Path.GetTempPath(), "argh-missing-ext-" + Guid.NewGuid()) + ".png";
			var r = CliHostRunner.Run(NoColor, "validate-existing-file-extensions-collection", "--files", okFile, "--files", missing);
			r.ExitCode.Should().Be(2);
			var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
			stderr.Should().Contain($"{missing}: file does not exist.");
			stderr.Should().Contain($"{missing}: extension must be one of: txt.");
		}
		finally
		{
			try
			{
				File.Delete(okFile);
			}
			catch { }
		}
	}

	[Test]
	public void ExistingFiles_help_lists_existing_annotation_for_collection()
	{
		var r = CliHostRunner.Run(NoColor, "validate-existing-files", "--help");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("[existing]");
	}

	// ── Variadic positional collections of FileInfo ──────────────────────────

	[Test]
	public void VariadicFileCollection_existing_zip_files_succeeds()
	{
		var a = Path.Combine(Path.GetTempPath(), "argh-var-" + Guid.NewGuid() + ".zip");
		var b = Path.Combine(Path.GetTempPath(), "argh-var-" + Guid.NewGuid() + ".zip");
		File.WriteAllText(a, "");
		File.WriteAllText(b, "");
		try
		{
			var r = CliHostRunner.Run(NoColor, "archive-files-variadic", a, b);
			r.ExitCode.Should().Be(0);
			ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("files:");
		}
		finally
		{
			try
			{
				File.Delete(a);
			}
			catch { }
			try
			{
				File.Delete(b);
			}
			catch { }
		}
	}

	[Test]
	public void VariadicFileCollection_reports_missing_and_wrong_extension_together()
	{
		var wrongExt = Path.Combine(Path.GetTempPath(), "argh-var-" + Guid.NewGuid() + ".txt");
		File.WriteAllText(wrongExt, "");
		var missing = Path.Combine(Path.GetTempPath(), "argh-var-missing-" + Guid.NewGuid() + ".zip");
		try
		{
			var r = CliHostRunner.Run(NoColor, "archive-files-variadic", wrongExt, missing);
			r.ExitCode.Should().Be(2);
			var stderr = ConsoleOutput.Normalize(CliHostRunner.StderrText(r));
			stderr.Should().Contain($"{wrongExt}: extension must be one of: zip.");
			stderr.Should().Contain($"{missing}: file does not exist.");
		}
		finally
		{
			try
			{
				File.Delete(wrongExt);
			}
			catch { }
		}
	}

	// ── Variadic positionals ──────────────────────────────────────────────────

	[Test]
	public void Variadic_params_collects_remaining_positionals()
	{
		var r = CliHostRunner.Run(NoColor, "copy-variadic", "red", "a.txt", "b.txt", "c.txt");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("mode:Red files:a.txt,b.txt,c.txt");
	}

	[Test]
	public void Variadic_params_empty_when_no_trailing_args()
	{
		var r = CliHostRunner.Run(NoColor, "copy-variadic", "blue");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("mode:Blue files:");
	}

	[Test]
	public void Variadic_with_flags_interleaved_between_positionals()
	{
		var r = CliHostRunner.Run(NoColor, "mixed-variadic", "first-val", "--verbose", "tag1", "tag2");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("first:first-val verbose:True tags:tag1,tag2");
	}

	[Test]
	public void Variadic_with_flags_after_variadic_tokens()
	{
		var r = CliHostRunner.Run(NoColor, "mixed-variadic", "first-val", "tag1", "tag2", "--verbose");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("first:first-val verbose:True tags:tag1,tag2");
	}

	[Test]
	public void Variadic_compile_variadic_array_without_params_keyword()
	{
		var r = CliHostRunner.Run(NoColor, "compile-variadic", "main.cs", "util.cs", "--verbose");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("sources:main.cs,util.cs verbose:True");
	}

	[Test]
	public void Variadic_compile_variadic_empty_array_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "compile-variadic");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("sources: verbose:False");
	}

	[Test]
	public void Variadic_min_count_constraint_too_few_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "archive-variadic", "only-one.txt");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("must have at least 2 items.");
	}

	[Test]
	public void Variadic_max_count_constraint_too_many_returns_exit_2()
	{
		var r = CliHostRunner.Run(NoColor, "archive-variadic", "f1", "f2", "f3", "f4", "f5", "f6", "f7", "f8", "f9", "f10", "f11");
		r.ExitCode.Should().Be(2);
		ConsoleOutput.Normalize(CliHostRunner.StderrText(r)).Should().Contain("must have at most 10 items.");
	}

	[Test]
	public void Variadic_count_within_constraints_succeeds()
	{
		var r = CliHostRunner.Run(NoColor, "archive-variadic", "a.zip", "b.zip", "c.zip");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("files:a.zip,b.zip,c.zip");
	}

	[Test]
	public void Variadic_help_shows_ellipsis_notation()
	{
		var r = CliHostRunner.Run(NoColor, "copy-variadic", "--help");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("<files...>");
	}

	// ── Explicit long option name override ───────────────────────────────────

	[Test]
	public void LongNameOverride_primary_name_is_explicit_flag()
	{
		var r = CliHostRunner.Run(NoColor, "long-name-override", "--tag", "foo", "--tag", "bar");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("tags:foo,bar");
	}

	[Test]
	public void LongNameOverride_derived_name_is_not_recognized()
	{
		var r = CliHostRunner.Run(NoColor, "long-name-override", "--tags", "foo");
		r.ExitCode.Should().Be(2);
	}

	[Test]
	public void LongNameOverride_short_opt_works()
	{
		var r = CliHostRunner.Run(NoColor, "long-name-override", "-t", "foo");
		r.ExitCode.Should().Be(0);
		ConsoleOutput.Normalize(CliHostRunner.StdoutText(r)).Should().Contain("tags:foo");
	}
}
