using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static readonly DiagnosticDescriptor PowerShellFunctionNameInvalid = new(
		"AGH0044",
		"Invalid PowerShell function name",
		"'{0}' is not a PowerShell function name; use the form Verb-Noun with letters and digits, such as 'Get-Report'",
		"Argh",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private static string? GetPowerShellFunction(IMethodSymbol method, DiagnosticAccumulator acc, Location location)
	{
		foreach (var ad in method.GetAttributes())
		{
			if (ad.AttributeClass?.Name != "PowerShellVerbAttribute" || ad.AttributeClass.ContainingNamespace?.ToDisplayString() != "Nullean.Argh")
				continue;
			if (ad.ConstructorArguments.Length != 1 || ad.ConstructorArguments[0].Value is not string name)
				continue;
			if (Regex.IsMatch(name, @"^[A-Za-z]+-[A-Za-z0-9]+\z"))
				return name;
			acc.Add(PowerShellFunctionNameInvalid, location, name);
		}

		return null;
	}

	private static void EmitRootPowerShellBlock(CodeWriter w)
	{
		w.If(
			"global::Nullean.Argh.PowerShell.PowerShellModuleCommand.IsInvocation(args)",
			"return global::Nullean.Argh.PowerShell.PowerShellModuleCommand.Run(args, BuildPowerShellModule());"
		);
		w.Line();
	}

	/// <summary>The description that <c>__powershell-module</c> writes a module from. Each command describes itself, in its own file.</summary>
	private static string? GeneratePowerShellModule(Cli cli)
	{
		if (cli.App is not { } app || !cli.IsComplete)
			return null;

		var commands = CodeWriter.NewArray(
			"global::Nullean.Argh.PowerShell.PowerShellCommand",
			PowerShellCommands(app.Root).Select(static cmd => PowerShellCommandMethodName(cmd) + "()").ToList()
		);
		return GenerateMembers(
			cli.RootTypeName,
			cli.WarningPragma,
			w => w.Arrow(
				"private static global::Nullean.Argh.PowerShell.PowerShellModule BuildPowerShellModule()",
				$"new({QuoteOrNull(cli.AssemblyName)}, {QuoteOrNull(cli.Version)}, {QuoteOrNull(app.RootSummary)}, {commands})"
			)
		);
	}

	private static string PowerShellCommandMethodName(CommandModel cmd) => "PowerShellCommand_" + cmd.RunMethodName;

	private static void EmitPowerShellCommandMethod(CodeWriter w, CommandModel cmd)
	{
		if (cmd.IsHidden)
			return;
		var args = new List<string>
		{
			PowerShellStrings(cmd.RoutePrefix),
			cmd.IsRootDefault ? "null" : QuoteOrNull(cmd.CommandName),
			cmd.IsLambda ? "null" : QuoteOrNull(cmd.MethodName),
			QuoteOrNull(cmd.PowerShellFunction),
			QuoteOrNull(cmd.SummaryOneLiner),
			QuoteOrNull(cmd.RemarksRendered),
			PowerShellStrings(SplitExamples(cmd.ExamplesRendered).ToList()),
			CodeWriter.NewArray(
				"global::Nullean.Argh.PowerShell.PowerShellParameter",
				PowerShellParameters(cmd).Select(PowerShellParameterExpression).ToList()
			),
		};
		if (cmd.Intent is { Destructive: true } or { RequiresConfirmation: true })
			args.Add("ChangesState: true");
		if (cmd.Intent is { RequiresConfirmation: true })
			args.Add("NeedsConfirmation: true");
		w.Arrow($"private static global::Nullean.Argh.PowerShell.PowerShellCommand {PowerShellCommandMethodName(cmd)}()", $"new({string.Join(", ", args)})");
		w.Line();
	}

	private static IEnumerable<CommandModel> PowerShellCommands(RegistryNode node)
	{
		if (node.RootCommand is { IsHidden: false } root)
			yield return root;
		foreach (var cmd in node.Commands.Where(static c => !c.IsHidden).OrderBy(static c => c.CommandName, StringComparer.Ordinal))
			yield return cmd;
		foreach (var child in node.Children.Where(static c => !c.IsHidden).OrderBy(static c => c.Segment, StringComparer.Ordinal))
			foreach (var cmd in PowerShellCommands(child.Node))
				yield return cmd;
	}

	/// <summary>The parameters in the order of the help, with a row per property of a union case. A hidden one is left out unless it is required.</summary>
	private static IEnumerable<ParameterModel> PowerShellParameters(CommandModel cmd)
	{
		var positionals = cmd.Parameters.Where(static p => p.Kind == ParameterKind.Positional);
		var flags = cmd.Parameters.Where(static p => p.Kind is ParameterKind.Flag or ParameterKind.OptionsInjected);
		return positionals.Concat(ExpandUnionHelpRows(flags, cmd.Parameters)).Where(static p => !p.IsHidden || p.IsRequired);
	}

	private static string PowerShellParameterExpression(ParameterModel p)
	{
		var kind = p.IsCollection ? p.ElementScalarKind : p.ScalarKind;
		var isBool = !p.IsCollection && p.Special != BoolSpecialKind.None;
		var type = isBool ? "bool" : kind == CliScalarKind.Primitive ? (p.IsCollection ? p.ElementTypeName : p.TypeName).TrimEnd('?') : "string";
		var args = new List<string> { QuoteOrNull(p.CliLongName), QuoteOrNull(p.AsParametersClrName ?? p.SymbolName), QuoteOrNull(type) };
		if (!string.IsNullOrEmpty(p.Description))
			args.Add($"Description: {QuoteOrNull(p.Description)}");
		if (GetSchemaDefaultValue(p) is { } defaultValue and not "default")
			args.Add($"Default: {QuoteOrNull(defaultValue)}");
		if (p.IsRequired)
			args.Add("Required: true");
		if (p.Kind == ParameterKind.Positional)
			args.Add("Positional: true");
		if (p.IsCollection)
			args.Add("Collection: true");
		if (p.IsCollection && p.CollectionSeparator is not null)
			args.Add($"Separator: {Quote(p.CollectionSeparator)}");
		if (PowerShellValues(p, kind) is { IsEmpty: false } values)
			args.Add($"Values: {PowerShellStrings(values)}");
		if (p.IsConfirmationSkip)
			args.Add("ConfirmationSkip: true");
		if (p.IsDryRun)
			args.Add("DryRun: true");
		return $"new({string.Join(", ", args)})";
	}

	private static ImmutableArray<string> PowerShellValues(ParameterModel p, CliScalarKind kind)
	{
		if (kind == CliScalarKind.Union && !p.UnionCases.IsDefaultOrEmpty)
			return p.UnionCases.Select(static c => c.CliName).ToImmutableArray();
		var members = p.IsCollection ? p.ElementEnumMemberNames : p.EnumMemberNames;
		if (kind != CliScalarKind.Enum || members.IsDefaultOrEmpty)
			return ImmutableArray<string>.Empty;
		var cliNames = p.IsCollection ? p.ElementEnumMemberCliNames : p.EnumMemberCliNames;
		return members.Select((m, i) => ResolveEnumMemberCliName(cliNames, i, m)).ToImmutableArray();
	}

	private static string PowerShellStrings(IReadOnlyCollection<string> values) => values.Count == 0 ? "Array.Empty<string>()" : InlineStringArray(values);
}
