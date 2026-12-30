using System.Diagnostics;
using System.Text;
using AwesomeAssertions;
using Nullean.Argh.IntegrationTests.Infrastructure;

namespace Nullean.Argh.IntegrationTests.Commands;

/// <summary>
/// Imports the module that <c>__powershell-module</c> writes for the PowerShell host, which prints the arguments it got, and
/// calls its functions in PowerShell 7 and Windows PowerShell 5.1.
/// </summary>
public class PowerShellModuleTests
{
	private const string Defaults = "text= count=1 ratio=0.5 format=Json all=True force=False tag= timeout= since= day= host= verbose=False account=";

	[Test]
	[Arguments("pwsh")]
	[Arguments("powershell")]
	public void Functions_pass_their_parameters_to_the_app(string shell)
	{
		using var module = Module.Write(shell);

		module
			.Run(
				"Invoke-PsappEcho",
				"""Invoke-PsappEcho -Text 'say "hi" to \"me\" c:\a b\' -Tag a,'b c','' -Count 3 -Format plaintext""",
				"Invoke-PsappEcho -Text ''",
				"Invoke-PsappEcho -Text '-x'",
				"Invoke-PsappEcho -NoAll -Force:$false",
				"Invoke-PsappEcho -NoAll:$false -Force",
				"Invoke-PsappEcho -Host x -Verbose",
				"Invoke-PsappCopy a.txt 'b c.txt'",
				"$PSDefaultParameterValues['Invoke-Psapp*:Account'] = 'me'; Invoke-PsappEcho",
				"Get-PsappBlob"
			)
			.Where(static l => l.StartsWith("args: ", StringComparison.Ordinal))
			.Should()
			.Equal(
				"args: echo",
				"""args: echo|--text=say "hi" to \"me\" c:\a b\|--count=3|--format=plaintext|--tag=a|--tag=b c|--tag=""",
				"args: echo|--text=",
				"args: echo|--text=-x",
				"args: echo|--all=false|--force=false",
				"args: echo|--all=true|--force=true",
				"args: echo|--host=x|--verbose=true",
				"args: copy|a.txt|b c.txt",
				"args: echo|--account=me",
				"args: storage|list"
			);
	}

	[Test]
	[Arguments("pwsh")]
	[Arguments("powershell")]
	public void Functions_check_their_parameters_and_throw_when_the_app_fails(string shell)
	{
		using var module = Module.Write(shell);
		const string print = "catch { $_.FullyQualifiedErrorId; $_.Exception.Message }";

		module
			.Run(
				$"try {{ Invoke-PsappFail -Code 3 }} {print}",
				$"try {{ Invoke-PsappEcho -Count x }} {print}",
				$"try {{ Invoke-PsappEcho -Format x }} {print}",
				$"try {{ Invoke-PsappCopy a -Mode x }} {print}"
			)
			.Should()
			.ContainInConsecutiveOrder("args: fail|--code=3", "AppFailed")
			.And
			.Contain(static l => l.EndsWith("fail --code=3' failed with exit code 3."))
			.And
			.Contain("ParameterArgumentTransformationError,Invoke-PsappEcho")
			.And
			.Contain("ParameterArgumentValidationError,Invoke-PsappEcho")
			.And
			.Contain("-Mode needs -Target.")
			.And
			.ContainSingle(static l => l.StartsWith("args: ", StringComparison.Ordinal));
	}

	[Test]
	[Arguments("pwsh")]
	[Arguments("powershell")]
	public void Destructive_commands_confirm_and_support_what_if(string shell)
	{
		using var module = Module.Write(shell);

		module
			.Run(
				"Invoke-PsappStorageDelete -Name n -WhatIf",
				"Invoke-PsappStorageDelete -Name n -Confirm:$false",
				"(Get-Command Invoke-PsappStorageDelete).Parameters.Keys -contains 'Yes'"
			)
			.Should()
			.Equal(
				"args: storage|delete|--name=n|--dry-run=true",
				"name=n yes=False dryRun=True",
				"args: storage|delete|--name=n|--yes=true",
				"name=n yes=True dryRun=False",
				"False"
			);
	}

	[Test]
	[Arguments("pwsh", "DateOnly")]
	[Arguments("powershell", "String")]
	public void Strong_uses_the_types_that_the_shell_has(string shell, string dateOnly)
	{
		using var module = Module.Write(shell, "--strong");

		module
			.Run(
				"(Get-Command Invoke-PsappEcho).Parameters['Timeout', 'Since', 'Day'].ParameterType.Name",
				"Invoke-PsappEcho -Timeout (New-TimeSpan -Minutes 5) -Since '2026-01-02T03:04:05Z' -Day 2026-01-02"
			)
			.Take(4)
			.Should()
			.Equal("TimeSpan", "DateTimeOffset", dateOnly, "args: echo|--timeout=00:05:00|--since=2026-01-02T03:04:05.0000000+00:00|--day=2026-01-02");
	}

	[Test]
	[Arguments("pwsh")]
	[Arguments("powershell")]
	public void Documentation_becomes_help(string shell)
	{
		using var module = Module.Write(shell);

		module
			.Run(
				"$help = Get-Help Invoke-PsappEcho -Full",
				"$help.Synopsis",
				"$help.description.Text",
				"$help.examples.example.code",
				"(Get-Help Invoke-PsappEcho -Parameter Count).description.Text"
			)
			.Should()
			.Equal("Echo values of every type.", "It prints what it got.", "psapp echo --text hi", "How many.", "Default: 1");
	}

	[Test]
	[Arguments("pwsh")]
	[Arguments("powershell")]
	public void The_module_text_can_be_imported_without_a_file(string shell)
	{
		Skip.Unless(IsInstalled(shell), $"{shell} is not installed");
		var app = Path.Combine(AppContext.BaseDirectory, CliHostPaths.PowerShellHostDllFileName);

		RunShell(
			shell,
			$"dotnet exec '{app}' __powershell-module | Out-String | ForEach-Object {{ New-Module -Name myapp ([scriptblock]::Create($_)) }} | Import-Module\nInvoke-PsappEcho"
		).Should().Equal("args: echo", Defaults);
	}

	[Test]
	public void The_manifest_lists_the_functions()
	{
		using var module = Module.Write(null);

		File
			.ReadAllText(module.Manifest)
			.Should()
			.Contain("RootModule = 'Psapp.psm1'")
			.And
			.Contain("FunctionsToExport = @('Invoke-PsappCopy', 'Invoke-PsappEcho', 'Invoke-PsappFail', 'Invoke-PsappStorageDelete', 'Get-PsappBlob')");
		File.ReadAllBytes(module.Manifest).Should().StartWith([0xEF, 0xBB, 0xBF], "Windows PowerShell reads a file without it in the ANSI code page");
	}

	[Test]
	[Arguments("--output", "Error: '--output' needs a folder.")]
	[Arguments("--nope", "Error: unexpected argument '--nope'.")]
	public void A_wrong_argument_fails(string argument, string error)
	{
		var result = CliHostRunner.RunPowerShellHost("__powershell-module", argument);

		result.ExitCode.Should().Be(2);
		CliHostRunner.StderrText(result).Should().StartWith(error);
	}

	private static string[] RunShell(string shell, string script)
	{
		var start = new ProcessStartInfo(shell) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
		// a module path from the other shell would hide the modules that are built in
		start.Environment.Remove("PSModulePath");
		start.Environment["NO_COLOR"] = "1";
		foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
			start.ArgumentList.Add(argument);

		using var process = Process.Start(start)!;
		var errors = process.StandardError.ReadToEndAsync();
		var output = process.StandardOutput.ReadToEnd();
		process.WaitForExit();
		process.ExitCode.Should().Be(0, errors.Result);
		return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	/// <summary>The module in a folder of its own.</summary>
	private sealed class Module : IDisposable
	{
		private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

		private readonly string? _shell;

		private Module(string? shell) => _shell = shell;

		public string Manifest => Path.Combine(_folder, "Psapp", "Psapp.psd1");

		public static Module Write(string? shell, params string[] args)
		{
			if (shell is not null)
				Skip.Unless(IsInstalled(shell), $"{shell} is not installed");
			var module = new Module(shell);
			var result = CliHostRunner.RunPowerShellHost(["__powershell-module", "--output", Path.Combine(module._folder, "Psapp"), .. args]);
			result.ExitCode.Should().Be(0, CliHostRunner.StderrText(result));
			return module;
		}

		public string[] Run(params string[] lines) =>
			RunShell(_shell!, $"$ErrorActionPreference = 'Stop'\nImport-Module '{Manifest}'\n{string.Join("\n", lines)}");

		public void Dispose() => Directory.Delete(_folder, recursive: true);
	}

	private static bool IsInstalled(string shell) =>
		(Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(
			folder => File.Exists(Path.Combine(folder, OperatingSystem.IsWindows() ? shell + ".exe" : shell))
		);
}
