using System.ComponentModel;

namespace Nullean.Argh.PowerShell;

/// <summary>
/// Describes a CLI for <see cref="PowerShellModuleCommand"/>. The source generator emits it. It keeps the C# names and types
/// that the <c>__schema</c> document reduces to JSON ones.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record PowerShellModule(string AppName, string Version, string? Description, PowerShellCommand[] Commands);

/// <summary>A command of a <see cref="PowerShellModule"/>.</summary>
/// <param name="Namespace">The namespaces the command is in, outermost first.</param>
/// <param name="Name">The name on the command line, or null for the default handler of the app or namespace.</param>
/// <param name="ClrName">The name of the handler method, if it has one.</param>
/// <param name="FunctionName">The function name from <c>[PowerShellVerb]</c>, if any.</param>
/// <param name="Summary">The summary of the handler.</param>
/// <param name="Remarks">The remarks of the handler.</param>
/// <param name="Examples">The examples of the handler.</param>
/// <param name="Parameters">The parameters, with those of the global and namespace options.</param>
/// <param name="ChangesState">The command is marked as destructive or as one that needs confirmation.</param>
/// <param name="NeedsConfirmation">The command is marked as one that needs confirmation.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record PowerShellCommand(
	string[] Namespace,
	string? Name,
	string? ClrName,
	string? FunctionName,
	string? Summary,
	string? Remarks,
	string[] Examples,
	PowerShellParameter[] Parameters,
	bool ChangesState = false,
	bool NeedsConfirmation = false
);

/// <summary>A parameter of a <see cref="PowerShellCommand"/>.</summary>
/// <param name="Name">The name on the command line, without dashes.</param>
/// <param name="ClrName">The C# name.</param>
/// <param name="Type">The C# type, or that of an element for a collection. A type without a PowerShell counterpart is <c>string</c>.</param>
/// <param name="Description">The description.</param>
/// <param name="Default">The default as shown in <c>--help</c>.</param>
/// <param name="Required">The command fails without it.</param>
/// <param name="Positional">It is passed by position instead of by name.</param>
/// <param name="Collection">It takes any number of values.</param>
/// <param name="Separator">The separator of the values when they go in one argument.</param>
/// <param name="Values">The values it accepts, when that is a fixed list.</param>
/// <param name="ConfirmationSkip">It is marked <c>[ConfirmationSkip]</c>.</param>
/// <param name="DryRun">It is marked <c>[DryRun]</c>.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record PowerShellParameter(
	string Name,
	string ClrName,
	string Type,
	string? Description = null,
	string? Default = null,
	bool Required = false,
	bool Positional = false,
	bool Collection = false,
	string? Separator = null,
	string[]? Values = null,
	bool ConfirmationSkip = false,
	bool DryRun = false
);
