using System.ComponentModel;
using System.Text;

namespace Nullean.Argh.PowerShell;

/// <summary>
/// The <c>__powershell-module</c> meta-command: prints a PowerShell module with a function per command, or writes it to a
/// folder with <c>--output</c>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class PowerShellModuleCommand
{
	private const string Usage = "Usage: {0} __powershell-module [--output <folder>] [--strong]";

	/// <summary>Whether <paramref name="args"/> begins with <c>__powershell-module</c>.</summary>
	public static bool IsInvocation(string[] args) => args is { Length: > 0 } && args[0] == "__powershell-module";

	/// <summary>Runs the meta-command and returns its exit code.</summary>
	public static int Run(string[] args, PowerShellModule module)
	{
		string? folder = null;
		var strong = false;
		for (var i = 1; i < args.Length; i++)
		{
			var arg = args[i];
			if (arg == "--strong")
				strong = true;
			else if (arg is "--output" or "-o" && i + 1 < args.Length && args[i + 1].Length > 0)
				folder = args[++i];
			else if (arg.StartsWith("--output=", StringComparison.Ordinal) && arg.Length > "--output=".Length)
				folder = arg.Substring("--output=".Length);
			else if (arg is "--help" or "-h")
			{
				Console.Out.WriteLine(string.Format(Usage, module.AppName));
				return 0;
			}
			else
			{
				Console.Error.WriteLine(arg is "--output" or "-o" ? $"Error: '{arg}' needs a folder." : $"Error: unexpected argument '{arg}'.");
				Console.Error.WriteLine(string.Format(Usage, module.AppName));
				return 2;
			}
		}

		var (app, appArguments, command) = FindApp(module.AppName);
		if (folder is null)
		{
			Console.Out.Write(new PowerShellModuleWriter(module, app, appArguments, command, strong).WriteModule(checkVersion: false));
			return 0;
		}

		folder = Path.GetFullPath(folder);
		// PowerShell finds a module only when its files have the name of the folder
		var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
		if (name.Length == 0)
		{
			Console.Error.WriteLine($"Error: '{folder}' can't hold a module, because the folder's name is the name of the module.");
			return 2;
		}

		var writer = new PowerShellModuleWriter(module, app, appArguments, command, strong);
		// Windows PowerShell reads a file without a byte order mark in the ANSI code page
		var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
		try
		{
			Directory.CreateDirectory(folder);
			File.WriteAllText(Path.Combine(folder, name + ".psm1"), writer.WriteModule(checkVersion: true), encoding);
			File.WriteAllText(Path.Combine(folder, name + ".psd1"), writer.WriteManifest(name), encoding);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Console.Error.WriteLine($"Error: {e.Message}");
			return 1;
		}

		Console.Out.WriteLine(Path.Combine(folder, name + ".psd1"));
		return 0;
	}

	/// <summary>How to start this app again: its executable, or <c>dotnet</c> with the assembly. After a move, the command on the <c>PATH</c>.</summary>
	private static (string App, string[] Arguments, string Command) FindApp(string appName)
	{
#if NET6_0_OR_GREATER
		var path = Environment.ProcessPath;
#else
		var path = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
#endif
		if (string.IsNullOrEmpty(path))
			return (appName, [], appName);
		var name = Path.GetFileNameWithoutExtension(path);
		if (!string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase))
			return (path!, [], name!);
		var assembly = Environment.GetCommandLineArgs()[0];
		return assembly.Length == 0 ? (appName, [], appName) : (path!, [Path.GetFullPath(assembly)], appName);
	}
}
