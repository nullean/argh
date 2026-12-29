using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;
using ProcNet;

namespace Nullean.Argh.IntegrationTests.ParseErrors;

public class FileSystemInfoBindingTests
{
	private static readonly Dictionary<string, string> NoColor = new(StringComparer.Ordinal) { ["NO_COLOR"] = "1" };

	private static string Out(ProcessCaptureResult r) => ConsoleOutput.Normalize(CliHostRunner.StdoutText(r));

	private static string Err(ProcessCaptureResult r) => ConsoleOutput.Normalize(CliHostRunner.StderrText(r));

	private sealed class TempTree : IDisposable
	{
		public string Dir { get; } = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "argh-fsi-" + Guid.NewGuid())).FullName;
		public string File => Path.Combine(Dir, "a.txt");
		public string Missing => Path.Combine(Dir, "missing");

		public TempTree() => System.IO.File.WriteAllText(File, "x");

		public void Dispose()
		{
			try
			{
				Directory.Delete(Dir, true);
			}
			catch { /* ignore */ }
		}
	}

	[Test]
	public void Existing_directory_binds_to_DirectoryInfo()
	{
		using var t = new TempTree();
		var r = CliHostRunner.Run(NoColor, "fsi-any", "--path", t.Dir);
		r.ExitCode.Should().Be(0);
		Out(r).Should().Contain($"dir:{t.Dir}");
	}

	[Test]
	public void Existing_file_binds_to_FileInfo()
	{
		using var t = new TempTree();
		var r = CliHostRunner.Run(NoColor, "fsi-any", "--path", t.File);
		r.ExitCode.Should().Be(0);
		Out(r).Should().Contain($"file:{t.File}");
	}

	[Test]
	public void Missing_path_binds_to_FileInfo_unless_it_ends_with_a_separator()
	{
		using var t = new TempTree();
		Out(CliHostRunner.Run(NoColor, "fsi-any", "--path", t.Missing)).Should().Contain($"file:{t.Missing}");
		Out(CliHostRunner.Run(NoColor, "fsi-any", "--path", t.Missing + Path.DirectorySeparatorChar)).Should().Contain("dir:");
	}

	[Test]
	public void Existing_accepts_file_and_directory_and_rejects_missing()
	{
		using var t = new TempTree();
		CliHostRunner.Run(NoColor, "fsi-existing", "--path", t.File).ExitCode.Should().Be(0);
		CliHostRunner.Run(NoColor, "fsi-existing", "--path", t.Dir).ExitCode.Should().Be(0);
		var r = CliHostRunner.Run(NoColor, "fsi-existing", "--path", t.Missing);
		r.ExitCode.Should().Be(2);
		Err(r).Should().Contain("Error: --path: path does not exist.");
	}

	[Test]
	public void NonExisting_rejects_file_and_directory()
	{
		using var t = new TempTree();
		CliHostRunner.Run(NoColor, "fsi-non-existing", "--path", t.Missing).ExitCode.Should().Be(0);
		CliHostRunner.Run(NoColor, "fsi-non-existing", "--path", t.File).ExitCode.Should().Be(2);
		CliHostRunner.Run(NoColor, "fsi-non-existing", "--path", t.Dir).ExitCode.Should().Be(2);
	}

	[Test]
	public void Optional_is_null_when_omitted()
	{
		using var t = new TempTree();
		Out(CliHostRunner.Run(NoColor, "fsi-optional")).Should().Contain("none");
		Out(CliHostRunner.Run(NoColor, "fsi-optional", "--path", t.Dir)).Should().Contain($"dir:{t.Dir}");
	}

	[Test]
	public void Variadic_binds_each_element_by_kind_and_reports_every_missing_item()
	{
		using var t = new TempTree();
		var ok = CliHostRunner.Run(NoColor, "fsi-variadic", t.File, t.Dir);
		ok.ExitCode.Should().Be(0);
		Out(ok).Should().Contain($"file:{t.File}|dir:{t.Dir}");

		var bad = CliHostRunner.Run(NoColor, "fsi-variadic", t.File, t.Missing, t.Missing + "2");
		bad.ExitCode.Should().Be(2);
		Err(bad).Should().Contain(t.Missing + ": path does not exist.").And.Contain(t.Missing + "2: path does not exist.");
	}

	[Test]
	public void Help_shows_path_placeholder()
	{
		var r = CliHostRunner.Run(NoColor, "fsi-any", "--help");
		r.ExitCode.Should().Be(0);
		Out(r).Should().Contain("--path <path>");
	}
}
