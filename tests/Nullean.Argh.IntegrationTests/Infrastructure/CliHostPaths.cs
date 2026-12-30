namespace Nullean.Argh.IntegrationTests.Infrastructure;

/// <summary>Paths and names for the test CLI host binary (see <see cref="CliHostRunner"/>).</summary>
internal static class CliHostPaths
{
	internal const string CliHostDllFileName = "Nullean.Argh.Tests.CliHost.dll";

	/// <summary>Assembly simple name embedded in generated help <c>Usage:</c> lines.</summary>
	internal const string CliHostAssemblyName = "Nullean.Argh.Tests.CliHost";

	/// <summary>The second host, whose app-root alias takes an <c>[Argument]</c> (issue #138).</summary>
	internal const string RootArgumentHostDllFileName = "Nullean.Argh.Tests.RootArgumentHost.dll";

	/// <summary>The host for <c>[Alias]</c>, <c>[Shortcut]</c>, <c>MapAlias</c> and <c>MapShortcut</c> (issue #164).</summary>
	internal const string AliasHostDllFileName = "Nullean.Argh.Tests.AliasHost.dll";

	/// <summary>The host for <c>bool</c> parameters and options.</summary>
	internal const string BoolHostDllFileName = BoolHostAssemblyName + ".dll";

	internal const string BoolHostAssemblyName = "Nullean.Argh.Tests.BoolHost";

	/// <summary>The host for <c>__powershell-module</c>.</summary>
	internal const string PowerShellHostDllFileName = "psapp.dll";

	/// <summary>The host that presses Ctrl+C on itself.</summary>
	internal const string InterruptHostDllFileName = "Nullean.Argh.Tests.InterruptHost.dll";

	/// <summary>The host for options read only from the environment.</summary>
	internal const string EnvironmentHostDllFileName = "Nullean.Argh.Tests.EnvironmentHost.dll";
	internal const string ParsingHostDllFileName = "Nullean.Argh.Tests.ParsingHost.dll";
}
