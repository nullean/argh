using System.Collections;
using ProcNet;
using ProcNet.Std;

namespace Nullean.Argh.IntegrationTests.Infrastructure;

/// <summary>Runs the <see cref="CliHostPaths.CliHostDllFileName"/> build output via <c>dotnet exec</c>.</summary>
/// <remarks>Uses <see cref="Proc.Start(StartArguments)"/> exclusively; optional environment overrides merge with the current process environment.</remarks>
internal static class CliHostRunner
{
	private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(2);

	internal static ProcessCaptureResult Run(params string[] cliArgs) => Run(environment: null, cliArgs);

	/// <param name="environment">Extra or replacement variables merged on top of <see cref="Environment.GetEnvironmentVariables()"/>.</param>
	/// <param name="cliArgs">Arguments after <c>dotnet exec</c> and the host DLL.</param>
	internal static ProcessCaptureResult Run(IReadOnlyDictionary<string, string>? environment, params string[] cliArgs) =>
		RunHost(CliHostPaths.CliHostDllFileName, environment, cliArgs);

	/// <summary>Runs <see cref="CliHostPaths.RootArgumentHostDllFileName"/>, whose app-root alias takes an <c>[Argument]</c>.</summary>
	internal static ProcessCaptureResult RunRootArgumentHost(params string[] cliArgs) =>
		RunHost(CliHostPaths.RootArgumentHostDllFileName, new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, cliArgs);

	/// <summary>Runs <see cref="CliHostPaths.AliasHostDllFileName"/>.</summary>
	internal static ProcessCaptureResult RunAliasHost(params string[] cliArgs) =>
		RunHost(CliHostPaths.AliasHostDllFileName, new Dictionary<string, string>(StringComparer.Ordinal) { ["NO_COLOR"] = "1" }, cliArgs);

	/// <summary>Runs <c>Nullean.Argh.Tests.HostedHost</c>, which uses the generic host.</summary>
	internal static ProcessCaptureResult RunHostedHost(params string[] cliArgs) => RunHostedHost(environment: null, cliArgs);

	internal static ProcessCaptureResult RunHostedHost(IReadOnlyDictionary<string, string>? environment, params string[] cliArgs) =>
		RunHost(
			Path.Combine("hosted", "Nullean.Argh.Tests.HostedHost.dll"),
			new Dictionary<string, string>(environment ?? new Dictionary<string, string>()) { ["NO_COLOR"] = "1" },
			cliArgs
		);

	/// <summary>Runs <see cref="CliHostPaths.InterruptHostDllFileName"/>.</summary>
	internal static ProcessCaptureResult RunInterruptHost(params string[] cliArgs) => RunHost(CliHostPaths.InterruptHostDllFileName, null, cliArgs);

	/// <summary>Runs <see cref="CliHostPaths.BoolHostDllFileName"/>.</summary>
	internal static ProcessCaptureResult RunBoolHost(IReadOnlyDictionary<string, string>? environment, params string[] cliArgs) =>
		RunHost(
			CliHostPaths.BoolHostDllFileName,
			new Dictionary<string, string>(environment ?? new Dictionary<string, string>()) { ["NO_COLOR"] = "1" },
			cliArgs
		);

	/// <summary>Runs <see cref="CliHostPaths.PowerShellHostDllFileName"/>.</summary>
	internal static ProcessCaptureResult RunPowerShellHost(params string[] cliArgs) => RunHost(CliHostPaths.PowerShellHostDllFileName, null, cliArgs);

	/// <summary>Runs <see cref="CliHostPaths.EnvironmentHostDllFileName"/>.</summary>
	internal static ProcessCaptureResult RunEnvironmentHost(IReadOnlyDictionary<string, string>? environment, params string[] cliArgs) =>
		RunHost(
			CliHostPaths.EnvironmentHostDllFileName,
			new Dictionary<string, string>(environment ?? new Dictionary<string, string>()) { ["NO_COLOR"] = "1" },
			cliArgs
		);

	/// <summary>Runs <see cref="CliHostPaths.ParsingHostDllFileName"/>.</summary>
	internal static ProcessCaptureResult RunParsingHost(IReadOnlyDictionary<string, string>? environment, params string[] cliArgs) =>
		RunHost(
			CliHostPaths.ParsingHostDllFileName,
			new Dictionary<string, string>(environment ?? new Dictionary<string, string>()) { ["NO_COLOR"] = "1" },
			cliArgs
		);

	/// <summary>Runs a host next to the tests, or at a full path. A <c>.exe</c> (a .NET Framework host) runs directly.</summary>
	internal static ProcessCaptureResult RunHost(string dllFileName, IReadOnlyDictionary<string, string>? environment, string[] cliArgs)
	{
		var dll = Path.Combine(AppContext.BaseDirectory, dllFileName);
		if (!File.Exists(dll))
			throw new InvalidOperationException($"Test host not found next to tests: {dll}. Build {Path.GetFileNameWithoutExtension(dllFileName)} first.");

		var allArgs = new string[2 + cliArgs.Length];
		allArgs[0] = "exec";
		allArgs[1] = dll;
		for (var i = 0; i < cliArgs.Length; i++)
			allArgs[2 + i] = cliArgs[i];

		var isExe = dll.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
		var start = isExe ? new StartArguments(dll, cliArgs) : new StartArguments("dotnet", allArgs);
		start.Timeout = s_timeout;
		// The default 10-second wait for the output readers to drain is too short when many tests run in parallel on Windows.
		start.WaitForStreamReadersTimeout = s_timeout;
		if (environment is { Count: > 0 })
			start.Environment = MergeProcessEnvironment(environment);

		return Proc.Start(start);
	}

	private static Dictionary<string, string> MergeProcessEnvironment(IReadOnlyDictionary<string, string> overrides)
	{
		var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
		{
			if (e.Key is string k && e.Value is string v)
				d[k] = v;
		}

		foreach (var kv in overrides)
			d[kv.Key] = kv.Value;

		return d;
	}

	internal static string StdoutText(ProcessCaptureResult result)
	{
		var lines = result.ConsoleOut.Cast<LineOut>().Where(l => !l.Error).Select(l => l.Line).ToArray();
		return lines.Length == 0 ? "" : string.Join("\n", lines) + "\n";
	}

	internal static string StderrText(ProcessCaptureResult result)
	{
		var lines = result.ConsoleOut.Cast<LineOut>().Where(l => l.Error).Select(l => l.Line).ToArray();
		return lines.Length == 0 ? "" : string.Join("\n", lines) + "\n";
	}
}
