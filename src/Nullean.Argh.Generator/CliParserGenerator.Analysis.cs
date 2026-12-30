using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static AnalyzedInvocation? AnalyzeInvocation(InvocationExpressionSyntax invocation, SemanticModel semanticModel, CancellationToken ct)
	{
		if (semanticModel.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol method)
			return null;
		var acc = new DiagnosticAccumulator();
		var analyzed = AnalyzeInvocationCore(invocation, method, semanticModel, acc, ct);
		var diagnostics = acc.ToImmutable();
		// The app's own method may only share the name, and take something else.
		if (analyzed is null or AIMapNamespace { SegmentName: null } && !IsArghType(method.ContainingType))
			return null;
		if (analyzed is null)
		{
			if (diagnostics.IsEmpty)
				return null;
			analyzed = new AIUnregistered(invocation.SyntaxTree.FilePath, invocation.SpanStart);
		}
		return analyzed with
		{
			Span = SourceSpanInfo.From(GetNameLocation(invocation)),
			Diagnostics = diagnostics,
			SymbolUsages = CollectSymbolUsages(invocation, method, semanticModel, ct)
		};
	}

	/// <summary>The name of the called method. In a chain of calls, every call starts where the first one does.</summary>
	private static Location GetNameLocation(InvocationExpressionSyntax invocation) =>
		invocation.Expression is MemberAccessExpressionSyntax member ? member.Name.GetLocation() : invocation.GetLocation();

	/// <summary>The argument for a parameter of <paramref name="method"/>, which can be given by position or by name.</summary>
	private static ExpressionSyntax? GetArgument(InvocationExpressionSyntax invocation, IMethodSymbol method, string parameterName)
	{
		var args = invocation.ArgumentList.Arguments;
		for (var i = 0; i < args.Count; i++)
		{
			var name = args[i].NameColon?.Name.Identifier.ValueText ?? (i < method.Parameters.Length ? method.Parameters[i].Name : null);
			if (name == parameterName)
				return args[i].Expression;
		}

		return null;
	}

	/// <summary>
	/// Whether an argument is a parameter of a type that wraps a builder. Such a type only passes on what it is given: the
	/// call on the wrapper is the registration.
	/// </summary>
	private static bool IsForwarded(SemanticModel semanticModel, ExpressionSyntax argument) =>
		semanticModel.GetSymbolInfo(argument).Symbol is IParameterSymbol { ContainingSymbol.ContainingType: { } type } && IsArghType(type);

	/// <summary>Reads a command name, namespace name or path. Null when it's missing, or reported because its value isn't known or empty.</summary>
	private static string? ReadName(
		InvocationExpressionSyntax invocation,
		IMethodSymbol method,
		string parameterName,
		SemanticModel semanticModel,
		DiagnosticAccumulator acc
	)
	{
		if (GetArgument(invocation, method, parameterName) is not { } expression)
			return null;
		var name = TryGetStringConstant(semanticModel, expression);
		if (!string.IsNullOrWhiteSpace(name))
			return name;
		if (!IsForwarded(semanticModel, expression))
			acc.Add(NameNotConstant, expression.GetLocation(), parameterName);
		return null;
	}

	/// <summary>Reads a description or setting. Null when it's missing, or reported because its value isn't known.</summary>
	private static string? ReadText(
		InvocationExpressionSyntax invocation,
		IMethodSymbol method,
		string parameterName,
		SemanticModel semanticModel,
		DiagnosticAccumulator acc
	)
	{
		if (GetArgument(invocation, method, parameterName) is not { } expression)
			return null;
		var text = TryGetStringConstant(semanticModel, expression);
		if (text is null && !IsForwarded(semanticModel, expression))
			acc.Add(TextNotConstant, expression.GetLocation(), parameterName);
		return text;
	}

	private static AnalyzedInvocation? AnalyzeInvocationCore(
		InvocationExpressionSyntax invocation,
		IMethodSymbol method,
		SemanticModel semanticModel,
		DiagnosticAccumulator acc,
		CancellationToken ct
	)
	{
		var filePath = invocation.SyntaxTree.FilePath;
		var spanStart = invocation.SpanStart;
		var parseOpts = invocation.SyntaxTree.Options as CSharpParseOptions ?? CSharpParseOptions.Default;

		switch (method.Name)
		{
			case "UseGlobalOptions" when method.IsGenericMethod && method.TypeArguments.Length > 0:
				{
					if (method.TypeArguments[0] is not INamedTypeSymbol go || go.TypeKind == TypeKind.Error)
						return null;
					var model = BuildOptionsTypeModel(go, semanticModel.Compilation);
					if (model is null)
						return null;
					ReportOptionsMemberIssues(go, acc, invocation.GetLocation());
					ReportHelpFlags(acc, invocation.GetLocation(), model.FlattenedMembers);
					return new AIUseGlobalOptions(filePath, spanStart, model);
				}
			case "UseNamespaceOptions" when method.IsGenericMethod && method.TypeArguments.Length > 0:
				{
					if (method.TypeArguments[0] is not INamedTypeSymbol gt || gt.TypeKind == TypeKind.Error)
						return null;
					var model = BuildOptionsTypeModel(gt, semanticModel.Compilation);
					if (model is null)
						return null;
					ReportOptionsMemberIssues(gt, acc, invocation.GetLocation());
					ReportHelpFlags(acc, invocation.GetLocation(), model.Members);
					return new AIUseNamespaceOptions(filePath, spanStart, model);
				}
			case "UseMiddleware" when method.IsGenericMethod && method.TypeArguments.Length == 1:
				{
					if (method.TypeArguments[0] is not INamedTypeSymbol mwType || mwType.TypeKind == TypeKind.Error)
						return null;
					var reg = new GlobalMiddlewareRegistration(
						mwType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
						HasPublicParameterlessCtor(mwType)
					);
					return new AIUseMiddleware(filePath, spanStart, reg);
				}
			case "UseMiddleware":
				// Inline delegate — diagnostic will be reported by TryBuildAppEmitModel (option 2 from plan).
				return new AIUseMiddleware(filePath, spanStart, new GlobalMiddlewareRegistration("", false));
			case "Map" or "MapTransient" or "MapScoped" or "MapSingleton" when method.IsGenericMethod && method.TypeArguments.Length > 0:
				{
					if (method.TypeArguments[0] is not INamedTypeSymbol named || named.TypeKind == TypeKind.Error)
						return null;
					// Always hoist: merge the type's methods directly into the current scope (root or namespace).
					var wrapper = new RegistryNode();
					ExpandTypeRegistrationAcc(
						acc,
						invocation.GetLocation(),
						named,
						ImmutableArray<string>.Empty,
						mergeOuterTypeSegment: true,
						wrapper,
						parseOpts,
						semanticModel.Compilation
					);
					var snap = BuildRegistryNodeSnapshot(wrapper);
					return new AIMapCommand(filePath, spanStart, ImmutableArray<CommandModel>.Empty, TypeSnapshot: snap);
				}
			case "MapAndRootAlias" when method.IsGenericMethod && method.TypeArguments.Length > 0:
				{
					if (method.TypeArguments[0] is not INamedTypeSymbol named || named.TypeKind == TypeKind.Error)
						return null;
					var wrapper = new RegistryNode();
					AddMethodsFromTypeAccForAlias(
						acc,
						invocation.GetLocation(),
						named,
						ImmutableArray<string>.Empty,
						wrapper,
						parseOpts,
						semanticModel.Compilation
					);
					var snap = BuildRegistryNodeSnapshot(wrapper);
					return new AIMapAndRootAlias(filePath, spanStart, snap);
				}
			case "Map" when invocation.ArgumentList.Arguments.Count >= 2:
				{
					if (ReadName(invocation, method, "name", semanticModel, acc) is not { } commandName)
						return null;
					if (GetArgument(invocation, method, "handler") is not { } handlerExpr)
						return null;
					if (handlerExpr is LambdaExpressionSyntax)
					{
						var node = new RegistryNode();
						TryExpandLambdaDelegateAcc(semanticModel, invocation, handlerExpr, commandName, ImmutableArray<string>.Empty, node);
						if (node.Commands.Count == 0)
							return null;
						return new AIMapCommand(filePath, spanStart, node.Commands.ToImmutableArray());
					}
					if (ReadHandler(semanticModel, handlerExpr, acc) is not { } handler)
						return null;
					var cmd = CommandModel.FromMethod(
						commandName,
						handler,
						parseOpts,
						ImmutableArray<string>.Empty,
						acc,
						invocation.GetLocation(),
						semanticModel.Compilation
					);
					return new AIMapCommand(filePath, spanStart, ImmutableArray.Create(cmd));
				}
			case "UseCliDescription":
				return new AIUseCliDescription(filePath, spanStart, ReadText(invocation, method, "description", semanticModel, acc) ?? "");
			case "UseSchemaVersion":
				{
					var version = ReadText(invocation, method, "version", semanticModel, acc);
					return string.IsNullOrWhiteSpace(version) ? null : new AIUseSchemaVersion(filePath, spanStart, version!);
				}
			case "UseEnvironmentPrefix":
				return ReadText(invocation, method, "prefix", semanticModel, acc) is { } prefix
					? new AIUseEnvironmentPrefix(filePath, spanStart, prefix)
					: null;
			case "DocumentEnvironmentVariables":
				return AnalyzeDocumentEnvironmentVariables(invocation, semanticModel, filePath, spanStart);
			case "MapRoot":
				return AnalyzeMapRootInvocation(
					invocation,
					method,
					semanticModel,
					acc,
					parseOpts,
					isNamespaceRoot: IsInvocationInsideMapNamespaceConfigure(invocation)
				);
			case "MapAlias" or "MapShortcut":
				return AnalyzeMapAliasInvocation(invocation, method, semanticModel, acc);
			case "MapNamespace":
				return AnalyzeMapNamespaceInvocation(invocation, method, semanticModel, acc, parseOpts);
			default:
				return null;
		}
	}

	private static bool IsInvocationInsideMapNamespaceConfigure(InvocationExpressionSyntax invocation)
	{
		for (var n = invocation.Parent; n != null; n = n.Parent)
		{
			if (n is LambdaExpressionSyntax lambda && IsMapNamespaceConfigureLambda(lambda, out _))
				return true;
		}

		return false;
	}

	private static AIMapRootCommand? AnalyzeMapRootInvocation(
		InvocationExpressionSyntax invocation,
		IMethodSymbol method,
		SemanticModel semanticModel,
		DiagnosticAccumulator acc,
		CSharpParseOptions parseOpts,
		bool isNamespaceRoot
	)
	{
		if (GetArgument(invocation, method, "handler") is not { } handlerExpr)
			return null;
		CommandModel? command;
		if (handlerExpr is LambdaExpressionSyntax)
		{
			var node = new RegistryNode();
			TryExpandLambdaRootCommandAcc(semanticModel, invocation, handlerExpr, ImmutableArray<string>.Empty, node);
			command = node.RootCommand;
		}
		else
			command = ReadHandler(semanticModel, handlerExpr, acc) is { } handler
				? CommandModel.FromRootMethod(handler, parseOpts, ImmutableArray<string>.Empty, acc, invocation.GetLocation(), semanticModel.Compilation)
				: null;
		return command is null ? null : new AIMapRootCommand(invocation.SyntaxTree.FilePath, invocation.SpanStart, command, isNamespaceRoot);
	}

	/// <summary>The method a handler argument names. Null, and reported, when the generated code can't call it.</summary>
	private static IMethodSymbol? ReadHandler(SemanticModel semanticModel, ExpressionSyntax handlerExpr, DiagnosticAccumulator acc)
	{
		if (ResolveHandlerMethodForAnalyze(semanticModel, handlerExpr) is { } handler && IsCallable(semanticModel, handler))
			return handler;
		if (!IsForwarded(semanticModel, handlerExpr))
			acc.Add(HandlerMustBeMethod, handlerExpr.GetLocation());
		return null;
	}

	/// <summary>Whether generated code can call a method: not a local function, and not hidden in a private or file-local type.</summary>
	private static bool IsCallable(SemanticModel semanticModel, IMethodSymbol method)
	{
		if (
			method.MethodKind is MethodKind.LocalFunction or MethodKind.AnonymousFunction ||
			!semanticModel.Compilation.IsSymbolAccessibleWithin(method, semanticModel.Compilation.Assembly)
		)
			return false;
		for (var type = method.ContainingType; type is not null; type = type.ContainingType)
		{
			if (type.IsFileLocal)
				return false;
		}

		return true;
	}

	/// <summary>Resolves the method that a handler expression names. Null for anything else, such as a variable or a call that returns a delegate.</summary>
	private static IMethodSymbol? ResolveHandlerMethodForAnalyze(SemanticModel model, ExpressionSyntax handlerExpr)
	{
		if (handlerExpr is NameSyntax or MemberAccessExpressionSyntax && model.GetSymbolInfo(handlerExpr).Symbol is IMethodSymbol m)
			return m;

		var op = model.GetOperation(handlerExpr);
		while (op is IConversionOperation conv)
			op = conv.Operand;

		if (op is IMethodReferenceOperation directRef)
			return directRef.Method;
		if (op is IDelegateCreationOperation del && del.Target is IMethodReferenceOperation reference)
			return reference.Method;

		return null;
	}

	/// <remarks>
	/// A namespace that can't be registered comes back without a name: it still holds the span of its callback, so the
	/// registrations in there don't end up in the scope around it.
	/// </remarks>
	private static AIMapNamespace? AnalyzeMapNamespaceInvocation(
		InvocationExpressionSyntax invocation,
		IMethodSymbol method,
		SemanticModel semanticModel,
		DiagnosticAccumulator acc,
		CSharpParseOptions parseOpts
	)
	{
		INamedTypeSymbol? entryType = null;
		if (method.IsGenericMethod)
		{
			entryType = method.TypeArguments[0] as INamedTypeSymbol;
			if (entryType is null || entryType.TypeKind == TypeKind.Error)
				return null;
		}

		string? segmentName;
		var nameExpr = GetArgument(invocation, method, "name");
		if (nameExpr is not null)
		{
			if (IsForwarded(semanticModel, nameExpr))
				return null;
			segmentName = ReadName(invocation, method, "name", semanticModel, acc);
			if (
				segmentName is not null && entryType is not null && TryGetNamespaceSegmentAttribute(entryType, out var declared) &&
				!string.Equals(declared, segmentName, StringComparison.OrdinalIgnoreCase)
			)
				acc.Add(NamespaceSegmentConflict, nameExpr.GetLocation(), declared, segmentName);
		}
		else if (entryType is not null && (TryGetNamespaceSegmentAttribute(entryType, out var segment) || TryGetFirstCodeInTypeSummary(entryType, out segment)))
			segmentName = segment;
		else
		{
			segmentName = null;
			acc.Add(NamespaceSegmentUnresolved, GetNameLocation(invocation), entryType?.Name ?? "");
		}

		// The body of the callback identifies the registrations inside it.
		var (bodyStart, bodyEnd) = (-1, -1);
		if (GetArgument(invocation, method, "configure") is { } configure)
		{
			if (configure is LambdaExpressionSyntax lambda)
				(bodyStart, bodyEnd) = (lambda.Body.SpanStart, lambda.Body.Span.End);
			else if (IsForwarded(semanticModel, configure))
				return null;
			else
			{
				acc.Add(NamespaceCallbackNotLambda, configure.GetLocation());
				segmentName = null;
			}
		}

		var nsSummary = entryType is null ? ReadText(invocation, method, "description", semanticModel, acc) ?? "" : GetTypeListingSummaryOneLiner(entryType);
		var (summaryXml, remarksXml) = ("", "");
		RegistryNodeSnapshot? entryTypeSnapshot = null;
		if (segmentName is not null && entryType is not null)
		{
			var typeXml = entryType.GetDocumentationCommentXml();
			if (string.IsNullOrWhiteSpace(typeXml))
				typeXml = TryExtractFullDocumentationFromTypeTrivia(entryType);
			(summaryXml, remarksXml) = Documentation.GetTypeDocumentation(typeXml);

			// The type's own methods and nested classes.
			var entryNode = new RegistryNode();
			ExpandTypeRegistrationAcc(
				acc,
				invocation.GetLocation(),
				entryType,
				ImmutableArray<string>.Empty,
				mergeOuterTypeSegment: true,
				entryNode,
				parseOpts,
				semanticModel.Compilation
			);
			entryTypeSnapshot = BuildRegistryNodeSnapshot(entryNode);
		}

		var (hideInHelp, hideInSchema) = entryType is not null ? GetHiddenFlags(entryType) : (false, false);
		return new AIMapNamespace(
			invocation.SyntaxTree.FilePath,
			invocation.SpanStart,
			segmentName,
			bodyStart,
			bodyEnd,
			entryType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
			IsArglessSegment: nameExpr is null,
			nsSummary,
			summaryXml,
			remarksXml,
			HasEntryType: entryType is not null,
			entryTypeSnapshot,
			NsIsHiddenFromHelp: hideInHelp,
			NsIsHiddenFromSchema: hideInSchema
		);
	}

	/// <summary>Recursively expands type registration using DiagnosticAccumulator (for Select-step analysis).</summary>
	private static void ExpandTypeRegistrationAcc(
		DiagnosticAccumulator acc,
		Location location,
		INamedTypeSymbol type,
		ImmutableArray<string> routePrefix,
		bool mergeOuterTypeSegment,
		RegistryNode attachTo,
		CSharpParseOptions parseOpts,
		Compilation? compilation
	)
	{
		if (mergeOuterTypeSegment)
		{
			AddMethodsFromTypeAcc(acc, location, type, routePrefix, attachTo, parseOpts, compilation);
		}
		else
		{
			var seg = Naming.ToTypeSegmentName(type.Name);
			var wrapper = new RegistryNode();
			var outerPrefix = AppendSegment(routePrefix, seg);
			ExpandTypeRegistrationAcc(acc, location, type, outerPrefix, mergeOuterTypeSegment: true, wrapper, parseOpts, compilation);
			var (_typeHideHelp, _typeHideSchema) = GetHiddenFlags(type);
			attachTo.Children.Add(new RegistryNode.NamedCommandNamespaceChild
			{
				Segment = seg,
				Node = wrapper,
				SummaryOneLiner = GetTypeListingSummaryOneLiner(type),
				Location = location,
				IsHidden = _typeHideHelp,
				IsHiddenInSchema = _typeHideSchema
			});
		}
	}

	/// <summary>Converts a RegistryNode to a symbol-free RegistryNodeSnapshot.</summary>
	private static RegistryNodeSnapshot BuildRegistryNodeSnapshot(RegistryNode node)
	{
		var children = ImmutableArray.CreateBuilder<ChildNamespaceSnapshot>(node.Children.Count);
		foreach (var ch in node.Children)
			children.Add(new ChildNamespaceSnapshot(ch.Segment, BuildRegistryNodeSnapshot(ch.Node), ch.SummaryOneLiner, ch.IsHidden, ch.IsHiddenInSchema));
		return new RegistryNodeSnapshot(
			node.RootCommand,
			node.Commands.ToImmutableArray(),
			children.ToImmutable(),
			node.SummaryInnerXml,
			node.RemarksInnerXml,
			AliasCommand: node.RootAlias
		);
	}

	// ─────────────────────────────────────────────────────────────────────────────

	/// <summary>
	/// Overload that builds the emit model from pre-analyzed (symbol-free) invocations — used by the truly incremental pipeline.
	/// </summary>
	private static bool TryBuildAppEmitModel(DiagnosticSink context, ImmutableArray<AnalyzedInvocation> allAnalyzed, out AppEmitModel? model)
	{
		model = null;

		var sorted = allAnalyzed.OrderBy(a => a.FilePath, StringComparer.Ordinal).ThenBy(a => a.SpanStart).ToList();

		// Identify root-level invocations: those NOT contained inside any AIMapNamespace lambda body.
		var rootAnalyzed = new List<AnalyzedInvocation>();
		foreach (var ai in sorted)
		{
			if (!IsInsideAnyMapNamespaceLambda(ai, sorted))
				rootAnalyzed.Add(ai);
		}

		var app = new AppEmitModel();

		// Collect global middleware from root UseMiddleware invocations.
		var mwBuilder = ImmutableArray.CreateBuilder<GlobalMiddlewareRegistration>();
		foreach (var ai in rootAnalyzed)
		{
			if (ai is AIUseMiddleware { Registration: { TypeFq: { Length: > 0 } } reg })
				mwBuilder.Add(reg);
			else if (ai is AIUseMiddleware { Registration: { TypeFq: "" } })
				context.ReportDiagnostic(DiagnosticInfo.Create(UseMiddlewareDelegateNotSupported, ai.Span.ToLocation()));
		}
		app.GlobalMiddleware = mwBuilder.ToImmutable();

		foreach (var ai in rootAnalyzed)
		{
			if (ai is AIUseCliDescription { Description: var desc } && !string.IsNullOrWhiteSpace(desc))
			{
				app.RootSummary = desc;
				break;
			}
		}

		foreach (var ai in rootAnalyzed)
		{
			if (ai is AIDocumentEnvironmentVariables { Variables: var vars, ConfigFiles: var cfgs })
			{
				if (!vars.IsDefaultOrEmpty)
					app.EnvironmentVars = vars;
				if (!cfgs.IsDefaultOrEmpty)
					app.ConfigFiles = cfgs;
				break;
			}
		}

		foreach (var ai in rootAnalyzed)
		{
			if (ai is AIUseSchemaVersion { Version: var v } && !string.IsNullOrWhiteSpace(v))
			{
				app.SchemaVersionOverride = v;
				break;
			}
		}

		foreach (var ai in rootAnalyzed)
		{
			if (ai is AIUseEnvironmentPrefix { Prefix: var prefix } && !string.IsNullOrWhiteSpace(prefix))
			{
				app.EnvironmentPrefix = prefix;
				break;
			}
		}

		ProcessAnalyzedInvocationsForNode(context, sorted, rootAnalyzed, app.Root, ImmutableArray<string>.Empty, app, isRoot: true);

		if (!string.IsNullOrWhiteSpace(app.RootSummary) && app.Root.RootCommand is not null)
		{
			var description = rootAnalyzed.OfType<AIUseCliDescription>().First();
			context.ReportDiagnostic(DiagnosticInfo.Create(UseCliDescriptionConflictsWithMapRoot, description.Span.ToLocation()));
		}

		ValidateCommandNamespaceOptionsChain(context, app.Root, parentEffectiveOptionsMetadataName: app.GlobalOptionsModel?.TypeMetadataName);
		if (!ValidateNamespaceNames(context, app.Root))
			return false;

		// OptionsModels are already set from AIUseGlobalOptions / AIUseNamespaceOptions via ProcessAnalyzedInvocationsForNode.

		var commands = ImmutableArray.CreateBuilder<CommandModel>();
		CollectCommands(context, app.Root, new HashSet<string>(StringComparer.OrdinalIgnoreCase), commands);
		model = app;
		if (commands.Count == 0)
			return false;

		app.AllCommands = commands.ToImmutable();
		BuildAliases(context, app, sorted);
		// GlobalOptionsModel is set during ProcessAnalyzedInvocationsForNode.

		// Pre-compute injection chains once per command; reused by validation, FixOptionsParamsInCommands, EmitOptionsBinding, and emit.
		// [NoOptionsInjection] only suppresses handler parameters and AGH0021 — globals/namespaced flags must still splice as OptionsInjected
		// for short/long parsing and static-field reconstruction after the route segment.
		app.InjectionChains = app.AllCommands.ToImmutableDictionary(
			cmd => cmd.RunMethodName,
			cmd => BuildOptionsInjectionChain(app.GlobalOptionsModel, GetNamespaceOptions(app, cmd.RoutePrefix)),
			StringComparer.Ordinal
		);

		ValidateCommandOptionsInjection(context, app);
		FixOptionsParamsInCommands(app);
		ValidateDuplicateShortOptionLetters(context, app);
		ValidateUnionFlagsAgainstScopedOptions(context, app);

		return true;
	}

	/// <summary>Determines if a given AnalyzedInvocation is positionally inside any AIMapNamespace lambda body.</summary>
	private static bool IsInsideAnyMapNamespaceLambda(AnalyzedInvocation ai, List<AnalyzedInvocation> all)
	{
		foreach (var other in all)
		{
			if (other is not AIMapNamespace ns)
				continue;
			if (ns.LambdaBodyStart < 0 || ns.LambdaBodyEnd < 0)
				continue;
			if (!string.Equals(ns.FilePath, ai.FilePath, StringComparison.Ordinal))
				continue;
			// Inclusive lower bound: for expression-bodied lambdas (e.g. g => g.MapNamespace(...)),
			// the nested invocation's SpanStart equals the lambda body's SpanStart and must count as inside.
			if (ai.SpanStart >= ns.LambdaBodyStart && ai.SpanStart < ns.LambdaBodyEnd)
				return true;
		}
		return false;
	}

	/// <summary>Builds the registry tree from pre-analyzed invocations for a given node scope.</summary>
	private static void ProcessAnalyzedInvocationsForNode(
		DiagnosticSink context,
		List<AnalyzedInvocation> allAnalyzed,
		List<AnalyzedInvocation> nodeInvocations,
		RegistryNode node,
		ImmutableArray<string> currentPath,
		AppEmitModel app,
		bool isRoot
	)
	{
		foreach (var ai in nodeInvocations)
		{
			switch (ai)
			{
				case AIUseGlobalOptions g when isRoot:
					app.GlobalOptionsModel = g.Model;
					break;
				case AIUseGlobalOptions when !isRoot:
					context.ReportDiagnostic(DiagnosticInfo.Create(CommandNamespaceOptionsRequiresParent, ai.Span.ToLocation(), "T"));
					break;
				case AIUseNamespaceOptions ns when !isRoot:
					node.CommandNamespaceOptionsModel = ns.Model;
					node.CommandNamespaceOptionsLocation = ns.Span.ToLocation();
					break;
				case AIUseNamespaceOptions when isRoot:
					context.ReportDiagnostic(DiagnosticInfo.Create(CommandNamespaceOptionsRequiresParent, ai.Span.ToLocation(), "T"));
					break;
				case AIMapCommand { TypeSnapshot: { } typeSnap }:
					{
						// Map<T> always hoists: merge the snapshot's commands directly into the current node.
						if (typeSnap.RootCommand is { } snapRc && (node.RootCommand ?? node.RootAlias) is not null)
							context.ReportDiagnostic(DiagnosticInfo.Create(DuplicateRootCommand, snapRc.HandlerSpanInfo.ToLocation()));
						ApplyRegistryNodeSnapshot(typeSnap, node, currentPath);
						ReportNames(context, typeSnap, isRoot);
						break;
					}
				case AIMapAndRootAlias alias:
					{
						if (node.RootAlias is not null || node.RootCommand is not null)
						{
							context.ReportDiagnostic(DiagnosticInfo.Create(DuplicateRootCommand, ai.Span.ToLocation()));
							break;
						}
						ApplyRegistryNodeSnapshot(alias.TypeSnapshot, node, currentPath);
						ReportNames(context, alias.TypeSnapshot, isRoot);
						break;
					}
				case AIMapCommand ac:
					foreach (var cmd in ac.Commands)
					{
						// Re-prefix with the current path (commands were analyzed with empty prefix).
						var prefixed = cmd with
						{
							RoutePrefix = currentPath,
							RunMethodName = currentPath.IsDefaultOrEmpty ? cmd.RunMethodName : CommandModel.BuildRunMethodName(currentPath, cmd.CommandName),
							UsageHints = cmd.UsageHints,
							HandlerSpanInfo = cmd.IsLambda ? ai.Span : cmd.HandlerSpanInfo
						};
						ReportName(context, cmd.CommandName, isRoot, ai.Span);
						if (cmd.IsRootDefault)
							node.RootCommand = prefixed;
						else
							node.Commands.Add(prefixed);
					}
					break;
				case AIMapRootCommand rc when isRoot && rc.IsNamespaceRoot:
					context.ReportDiagnostic(DiagnosticInfo.Create(AddNamespaceRootCommandOnlyInNamespace, ai.Span.ToLocation()));
					break;
				case AIMapRootCommand rc when !isRoot && !rc.IsNamespaceRoot:
					context.ReportDiagnostic(DiagnosticInfo.Create(AddRootCommandOnlyAtAppRoot, ai.Span.ToLocation()));
					break;
				case AIMapRootCommand rc:
					{
						if ((node.RootCommand ?? node.RootAlias) is not null)
						{
							context.ReportDiagnostic(DiagnosticInfo.Create(DuplicateRootCommand, ai.Span.ToLocation()));
							break;
						}
						// Re-prefix with current path.
						var prefixedRoot = rc.Cmd with
						{
							RoutePrefix = currentPath,
							RunMethodName = CommandModel.BuildRootDefaultRunMethodName(currentPath),
							HandlerSpanInfo = rc.Cmd.IsLambda ? ai.Span : rc.Cmd.HandlerSpanInfo
						};
						node.RootCommand = prefixedRoot;
						break;
					}
				case AIUseMiddleware:
					// Handled at root level for global middleware (done before this method is called).
					break;
				case AIMapNamespace { SegmentName: { } segment } ns:
					ReportName(context, segment, isRoot, ai.Span);
					ProcessAnalyzedMapNamespace(context, allAnalyzed, ns, segment, node, currentPath, app);
					break;
			}
		}
	}

	private static void ProcessAnalyzedMapNamespace(
		DiagnosticSink context,
		List<AnalyzedInvocation> allAnalyzed,
		AIMapNamespace ns,
		string segment,
		RegistryNode parentNode,
		ImmutableArray<string> parentPath,
		AppEmitModel app
	)
	{
		var childNode = new RegistryNode();
		var childPath = AppendSegment(parentPath, segment);

		// Find child invocations positionally.
		var childInvocations = new List<AnalyzedInvocation>();
		if (ns.LambdaBodyStart >= 0 && ns.LambdaBodyEnd >= 0)
		{
			foreach (var other in allAnalyzed)
			{
				if (!string.Equals(other.FilePath, ns.FilePath, StringComparison.Ordinal))
					continue;
				if (other.SpanStart < ns.LambdaBodyStart || other.SpanStart >= ns.LambdaBodyEnd)
					continue;
				// Skip invocations that are nested inside a deeper lambda (not direct children).
				if (IsInsideAnyNestedMapNamespaceLambda(other, allAnalyzed, ns))
					continue;
				childInvocations.Add(other);
			}
			childInvocations.Sort((a, b) =>
			{
				var c = string.CompareOrdinal(a.FilePath, b.FilePath);
				return c != 0 ? c : a.SpanStart.CompareTo(b.SpanStart);
			});
		}

		// If we have a namespace entry type (AddNamespace<T>), apply its pre-computed snapshot.
		if (ns.EntryTypeSnapshot is { } snap)
		{
			ApplyRegistryNodeSnapshot(snap, childNode, childPath);
			ReportNames(context, snap, isRoot: false);
			childNode.SummaryInnerXml = ns.NsSummaryInnerXml;
			childNode.RemarksInnerXml = ns.NsRemarksInnerXml;
		}

		// Register argless segment codegen.
		if (ns.IsArglessSegment && ns.EntryTypeFq is { Length: > 0 } arglessFq)
		{
			foreach (var existing in app.ArglessNamespaceCodegen)
			{
				if (string.Equals(existing.TypeFq, arglessFq, StringComparison.Ordinal))
					goto skipArglessAdd;
			}
			app.ArglessNamespaceCodegen.Add(new ArglessNamespaceCodegenEntry(arglessFq, segment));
		skipArglessAdd:
			;
		}

		ProcessAnalyzedInvocationsForNode(context, allAnalyzed, childInvocations, childNode, childPath, app, isRoot: false);

		if (IsRegistryNodeVacuous(childNode))
			context.ReportDiagnostic(DiagnosticInfo.Create(VacuousNamespace, ns.Span.ToLocation()));

		parentNode.Children.Add(new RegistryNode.NamedCommandNamespaceChild
		{
			Segment = segment,
			Node = childNode,
			SummaryOneLiner = ns.NsSummary,
			Location = ns.Span.ToLocation(),
			IsHidden = ns.NsIsHiddenFromHelp,
			IsHiddenInSchema = ns.NsIsHiddenFromSchema
		});
	}

	/// <summary>Checks if an invocation is inside a nested AddNamespace lambda that is itself inside ns.</summary>
	private static bool IsInsideAnyNestedMapNamespaceLambda(AnalyzedInvocation ai, List<AnalyzedInvocation> all, AIMapNamespace parent)
	{
		foreach (var other in all)
		{
			if (other is not AIMapNamespace nested)
				continue;
			if (ReferenceEquals(nested, parent))
				continue;
			if (nested.LambdaBodyStart < 0 || nested.LambdaBodyEnd < 0)
				continue;
			if (!string.Equals(nested.FilePath, ai.FilePath, StringComparison.Ordinal))
				continue;
			// nested must itself be inside parent (inclusive lower bound for expression-bodied lambdas).
			if (nested.SpanStart < parent.LambdaBodyStart || nested.SpanStart >= parent.LambdaBodyEnd)
				continue;
			// ai must be inside nested
			if (ai.SpanStart >= nested.LambdaBodyStart && ai.SpanStart < nested.LambdaBodyEnd)
				return true;
		}
		return false;
	}

	/// <summary>Applies a pre-computed RegistryNodeSnapshot to a live RegistryNode (re-prefixing commands).</summary>
	private static void ApplyRegistryNodeSnapshot(RegistryNodeSnapshot snap, RegistryNode target, ImmutableArray<string> path)
	{
		if (snap.RootCommand is { } rc)
		{
			var prefixed = rc with { RoutePrefix = path, RunMethodName = CommandModel.BuildRootDefaultRunMethodName(path) };
			// Only set if not already set by an explicit AddNamespaceRootCommand in the lambda body.
			target.RootCommand ??= prefixed;
		}
		CommandModel? prefixedAlias = null;
		foreach (var cmd in snap.Commands)
		{
			var prefixed = cmd with { RoutePrefix = path, RunMethodName = CommandModel.BuildRunMethodName(path, cmd.CommandName) };
			target.Commands.Add(prefixed);
			// Track the re-prefixed alias if this command was designated as the alias target.
			if (snap.AliasCommand is not null && cmd.CommandName == snap.AliasCommand.CommandName)
				prefixedAlias = prefixed;
		}
		if (prefixedAlias is not null)
			target.RootAlias ??= prefixedAlias;
		foreach (var childSnap in snap.Children)
		{
			var childPath = AppendSegment(path, childSnap.Segment);
			var childNode = new RegistryNode();
			childNode.SummaryInnerXml = childSnap.Node.SummaryInnerXml;
			childNode.RemarksInnerXml = childSnap.Node.RemarksInnerXml;
			ApplyRegistryNodeSnapshot(childSnap.Node, childNode, childPath);
			target.Children.Add(new RegistryNode.NamedCommandNamespaceChild
			{
				Segment = childSnap.Segment,
				Node = childNode,
				SummaryOneLiner = childSnap.SummaryOneLiner,
				Location = Location.None,
				IsHidden = childSnap.IsHidden,
				IsHiddenInSchema = childSnap.IsHiddenInSchema
			});
		}
	}

	private static void ValidateCommandNamespaceOptionsChain(DiagnosticSink context, RegistryNode node, string? parentEffectiveOptionsMetadataName)
	{
		var nsModel = node.CommandNamespaceOptionsModel;
		if (nsModel is not null)
		{
			if (parentEffectiveOptionsMetadataName is null)
			{
				context.ReportDiagnostic(
					DiagnosticInfo.Create(
						CommandNamespaceOptionsRequiresParent,
						node.CommandNamespaceOptionsLocation ?? Location.None,
						GetShortTypeName(nsModel.TypeMetadataName)
					)
				);
			}
			else if (
				nsModel.TypeMetadataName != parentEffectiveOptionsMetadataName && !nsModel.AllBaseTypeMetadataNames.Contains(parentEffectiveOptionsMetadataName)
			)
			{
				context.ReportDiagnostic(
					DiagnosticInfo.Create(
						CommandNamespaceOptionsMustExtendParent,
						node.CommandNamespaceOptionsLocation ?? Location.None,
						GetShortTypeName(nsModel.TypeMetadataName),
						GetShortTypeName(parentEffectiveOptionsMetadataName)
					)
				);
			}
		}

		var nextParent = nsModel?.TypeMetadataName ?? parentEffectiveOptionsMetadataName;
		foreach (var child in node.Children)
			ValidateCommandNamespaceOptionsChain(context, child.Node, nextParent);
	}

	private static string GetShortTypeName(string metadataName)
	{
		var dot = metadataName.LastIndexOf('.');
		return dot >= 0 ? metadataName.Substring(dot + 1) : metadataName;
	}

	/// <summary>False when the generated code wouldn't compile, because a namespace has the name of another one or of a command next to it.</summary>
	private static bool ValidateNamespaceNames(DiagnosticSink context, RegistryNode node)
	{
		var seen = new Dictionary<string, string>(StringComparer.Ordinal);
		var ok = true;
		foreach (var child in node.Children)
		{
			if (node.Commands.Any(c => string.Equals(c.CommandName, child.Segment, StringComparison.OrdinalIgnoreCase)))
			{
				context.ReportDiagnostic(DiagnosticInfo.Create(CommandAndNamespaceSameName, child.Location, child.Segment));
				ok = false;
			}

			var sanitized = Naming.SanitizeIdentifier(child.Segment);
			if (seen.TryGetValue(sanitized, out var first))
			{
				context.ReportDiagnostic(DiagnosticInfo.Create(NamespaceSegmentSanitizationCollision, child.Location, first, child.Segment, sanitized));
				ok = false;
			}
			else
			{
				seen[sanitized] = child.Segment;
			}
		}
		foreach (var child in node.Children)
		{
			if (!ValidateNamespaceNames(context, child.Node))
				ok = false;
		}
		return ok;
	}

	/// <summary>Reports the names of the commands that <paramref name="snap"/> adds to a scope.</summary>
	private static void ReportNames(DiagnosticSink context, RegistryNodeSnapshot snap, bool isRoot)
	{
		foreach (var command in snap.Commands)
			ReportName(context, command.CommandName, isRoot, command.HandlerSpanInfo);
	}

	/// <summary>Reports a command, namespace or alias name that can't be used, or is hard to type.</summary>
	private static void ReportName(DiagnosticSink context, string name, bool isRoot, SourceSpanInfo span)
	{
		if (
			name is "--help" or "-h" or RootDefaultInternalCommandName ||
			(isRoot && name is "--version" or "__schema" or "__complete" or "__completion" or "__powershell-module")
		)
			context.ReportDiagnostic(DiagnosticInfo.Create(ReservedCommandName, span.ToLocation(), name));
		else if (name[0] == '-')
			context.ReportDiagnostic(DiagnosticInfo.Create(UnusualName, span.ToLocation(), name, "starts with '-', so it looks like a flag"));
		else if (name.Any(char.IsWhiteSpace))
			context.ReportDiagnostic(
				DiagnosticInfo.Create(
					UnusualName,
					span.ToLocation(),
					name,
					"has a space, so it only matches in quotes. Use MapNamespace for a path of several words"
				)
			);
	}

	/// <summary>
	/// AGH0021: every non-lambda command must inject its most specific applicable options type
	/// (global or namespace-scoped) as a method parameter or constructor parameter.
	/// </summary>
	private static void ValidateCommandOptionsInjection(DiagnosticSink context, AppEmitModel app)
	{
		foreach (var cmd in app.AllCommands)
		{
			if (cmd.IsLambda || cmd.HandlerParamTypes.IsDefaultOrEmpty && !cmd.RequiresInstance)
				continue;
			if (cmd.HandlerHasNoOptionsInjection)
				continue;

			// Most specific required options type = last entry in the injection chain.
			var chain = app.InjectionChains.TryGetValue(cmd.RunMethodName, out var precomputed)
				? precomputed
				: BuildOptionsInjectionChain(app.GlobalOptionsModel, GetNamespaceOptions(app, cmd.RoutePrefix));
			if (chain.IsEmpty)
				continue;
			var (requiredTypeFq, requiredMetaName, requiredBaseNames, _, _, _) = chain[chain.Length - 1];

			// Check method parameters first.
			var injected = false;
			foreach (var mp in cmd.HandlerParamTypes)
			{
				// mp.TypeMetadataName == requiredMetaName: exact match
				// mp.TypeAllBaseTypeMetadataNames.Contains(requiredMetaName): mp's type is a subclass of the required type
				if (mp.TypeMetadataName == requiredMetaName || mp.TypeAllBaseTypeMetadataNames.Contains(requiredMetaName))
				{
					injected = true;
					break;
				}
			}

			// For instance methods, also accept injection via constructor.
			if (!injected && cmd.RequiresInstance)
			{
				foreach (var cp in cmd.ContainingTypeCtorParams)
				{
					if (cp.TypeMetadataName == requiredMetaName || requiredBaseNames.Contains(cp.TypeMetadataName))
					{
						injected = true;
						break;
					}
				}
			}

			if (!injected)
			{
				context.ReportDiagnostic(
					DiagnosticInfo.Create(CommandMustInjectOptions, cmd.HandlerSpanInfo.ToLocation(), cmd.MethodName, requiredMetaName)
				); // use pre-computed metadata name instead of ToDisplayString
			}
		}
	}

	/// <summary>
	/// Returns the ordered chain of options entries (global → most-specific namespace) for injection into a command.
	/// Walks the registry tree directly so namespace options types with zero own members are still included.
	/// Each entry carries the name of the local variable that a command runner binds it to.
	/// All fields are symbol-free (strings / pre-computed ParameterModel arrays).
	/// </summary>
	private static ImmutableArray<(string TypeFq, string TypeMetadataName, ImmutableArray<string> AllBaseTypeMetadataNames, string LocalVarName, ImmutableArray<ParameterModel> FlatMembers, ImmutableArray<string>? BestCtorParamOrder)> BuildOptionsInjectionChain(
		OptionsTypeModel? globalOptions,
		IEnumerable<NamespaceOptions> namespaceOptions
	)
	{
		var result = ImmutableArray.CreateBuilder<(string, string, ImmutableArray<string>, string, ImmutableArray<ParameterModel>, ImmutableArray<string>?)>();
		if (globalOptions is not null)
			Add(globalOptions);
		foreach (var options in namespaceOptions)
		{
			// The same type in an outer scope is the same options.
			for (var i = result.Count - 1; i >= 0; i--)
			{
				if (result[i].Item1 == options.Model.TypeFq)
					result.RemoveAt(i);
			}

			Add(options.Model);
		}

		return result.ToImmutable();

		void Add(OptionsTypeModel options) =>
			result.Add(
				(options.TypeFq, options.TypeMetadataName, options.AllBaseTypeMetadataNames, OptionsLocalVarNameFq(
					options.TypeFq
				), options.FlattenedMembers, options.BestCtorParamOrder)
			);
	}

	/// <summary>
	/// Removes options-type parameters from each command's <see cref="CommandModel.Parameters"/> so the
	/// flag-parsing codegen ignores them. They are bound separately and passed in <see cref="EmitInvocation"/>.
	/// </summary>
	private static void FixOptionsParamsInCommands(AppEmitModel app)
	{
		var updated = ImmutableArray.CreateBuilder<CommandModel>(app.AllCommands.Length);
		foreach (var cmd in app.AllCommands)
		{
			// Lambdas have no reconstructed options-instance surface; globals still participate via leading prefetch only when applicable.
			if (cmd.IsLambda)
			{
				updated.Add(cmd);
				continue;
			}

			var injChain = app.InjectionChains.TryGetValue(cmd.RunMethodName, out var precomputed2)
				? precomputed2
				: BuildOptionsInjectionChain(app.GlobalOptionsModel, GetNamespaceOptions(app, cmd.RoutePrefix));
			if (injChain.IsEmpty)
			{
				updated.Add(cmd);
				continue;
			}

			// Remove original options-type params; replace with OptionsInjected entries for each flattened
			// member so bool-switch / short-opt / canon-name machinery still recognises those flags.
			var filtered = cmd
				.Parameters
				.Where(p =>
				{
					if (p.AsParametersOwnerParamName is not null)
						return true;
					var handlerParam = cmd.HandlerParamTypes.FirstOrDefault(mp => mp.Name == p.SymbolName);
					if (handlerParam is null)
						return true;
					// Keep the param only if its type is NOT the options type and NOT a subclass of it.
					// handlerParam.TypeAllBaseTypeMetadataNames.Contains(o.TypeMetadataName) = param's type inherits from the options type.
					return !injChain.Any(
						o => o.TypeMetadataName == handlerParam.TypeMetadataName || handlerParam.TypeAllBaseTypeMetadataNames.Contains(o.TypeMetadataName)
					);
				})
				.ToList();

			// Add flattened options members as OptionsInjected so the flag parser handles them correctly.
			// Pre-seed with CLI names already present (e.g. from [AsParameters] expansion) to avoid duplicates.
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var p in filtered)
				if (p.Kind == ParameterKind.Flag)
					seen.Add(p.CliLongName);

			foreach (var (_, _, _, _, flatMembers, _) in injChain)
			{
				foreach (var m in flatMembers)
				{
					if (m.Kind != ParameterKind.Flag)
						continue;
					if (!seen.Add(m.CliLongName))
						continue; // dedup inherited members
								  // Create an OptionsInjected entry — only flag-recognition fields matter here.
					filtered.Add(m with { Kind = ParameterKind.OptionsInjected });
				}
			}

			var newParams = filtered.ToImmutableArray();
			updated.Add(cmd with
			{
				Parameters = newParams,
				// Rebuild usage hints now that options params are stripped.
				UsageHints = UsageSynopsis.Build(newParams)
			});
		}

		app.AllCommands = updated.ToImmutable();

		// Also update RootCommand references in RegistryNodes so help printers see the fixed parameters.
		var fixedById = new Dictionary<string, CommandModel>(StringComparer.Ordinal);
		foreach (var cmd in app.AllCommands)
			fixedById[cmd.RunMethodName] = cmd;
		UpdateRegistryNodeRootCommands(app.Root, fixedById);
	}

	private static void UpdateRegistryNodeRootCommands(RegistryNode node, Dictionary<string, CommandModel> fixedById)
	{
		if (node.RootCommand is not null && fixedById.TryGetValue(node.RootCommand.RunMethodName, out var fixedRoot))
			node.RootCommand = fixedRoot;
		if (node.RootAlias is not null && fixedById.TryGetValue(node.RootAlias.RunMethodName, out var fixedAlias))
			node.RootAlias = fixedAlias;
		// node.Commands is read by schema emission — fix it too so injected options params are stripped from schema output
		for (var i = 0; i < node.Commands.Count; i++)
		{
			if (fixedById.TryGetValue(node.Commands[i].RunMethodName, out var fixedCmd))
				node.Commands[i] = fixedCmd;
		}
		foreach (var child in node.Children)
			UpdateRegistryNodeRootCommands(child.Node, fixedById);
	}

	/// <summary>Collects the commands of a scope and those below it, and removes the ones whose name is taken.</summary>
	private static void CollectCommands(DiagnosticSink context, RegistryNode node, HashSet<string> taken, ImmutableArray<CommandModel>.Builder commands)
	{
		if (node.RootCommand is { } rc)
			TryAdd(rc);
		node.Commands.RemoveAll(c => !TryAdd(c));
		foreach (var child in node.Children)
			CollectCommands(context, child.Node, taken, commands);

		bool TryAdd(CommandModel command)
		{
			if (!taken.Add(string.Join("/", command.RoutePrefix) + "/" + command.CommandName))
			{
				context.ReportDiagnostic(DiagnosticInfo.Create(DuplicateCommandName, command.HandlerSpanInfo.ToLocation(), command.CommandName));
				return false;
			}

			commands.Add(command);
			return true;
		}
	}

	private static bool TryGetNamespaceSegmentAttribute(INamedTypeSymbol type, out string segment)
	{
		segment = "";
		foreach (var ad in type.GetAttributes())
		{
			if (ad.AttributeClass?.Name != "NamespaceSegmentAttribute" || ad.AttributeClass.ContainingNamespace?.ToDisplayString() != "Nullean.Argh")
				continue;
			if (ad.ConstructorArguments.Length > 0 && ad.ConstructorArguments[0].Value is string s && !string.IsNullOrWhiteSpace(s))
			{
				segment = s;
				return true;
			}
		}

		return false;
	}

	private static bool TryGetFirstCodeInTypeSummary(INamedTypeSymbol type, out string code)
	{
		code = "";
		var xml = type.GetDocumentationCommentXml();
		if (string.IsNullOrWhiteSpace(xml))
			return false;
		try
		{
			var doc = XDocument.Parse("<root>" + xml + "</root>", LoadOptions.PreserveWhitespace);
			var root = doc.Root;
			var sum = root?.Descendants().FirstOrDefault(e => e.Name.LocalName == "summary");
			var c = sum?.Descendants().FirstOrDefault(e => e.Name.LocalName == "c");
			if (c is null || string.IsNullOrWhiteSpace(c.Value))
				return false;
			code = c.Value.Trim();
			return IdentifierSegmentPattern.IsMatch(code);
		}
		catch
		{
			return false;
		}
	}

	private static bool IsRegistryNodeVacuous(RegistryNode node) => node.RootCommand is null && node.Commands.Count == 0 && node.Children.Count == 0;

	private static bool IsMapNamespaceConfigureLambda(LambdaExpressionSyntax lambda, out InvocationExpressionSyntax addNamespaceInv)
	{
		addNamespaceInv = null!;
		if (lambda.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax al })
			return false;
		if (al.Parent is not InvocationExpressionSyntax inv)
			return false;
		if (inv.Expression is not MemberAccessExpressionSyntax ma || ma.Name is not SimpleNameSyntax sns || sns.Identifier.Text != "MapNamespace")
			return false;
		var last = al.Arguments.Count - 1;
		if (last < 0 || !ReferenceEquals(al.Arguments[last].Expression, lambda))
			return false;
		addNamespaceInv = inv;
		return true;
	}

	/// <summary>
	/// Synthesizes the fully-qualified BCL delegate type (<c>System.Func&lt;...&gt;</c> / <c>System.Action&lt;...&gt;</c>)
	/// that the C# compiler infers as the "natural type" for a lambda with this signature. Used instead of reading the
	/// converted-to type off the enclosing <see cref="IConversionOperation"/>, because when a lambda is passed to a
	/// <c>Delegate</c>-typed parameter (e.g. <c>Map(string, Delegate)</c>) that conversion's <c>Type</c> is
	/// <c>System.Delegate</c> itself, not the lambda's actual runtime delegate type.
	/// </summary>
	private static string? BuildNaturalDelegateTypeFq(IMethodSymbol invokeMethod)
	{
		if (invokeMethod.Parameters.Length > 16)
			return null; // Func<>/Action<> top out at 16 parameters; fall back to Delegate.

		foreach (var p in invokeMethod.Parameters)
			if (p.RefKind != RefKind.None)
				return null; // ref/out/in params have no Func<>/Action<> natural type; fall back to Delegate.

		var paramFqs = new string[invokeMethod.Parameters.Length];
		for (var i = 0; i < invokeMethod.Parameters.Length; i++)
			paramFqs[i] = invokeMethod.Parameters[i].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

		if (invokeMethod.ReturnsVoid)
		{
			return paramFqs.Length == 0 ? "global::System.Action" : $"global::System.Action<{string.Join(", ", paramFqs)}>";
		}

		var retFq = invokeMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		var allArgs = paramFqs.Length == 0 ? retFq : string.Join(", ", paramFqs) + ", " + retFq;
		return $"global::System.Func<{allArgs}>";
	}

	/// <summary>Select-step (no SourceProductionContext) variant of <see cref="TryExpandLambdaDelegate"/>.</summary>
	private static void TryExpandLambdaDelegateAcc(
		SemanticModel model,
		InvocationExpressionSyntax invocation,
		ExpressionSyntax handlerExpr,
		string commandName,
		ImmutableArray<string> routePrefix,
		RegistryNode targetNode
	) => TryExpandLambdaDelegate(null, model, invocation, handlerExpr, commandName, routePrefix, targetNode);

	private static void TryExpandLambdaDelegate(
		SourceProductionContext? context,
		SemanticModel model,
		InvocationExpressionSyntax invocation,
		ExpressionSyntax handlerExpr,
		string commandName,
		ImmutableArray<string> routePrefix,
		RegistryNode targetNode
	)
	{
		// Get the converted delegate type via type info (the lambda is implicitly converted to Delegate)
		var op = model.GetOperation(handlerExpr);
		// Unwrap conversions
		while (op is IConversionOperation conv)
			op = conv.Operand;

		IMethodSymbol? invokeMethod = null;

		if (op is IAnonymousFunctionOperation anonFunc)
			invokeMethod = anonFunc.Symbol;

		if (invokeMethod is null)
			return;

		// Build the storage key: "namespace/name" for nested, "name" for root
		var storageKey = routePrefix.IsDefaultOrEmpty ? commandName : string.Join("/", routePrefix) + "/" + commandName;

		// Get the FQ delegate type string for casting at runtime. Synthesized from the lambda's own signature
		// rather than the enclosing conversion's Type, which — since the target parameter is `Delegate` — would
		// otherwise resolve to `System.Delegate` itself and force a reflection-based DynamicInvoke fallback that
		// silently discards the handler's return value (see BuildNaturalDelegateTypeFq).
		var delegateFq = BuildNaturalDelegateTypeFq(invokeMethod) ?? "global::System.Delegate";

		var parseOpts = invocation.SyntaxTree.Options as CSharpParseOptions ?? CSharpParseOptions.Default;

		// Build parameter models from the lambda's method symbol
		var paramBuilder = ImmutableArray.CreateBuilder<ParameterModel>();
		foreach (var p in invokeMethod.Parameters)
		{
			paramBuilder.Add(ParameterModel.From(p, reportFallbackLocation: invocation.GetLocation()));
		}
		var parameters = paramBuilder.ToImmutable();
		var usage = UsageSynopsis.Build(parameters);
		var runName = CommandModel.BuildRunMethodName(routePrefix, commandName);
		var retFq = invokeMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		// FullyQualifiedFormat renders special types via their C# keyword ("void"), not "global::System.Void".
		var retIsVoid = retFq is "void" or "global::System.Threading.Tasks.Task" or "global::System.Threading.Tasks.ValueTask";
		var retIsAsync = retFq is "global::System.Threading.Tasks.Task" or "global::System.Threading.Tasks.ValueTask" ||
			(invokeMethod.ReturnType is INamedTypeSymbol rNamed && rNamed.IsGenericType &&
				(rNamed.ConstructedFrom.Name is "Task" or "ValueTask") && rNamed.ConstructedFrom.ContainingNamespace?.ToDisplayString() ==
				"System.Threading.Tasks");

		var cmd = new CommandModel(
			routePrefix,
			commandName,
			runName,
			"object",
			"__lambda",
			false,
			false,
			retFq,
			retIsAsync,
			retIsVoid,
			parameters,
			false,
			ImmutableArray<HandlerParam>.Empty,
			SourceSpanInfo.None,
			ImmutableArray<(string, string)>.Empty,
			"", // HandlerDocCommentId
			"",
			"",
			"",
			"",
			"",
			usage,
			ImmutableArray<(string, bool)>.Empty,
			IsLambda: true,
			LambdaStorageKey: storageKey,
			LambdaDelegateFq: delegateFq
		);

		targetNode.Commands.Add(cmd);
	}

	private const string RootDefaultInternalCommandName = "__argh_root";

	/// <summary>Select-step (no SourceProductionContext) variant of <see cref="TryExpandLambdaRootCommand"/>.</summary>
	private static void TryExpandLambdaRootCommandAcc(
		SemanticModel model,
		InvocationExpressionSyntax invocation,
		ExpressionSyntax handlerExpr,
		ImmutableArray<string> routePrefix,
		RegistryNode targetNode
	) => TryExpandLambdaRootCommand(null, model, invocation, handlerExpr, routePrefix, targetNode);

	private static void TryExpandLambdaRootCommand(
		SourceProductionContext? context,
		SemanticModel model,
		InvocationExpressionSyntax invocation,
		ExpressionSyntax handlerExpr,
		ImmutableArray<string> routePrefix,
		RegistryNode targetNode
	)
	{
		var op = model.GetOperation(handlerExpr);
		while (op is IConversionOperation conv)
			op = conv.Operand;

		if (op is not IAnonymousFunctionOperation anonFunc)
			return;

		var invokeMethod = anonFunc.Symbol;

		if (invokeMethod is null)
			return;

		var storageKey = routePrefix.IsDefaultOrEmpty ? "__argh_root" : string.Join("/", routePrefix) + "/__argh_root";
		// Synthesized from the lambda's own signature — see BuildNaturalDelegateTypeFq for why the enclosing
		// conversion's Type (System.Delegate) can't be used here.
		var delegateFq = BuildNaturalDelegateTypeFq(invokeMethod) ?? "global::System.Delegate";
		var parseOpts = invocation.SyntaxTree.Options as CSharpParseOptions ?? CSharpParseOptions.Default;
		var paramBuilder = ImmutableArray.CreateBuilder<ParameterModel>();
		foreach (var p in invokeMethod.Parameters)
			paramBuilder.Add(ParameterModel.From(p, reportFallbackLocation: invocation.GetLocation()));
		var parameters = paramBuilder.ToImmutable();
		var usage = UsageSynopsis.Build(parameters);
		var runName = CommandModel.BuildRootDefaultRunMethodName(routePrefix);
		var lambdaRetFq = invokeMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		// FullyQualifiedFormat renders special types via their C# keyword ("void"), not "global::System.Void".
		var lambdaRetIsVoid = lambdaRetFq is "void" or "global::System.Threading.Tasks.Task" or "global::System.Threading.Tasks.ValueTask";
		var lambdaRetIsAsync = lambdaRetFq is "global::System.Threading.Tasks.Task" or "global::System.Threading.Tasks.ValueTask" ||
			(invokeMethod.ReturnType is INamedTypeSymbol lrNamed && lrNamed.IsGenericType &&
				(lrNamed.ConstructedFrom.Name is "Task" or "ValueTask") && lrNamed.ConstructedFrom.ContainingNamespace?.ToDisplayString() ==
				"System.Threading.Tasks");
		var cmd = new CommandModel(
			routePrefix,
			RootDefaultInternalCommandName,
			runName,
			"object",
			"__lambda",
			false,
			false,
			lambdaRetFq,
			lambdaRetIsAsync,
			lambdaRetIsVoid,
			parameters,
			false,
			ImmutableArray<HandlerParam>.Empty,
			SourceSpanInfo.None,
			ImmutableArray<(string, string)>.Empty,
			"", // HandlerDocCommentId
			"",
			"",
			"",
			"",
			"",
			usage,
			ImmutableArray<(string, bool)>.Empty,
			IsRootDefault: true,
			IsLambda: true,
			LambdaStorageKey: storageKey,
			LambdaDelegateFq: delegateFq
		);
		targetNode.RootCommand = cmd;
	}

	private static ImmutableArray<string> AppendSegment(ImmutableArray<string> prefix, string segment)
	{
		var b = ImmutableArray.CreateBuilder<string>(prefix.Length + 1);
		foreach (var s in prefix)
			b.Add(s);
		b.Add(segment);
		return b.MoveToImmutable();
	}

	/// <summary>Whether <c>Map&lt;T&gt;</c> registers a method of <c>T</c>: a public one that the compiler didn't add, as it does to a record.</summary>
	private static bool IsCommandMethod(IMethodSymbol method) =>
		method is { MethodKind: MethodKind.Ordinary, AssociatedSymbol: null, DeclaredAccessibility: Accessibility.Public, IsImplicitlyDeclared: false } &&
			// in a referenced assembly only the attribute tells
			!method.GetAttributes().Any(static a => a.AttributeClass?.Name == "CompilerGeneratedAttribute");

	/// <summary>DiagnosticAccumulator-based variant of <see cref="AddMethodsFromType"/> for use in the Select-step analysis.</summary>
	private static void AddMethodsFromTypeAcc(
		DiagnosticAccumulator acc,
		Location location,
		INamedTypeSymbol type,
		ImmutableArray<string> routePrefix,
		RegistryNode targetNode,
		CSharpParseOptions parseOpts,
		Compilation? compilation
	)
	{
		IMethodSymbol? defaultCommand = null;
		foreach (var member in type.GetMembers())
		{
			if (member is not IMethodSymbol method || !IsCommandMethod(method))
				continue;
			if (!HasDefaultCommandAttribute(method))
				continue;
			if (defaultCommand is not null)
			{
				acc.Add(MultipleDefaultCommandAttributes, method.Locations.FirstOrDefault() ?? location, type.Name);
				continue;
			}
			defaultCommand = method;
		}
		if (defaultCommand is not null)
		{
			if (targetNode.RootCommand is not null)
				acc.Add(DuplicateRootCommand, location);
			else
				targetNode.RootCommand = CommandModel.FromRootMethod(defaultCommand, parseOpts, routePrefix, acc, location, compilation);
		}
		foreach (var member in type.GetMembers())
		{
			if (member is not IMethodSymbol method || !IsCommandMethod(method))
				continue;
			if (defaultCommand is not null && SymbolEqualityComparer.Default.Equals(method, defaultCommand))
				continue;
			var cmdName = TryGetCommandNameAttribute(method) ?? Naming.ToCommandName(method.Name);
			targetNode.Commands.Add(CommandModel.FromMethod(cmdName, method, parseOpts, routePrefix, acc, location, compilation));
		}
	}

	/// <summary>
	/// Variant of <see cref="AddMethodsFromTypeAcc"/> used by <c>MapAndRootAlias&lt;T&gt;</c>.
	/// All public methods are registered as regular named commands (none extracted to RootCommand).
	/// The [DefaultCommand]-marked method (or the sole method for single-method types) is also stored
	/// in <see cref="RegistryNode.RootAlias"/> as the alias target.
	/// </summary>
	private static void AddMethodsFromTypeAccForAlias(
		DiagnosticAccumulator acc,
		Location location,
		INamedTypeSymbol type,
		ImmutableArray<string> routePrefix,
		RegistryNode targetNode,
		CSharpParseOptions parseOpts,
		Compilation? compilation
	)
	{
		IMethodSymbol? defaultCommandMethod = null;
		var publicOrdinaryMethods = new List<IMethodSymbol>();

		foreach (var member in type.GetMembers())
		{
			if (member is not IMethodSymbol method || !IsCommandMethod(method))
				continue;
			publicOrdinaryMethods.Add(method);
			if (!HasDefaultCommandAttribute(method))
				continue;
			if (defaultCommandMethod is not null)
			{
				acc.Add(MultipleDefaultCommandAttributes, method.Locations.FirstOrDefault() ?? location, type.Name);
				continue;
			}
			defaultCommandMethod = method;
		}

		// Auto-select for single-method types; require [DefaultCommand] for multi-method types.
		if (defaultCommandMethod is null)
		{
			if (publicOrdinaryMethods.Count == 1)
				defaultCommandMethod = publicOrdinaryMethods[0];
			else if (publicOrdinaryMethods.Count > 1)
				acc.Add(MapAndRootAliasAmbiguousTarget, location, type.Name);
		}

		foreach (var method in publicOrdinaryMethods)
		{
			var cmdName = TryGetCommandNameAttribute(method) ?? Naming.ToCommandName(method.Name);
			var cmd = CommandModel.FromMethod(cmdName, method, parseOpts, routePrefix, acc, location, compilation);
			targetNode.Commands.Add(cmd);
			if (defaultCommandMethod is not null && SymbolEqualityComparer.Default.Equals(method, defaultCommandMethod))
				targetNode.RootAlias = cmd;
		}
	}
}
