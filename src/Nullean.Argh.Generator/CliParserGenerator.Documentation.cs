using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Nullean.Argh.Help;

namespace Nullean.Argh;

public sealed partial class CliParserGenerator
{
	private static string ExtractDocumentationFromTriviaList(SyntaxTriviaList triviaList)
	{
		// Fast path: structured documentation trivia (DocumentationMode=Parse or Diagnose)
		foreach (var trivia in triviaList)
		{
			if (!trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
				continue;
			var stripped = DocTriviaStripPattern.Replace(trivia.ToFullString(), "").Trim();
			if (stripped.Length > 0)
				return stripped;
		}

		// Slow path: plain comment trivia (DocumentationMode=None, i.e. GenerateDocumentationFile not set).
		// Collect consecutive /// lines immediately preceding the token.
		var sb = new StringBuilder();
		foreach (var trivia in triviaList)
		{
			if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
			{
				var s = trivia.ToString();
				if (s.StartsWith("///", StringComparison.Ordinal))
				{
					sb.AppendLine(s);
					continue;
				}
			}
			// Non-doc trivia resets the accumulator so we only keep the block immediately before the declaration.
			if (!trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia))
				sb.Clear();
		}

		if (sb.Length > 0)
		{
			var stripped = DocTriviaStripPattern.Replace(sb.ToString(), "").Trim();
			if (stripped.Length > 0)
				return stripped;
		}

		return "";
	}

	private static string TryExtractFullDocumentationFromTrivia(IMethodSymbol method)
	{
		foreach (var sr in method.DeclaringSyntaxReferences)
		{
			if (sr.GetSyntax() is not MethodDeclarationSyntax m)
				continue;
			var result = ExtractDocumentationFromTriviaList(m.GetLeadingTrivia());
			if (result.Length > 0)
				return result;
		}

		return "";
	}

	private static string TryExtractFullDocumentationFromPropertyTrivia(IPropertySymbol prop)
	{
		foreach (var sr in prop.DeclaringSyntaxReferences)
		{
			switch (sr.GetSyntax())
			{
				case PropertyDeclarationSyntax p:
					{
						var result = ExtractDocumentationFromTriviaList(p.GetLeadingTrivia());
						if (result.Length > 0)
							return result;
						break;
					}
				// Positional record (and class primary-constructor) parameters: the public API is a property
				// whose declaring syntax is the parameter, not a property declaration.
				case ParameterSyntax par:
					{
						var result = ExtractDocumentationFromTriviaList(par.GetLeadingTrivia());
						if (result.Length > 0)
							return result;
						break;
					}
			}
		}

		return "";
	}

	private static string TryExtractDocumentationFromParameterTrivia(IParameterSymbol param)
	{
		foreach (var sr in param.DeclaringSyntaxReferences)
		{
			if (sr.GetSyntax() is not ParameterSyntax par)
				continue;
			var result = ExtractDocumentationFromTriviaList(par.GetLeadingTrivia());
			if (result.Length > 0)
				return result;
		}

		return "";
	}

	private static string TryExtractFullDocumentationFromFieldTrivia(IFieldSymbol field)
	{
		foreach (var sr in field.DeclaringSyntaxReferences)
		{
			switch (sr.GetSyntax())
			{
				case FieldDeclarationSyntax fd:
					{
						var result = ExtractDocumentationFromTriviaList(fd.GetLeadingTrivia());
						if (result.Length > 0)
							return result;
						break;
					}
				case EnumMemberDeclarationSyntax member:
					{
						var result = ExtractDocumentationFromTriviaList(member.GetLeadingTrivia());
						if (result.Length > 0)
							return result;
						break;
					}
				case VariableDeclaratorSyntax vd when vd.Parent is VariableDeclarationSyntax { Parent: FieldDeclarationSyntax fd }:
					{
						var result = ExtractDocumentationFromTriviaList(fd.GetLeadingTrivia());
						if (result.Length > 0)
							return result;
						break;
					}
			}
		}

		return "";
	}

	private static string TryExtractFullDocumentationFromTypeTrivia(INamedTypeSymbol type)
	{
		foreach (var sr in type.DeclaringSyntaxReferences)
		{
			if (sr.GetSyntax() is not BaseTypeDeclarationSyntax typeDecl)
				continue;
			var result = ExtractDocumentationFromTriviaList(typeDecl.GetLeadingTrivia());
			if (result.Length > 0)
				return result;
		}

		return "";
	}

	private static string TryExtractTypeSummaryFromTrivia(INamedTypeSymbol type)
	{
		foreach (var sr in type.DeclaringSyntaxReferences)
		{
			if (sr.GetSyntax() is not BaseTypeDeclarationSyntax typeDecl)
				continue;
			foreach (var trivia in typeDecl.GetLeadingTrivia())
			{
				if (!trivia.HasStructure || trivia.GetStructure() is not DocumentationCommentTriviaSyntax doc)
					continue;
				foreach (var xml in doc.Content)
				{
					if (xml is XmlElementSyntax xe && xe.StartTag.Name.LocalName.ValueText == "summary")
					{
						var s = FlattenXmlSummaryElementText(xe).Trim();
						if (s.Length > 0)
							return s;
					}
				}
			}
		}

		return "";
	}

	private static string FlattenXmlSummaryElementText(XmlElementSyntax xe)
	{
		var sb = new StringBuilder();
		foreach (var n in xe.Content)
		{
			switch (n)
			{
				case XmlTextSyntax txt:
					foreach (var t in txt.TextTokens)
						sb.Append(t.ValueText);
					break;
				case XmlElementSyntax inner:
					sb.Append(FlattenXmlSummaryElementText(inner));
					break;
				case XmlEmptyElementSyntax:
					break;
			}
		}

		return sb.ToString();
	}

	private static string GetTypeListingSummaryOneLiner(INamedTypeSymbol type, Compilation? compilation) =>
		Documentation.GetTypeSummaryLine(Documentation.GetXml(type, compilation));

	private static string? TransformRemarksInnerXmlForHelp(
		string? innerXml,
		CommandModel forCommand,
		ImmutableArray<CommandModel> allCommands,
		string entryAssemblyName
	)
	{
		if (string.IsNullOrWhiteSpace(innerXml))
			return innerXml;

		var crefToCommand = new Dictionary<string, CommandModel>(StringComparer.Ordinal);
		foreach (var c in allCommands)
		{
			if (c.IsLambda || string.IsNullOrEmpty(c.HandlerDocCommentId))
				continue;
			if (crefToCommand.ContainsKey(c.HandlerDocCommentId))
				continue;
			crefToCommand[c.HandlerDocCommentId] = c;
		}

		var flagBySymbol = new Dictionary<string, ParameterModel>(StringComparer.Ordinal);
		foreach (var p in forCommand.Parameters)
		{
			if (p.Kind is ParameterKind.Flag or ParameterKind.EnvironmentOnly)
				flagBySymbol[p.SymbolName] = p;
		}

		XElement root;
		try
		{
			root = XElement.Parse("<x>" + innerXml + "</x>", LoadOptions.PreserveWhitespace);
		}
		catch
		{
			return innerXml;
		}

		foreach (var e in root.Descendants().ToList())
		{
			if (e.Name.LocalName == "paramref")
			{
				var nameAttr = e.Attribute("name")?.Value;
				if (!string.IsNullOrEmpty(nameAttr) && flagBySymbol.TryGetValue(nameAttr!, out var pm))
					e.ReplaceWith(new XElement("c", pm.Kind == ParameterKind.EnvironmentOnly ? pm.EnvVarName : "--" + pm.CliLongName));
				continue;
			}

			if (e.Name.LocalName != "see")
				continue;

			if (e.Attribute("langword") is not null || e.Attribute("href") is not null)
				continue;

			var crefAttr = e.Attribute("cref")?.Value;
			if (string.IsNullOrEmpty(crefAttr))
				continue;

			CommandModel? cmd = null;
			if (crefToCommand.TryGetValue(crefAttr!, out var byId))
				cmd = byId;
			else
			{
				foreach (var c in allCommands)
				{
					if (c.IsLambda || string.IsNullOrEmpty(c.HandlerDocCommentId))
						continue;
					if (!DocumentationCrefMatchesDocId(crefAttr!, c.HandlerDocCommentId))
						continue;
					cmd = c;
					break;
				}
			}

			if (cmd is not null)
				e.ReplaceWith(new XElement("c", BuildCommandUsageSynopsisTail(cmd, entryAssemblyName)));
		}

		return InnerXml(root);
	}

	/// <summary>
	/// The content of <paramref name="element"/> as written: by default, <c>ToString</c> indents an element without text. It also
	/// writes the line endings of the platform.
	/// </summary>
	private static string InnerXml(XElement element) =>
		string.Concat(element.Nodes().Select(static n => n.ToString(SaveOptions.DisableFormatting))).Replace("\r\n", "\n");

	private static string BuildCommandUsageSynopsisTail(CommandModel cmd, string entryAssemblyName)
	{
		var parts = cmd.Path.Prepend(entryAssemblyName).Append(cmd.UsageHints);
		return string.Join(" ", parts).TrimEnd();
	}

	/// <summary>
	/// <see cref="IMethodSymbol.GetDocumentationCommentId"/> vs XML <c>cref</c>: compiler XML may use the full <c>M:…</c> id or a short form (e.g. <c>Type.Method</c>).
	/// </summary>
	private static bool DocumentationCrefMatchesMethod(string cref, IMethodSymbol method)
	{
		if (string.IsNullOrEmpty(cref))
			return false;

		cref = cref.Replace("global::", "");

		if (method.GetDocumentationCommentId() is not { Length: > 0 } fullId)
			return false;

		return DocumentationCrefMatchesDocId(cref, fullId);
	}

	/// <summary>String-based version of <see cref="DocumentationCrefMatchesMethod"/> that takes the pre-extracted doc comment id.</summary>
	private static bool DocumentationCrefMatchesDocId(string cref, string fullId)
	{
		if (string.IsNullOrEmpty(cref) || string.IsNullOrEmpty(fullId))
			return false;

		cref = cref.Replace("global::", "");
		fullId = fullId.Replace("global::", "");

		if (string.Equals(cref, fullId, StringComparison.Ordinal))
			return true;

		if (!fullId.StartsWith("M:", StringComparison.Ordinal) || fullId.Length < 3)
			return false;

		var sigParen = fullId.IndexOf('(', 2);
		var qualifiedMember = sigParen >= 2 ? fullId.Substring(2, sigParen - 2) : fullId.Substring(2);

		if (string.Equals(cref, qualifiedMember, StringComparison.Ordinal))
			return true;

		// e.g. cref "CliRegistrationModule.DocLambdaEcho" or "Demo" for "…DocsCommands.Demo(…)".
		if (qualifiedMember.EndsWith(cref, StringComparison.Ordinal))
			return true;

		return false;
	}

	private static class Documentation
	{
		/// <summary>
		/// The element with the tags of a doc comment. The compiler wraps them in a <c>member</c> element and indents them, which
		/// this undoes, so they give the same text as the comment itself.
		/// </summary>
		private static XElement Parse(string xml)
		{
			xml = xml.Trim().Replace("\r\n", "\n");
			if (xml.StartsWith("<member", StringComparison.Ordinal) && xml.EndsWith("</member>", StringComparison.Ordinal))
			{
				var start = xml.IndexOf('>') + 1;
				xml = xml.Substring(start, xml.Length - "</member>".Length - start);
			}

			var lines = xml.Split('\n');
			var indent = lines.Skip(1).Where(static l => l.Trim().Length > 0).Select(static l => l.Length - l.TrimStart(' ').Length).DefaultIfEmpty().Min();
			if (indent > 0)
				xml = string.Join("\n", lines.Select((l, i) => i == 0 || l.Length < indent ? l : l.Substring(indent)));
			return XElement.Parse("<root>" + xml + "</root>", LoadOptions.PreserveWhitespace);
		}

		private static readonly ConditionalWeakTable<ISymbol, string> InheritedXml = new();

		/// <summary>
		/// The doc comment of <paramref name="symbol"/>, from its source or from the documentation file of its assembly, with each
		/// <c>&lt;inheritdoc/&gt;</c> replaced by what it inherits.
		/// </summary>
		public static string GetXml(ISymbol symbol, Compilation? compilation)
		{
			var xml = GetOwnXml(symbol, compilation);
			// Kept per symbol: this runs on every edit in an IDE, several times for one symbol.
			return HasInheritDoc(xml)
				? InheritedXml.GetValue(symbol, s => ExpandInheritDoc(s, xml, compilation, new HashSet<ISymbol>(SymbolEqualityComparer.Default)))
				: xml;
		}

		private static bool HasInheritDoc(string xml) => xml.IndexOf("<inheritdoc", StringComparison.Ordinal) >= 0;

		/// <summary>The doc comment as written. Without GenerateDocumentationFile the compiler has none, but the comment is in the source.</summary>
		private static string GetOwnXml(ISymbol symbol, Compilation? compilation)
		{
			var trivia = symbol switch
			{
				IMethodSymbol method => TryExtractFullDocumentationFromTrivia(method),
				IPropertySymbol property => TryExtractFullDocumentationFromPropertyTrivia(property),
				IFieldSymbol field => TryExtractFullDocumentationFromFieldTrivia(field),
				INamedTypeSymbol type => TryExtractFullDocumentationFromTypeTrivia(type),
				_ => ""
			};
			// The compiler joins the comments of a partial type.
			if (trivia.Length > 0 && symbol.DeclaringSyntaxReferences.Length == 1)
				return trivia;
			var xml = symbol.GetDocumentationCommentXml();
			if (string.IsNullOrWhiteSpace(xml))
				xml = GetDocumentationXmlFromMetadataReference(symbol, compilation);
			return string.IsNullOrWhiteSpace(xml) ? trivia : xml!;
		}

		/// <summary>
		/// The doc comment <paramref name="xml"/> with the tags its <c>&lt;inheritdoc/&gt;</c> adds; its own tags win. Inside a tag,
		/// <c>&lt;inheritdoc/&gt;</c> stands for the content of the inherited tag. <paramref name="visited"/> ends a cycle.
		/// </summary>
		private static string ExpandInheritDoc(ISymbol symbol, string xml, Compilation? compilation, HashSet<ISymbol> visited)
		{
			if (!visited.Add(symbol))
				return "";
			try
			{
				var root = Parse(xml);
				var sources = new Dictionary<string, XElement>(StringComparer.Ordinal);
				foreach (var inheritDoc in root.Elements("inheritdoc").ToList())
				{
					inheritDoc.Remove();
					root.Add(Source(inheritDoc).Elements().Where(tag => !SameTags(root, tag).Any()).ToList());
				}

				foreach (var inheritDoc in root.Descendants("inheritdoc").ToList())
					inheritDoc.ReplaceWith(SameTags(Source(inheritDoc), inheritDoc.Ancestors().First(a => a.Parent == root)).Take(1).Nodes());
				return InnerXml(root);

				XElement Source(XElement inheritDoc)
				{
					var cref = inheritDoc.Attribute("cref")?.Value ?? "";
					if (sources.TryGetValue(cref, out var source))
						return source;
					var from = (cref.Length == 0 ? GetInheritedSymbol(symbol) : ResolveCref(cref, symbol, compilation))?.OriginalDefinition;
					var inherited = from is null ? "" : GetOwnXml(from, compilation);
					// Like the IDE, go on through members without a comment.
					while (string.IsNullOrWhiteSpace(inherited) && from is IMethodSymbol or IPropertySymbol && GetInheritedSymbol(from) is { } next)
					{
						from = next.OriginalDefinition;
						inherited = GetOwnXml(from, compilation);
					}
					if (from is not null && HasInheritDoc(inherited))
						inherited = ExpandInheritDoc(from, inherited, compilation, visited);
					return sources[cref] = Parse(inherited);
				}
			}
			catch (System.Xml.XmlException)
			{
				return "";
			}
			finally
			{
				visited.Remove(symbol);
			}

			static IEnumerable<XElement> SameTags(XElement parent, XElement tag) =>
				parent.Elements(tag.Name).Where(e => e.Attribute("name")?.Value == tag.Attribute("name")?.Value);
		}

		/// <summary>What <paramref name="symbol"/> overrides or implements. For a class that's its base class or else its first interface.</summary>
		private static ISymbol? GetInheritedSymbol(ISymbol symbol) => symbol switch
		{
			INamedTypeSymbol type => type.BaseType is { SpecialType: SpecialType.None } baseType ? baseType : type.Interfaces.FirstOrDefault(),
			IMethodSymbol { OverriddenMethod: { } method } => method,
			IPropertySymbol { OverriddenProperty: { } property } => property,
			_ =>
				symbol.ContainingType?.AllInterfaces.SelectMany(i => i.GetMembers(symbol.Name)).FirstOrDefault(
					m => SymbolEqualityComparer.Default.Equals(symbol.ContainingType.FindImplementationForInterfaceMember(m), symbol)
				)
		};

		/// <summary>The symbol of a <c>cref</c> in the comment on <paramref name="symbol"/>: a documentation ID in the compiler's XML, else as written.</summary>
		private static ISymbol? ResolveCref(string cref, ISymbol symbol, Compilation? compilation)
		{
			if (compilation is null)
				return null;
			if (cref.Length > 1 && cref[1] == ':')
				return DocumentationCommentId.GetFirstSymbolForDeclarationId(cref, compilation);
			if (symbol.DeclaringSyntaxReferences.FirstOrDefault() is not { } declaration || !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
				return null;

			// Roslyn binds a cref only inside a comment that it parsed as documentation, so bind the name as an expression.
			var model = compilation.GetSemanticModel(declaration.SyntaxTree);
			var position = declaration.Span.Start;
			var name = SyntaxFactory.ParseExpression(cref.Split('(')[0].Replace('{', '<').Replace('}', '>'));
			var info = model.GetSpeculativeSymbolInfo(position, name, SpeculativeBindingOption.BindAsExpression);
			if (info.Symbol is { } single)
				return single;
			if (cref.IndexOf('(') < 0)
				return info.CandidateSymbols.FirstOrDefault();

			var types = SyntaxFactory
				.ParseCompilationUnit($"/// <see cref=\"{cref}\"/>")
				.DescendantNodes(descendIntoTrivia: true)
				.OfType<CrefParameterSyntax>()
				.Select(p => model.GetSpeculativeTypeInfo(position, p.Type, SpeculativeBindingOption.BindAsTypeOrNamespace).Type)
				.ToList();
			return info
				.CandidateSymbols
				.OfType<IMethodSymbol>()
				.FirstOrDefault(m => m.Parameters.Select(static p => p.Type).SequenceEqual(types, SymbolEqualityComparer.Default)) ?? info.CandidateSymbols.FirstOrDefault();
		}

		public static MethodDocumentation ParseMethod(string? xml, CSharpParseOptions parseOptions)
		{
			if (string.IsNullOrWhiteSpace(xml))
				return new MethodDocumentation("", "", "", "", "", ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, string>.Empty);

			try
			{
				var root = Parse(xml!);
				var summary = CollapseToLine(FlattenBlock(root.Element("summary")));
				var remarks = FlattenBlock(root.Element("remarks")).Replace("\r\n", "\n").Trim();
				var summaryInner = GetElementInnerXml(root.Element("summary"));
				var remarksInner = GetElementInnerXml(root.Element("remarks"));
				var examples = string.Join(
					"\n\n",
					root.Elements("example").Select(e => FlattenBlock(e).Replace("\r\n", "\n").Trim()).Where(s => !string.IsNullOrWhiteSpace(s))
				);
				var paramMap = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
				var sepMap = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
				foreach (var pe in root.Elements("param"))
				{
					var name = pe.Attribute("name")?.Value;
					if (string.IsNullOrEmpty(name))
						continue;

					var sepEl = pe.Elements().FirstOrDefault(e => e.Name.LocalName == "separator");
					if (sepEl is not null && !string.IsNullOrEmpty(sepEl.Value))
						sepMap[name!] = sepEl.Value.Trim();

					paramMap[name!] = FlattenParam(pe);
				}

				return new MethodDocumentation(summary, remarks, examples, summaryInner, remarksInner, paramMap.ToImmutable(), sepMap.ToImmutable());
			}
			catch
			{
				return new MethodDocumentation("", "", "", "", "", ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, string>.Empty);
			}
		}

		private static string GetElementInnerXml(XElement? el)
		{
			if (el is null)
				return "";
			return InnerXml(el);
		}

		public static string GetParamDocFromType(INamedTypeSymbol type, string parameterName, Compilation? compilation) =>
			GetParamDocFromXmlFragment(GetXml(type, compilation), parameterName);

		/// <summary>Extracts <c>&lt;param name="…"&gt;</c> text from documentation XML (handles <c>&lt;member&gt;</c>-wrapped compiler output).</summary>
		public static string GetParamDocFromXmlFragment(string? xml, string parameterName)
		{
			if (string.IsNullOrWhiteSpace(xml))
				return "";
			try
			{
				var doc = XDocument.Parse("<root>" + xml + "</root>", LoadOptions.PreserveWhitespace);
				var root = doc.Root;
				if (root is null)
					return "";
				foreach (var pe in root.Descendants())
				{
					if (!string.Equals(pe.Name.LocalName, "param", StringComparison.Ordinal))
						continue;
					if (string.Equals(pe.Attribute("name")?.Value, parameterName, StringComparison.Ordinal))
						return FlattenParam(pe);
				}
			}
			catch
			{
				// ignore
			}

			return "";
		}

		/// <summary>The <c>&lt;summary&gt;</c> of a member on one line.</summary>
		public static string GetSummaryLine(ISymbol member, Compilation? compilation) => GetTypeSummaryLine(GetXml(member, compilation));

		public static string GetDocumentationXmlFromMetadataReference(ISymbol symbol, Compilation? compilation, string? artifactsPath = null)
		{
			if (compilation is null)
				return "";
			var docId = symbol.GetDocumentationCommentId();
			if (string.IsNullOrWhiteSpace(docId))
				return "";
			var containingAssembly = symbol.ContainingAssembly;
			if (containingAssembly is null)
				return "";

#pragma warning disable RS1035 // Required to load companion XML docs for metadata references.
			if (compilation.GetMetadataReference(containingAssembly) is not { Display: { Length: > 0 } referencePath } reference)
				return "";
			foreach (var xmlPath in GetXmlDocumentationCandidates(referencePath, containingAssembly.Name, artifactsPath))
			{
				if (LoadXmlDocumentationMembers(reference, xmlPath).TryGetValue(docId!, out var xml))
					return xml;
			}
#pragma warning restore RS1035

			return "";
		}

		private static readonly ConditionalWeakTable<MetadataReference, ConcurrentDictionary<string, IReadOnlyDictionary<string, string>>> XmlDocumentationFiles = new();

		/// <summary>
		/// The members of a companion XML documentation file, by documentation ID; empty when the file is missing or malformed.
		/// Read once per reference: this runs on every edit in an IDE. Rebuilding the referenced project gives a new
		/// <see cref="MetadataReference"/>, and with it a fresh read.
		/// </summary>
		private static IReadOnlyDictionary<string, string> LoadXmlDocumentationMembers(MetadataReference reference, string xmlPath) =>
			XmlDocumentationFiles.GetOrCreateValue(reference).GetOrAdd(xmlPath, static path =>
			{
				var members = new Dictionary<string, string>(StringComparer.Ordinal);
#pragma warning disable RS1035 // Required to load companion XML docs for metadata references.
				if (!global::System.IO.File.Exists(path))
					return members;
#pragma warning restore RS1035
				try
				{
					var doc = XDocument.Load(path, LoadOptions.PreserveWhitespace);
					foreach (var member in doc.Root?.Element("members")?.Elements("member") ?? [])
					{
						if (member.Attribute("name")?.Value is { } name && !members.ContainsKey(name))
							members.Add(name, InnerXml(member));
					}
				}
				catch
				{
					// ignore malformed external XML docs
				}
				return members;
			});

		private static IEnumerable<string> GetXmlDocumentationCandidates(string referencePath, string assemblyName, string? artifactsPath = null)
		{
			var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			static string NormalizePathSeparators(string p) => p.Replace('\\', '/');

			var direct = global::System.IO.Path.ChangeExtension(referencePath, ".xml");
			if (!string.IsNullOrWhiteSpace(direct) && yielded.Add(direct))
				yield return direct;

			var referenceDir = global::System.IO.Path.GetDirectoryName(referencePath);
			if (!string.IsNullOrWhiteSpace(referenceDir))
			{
				var byAssemblyName = global::System.IO.Path.Combine(referenceDir!, assemblyName + ".xml");
				if (yielded.Add(byAssemblyName))
					yield return byAssemblyName;
				var leaf = global::System.IO.Path.GetFileName(referenceDir);
				if (string.Equals(leaf, "ref", StringComparison.OrdinalIgnoreCase) || string.Equals(leaf, "refint", StringComparison.OrdinalIgnoreCase))
				{
					var parent = global::System.IO.Path.GetDirectoryName(referenceDir!);
					if (!string.IsNullOrWhiteSpace(parent))
					{
						var sibling = global::System.IO.Path.Combine(parent, assemblyName + ".xml");
						if (yielded.Add(sibling))
							yield return sibling;
					}
				}
			}

			var normalized = NormalizePathSeparators(referencePath);
			var objMarker = "/obj/";
			var idxObj = normalized.IndexOf(objMarker, StringComparison.OrdinalIgnoreCase);
			if (idxObj >= 0)
			{
				var binPath = normalized.Substring(0, idxObj) + "/bin/" + normalized.Substring(idxObj + objMarker.Length);
				binPath = binPath.Replace("/refint/", "/").Replace("/ref/", "/");
				var platformPath = binPath.Replace('/', global::System.IO.Path.DirectorySeparatorChar);
				var binXml = global::System.IO.Path.ChangeExtension(platformPath, ".xml");
				if (yielded.Add(binXml))
					yield return binXml;
			}

			// When <ArtifactsPath> is known, build the canonical bin/{Project}/{Pivot}/{Assembly}.xml
			// path even when the reference points to a ref/, refint/, or obj/ subdirectory.
			if (!string.IsNullOrWhiteSpace(artifactsPath))
			{
				var normalizedArtifacts = NormalizePathSeparators(artifactsPath!.TrimEnd('/', '\\'));
				if (
					normalized.Length > normalizedArtifacts.Length && normalized[normalizedArtifacts.Length] == '/' && normalized.StartsWith(
						normalizedArtifacts,
						StringComparison.OrdinalIgnoreCase
					)
				)
				{
					var relPath = normalized.Substring(normalizedArtifacts.Length + 1);
					if (relPath.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
						relPath = "bin/" + relPath.Substring(4);
					relPath = ReplaceOrdinalIgnoreCase(ReplaceOrdinalIgnoreCase(relPath, "/refint/", "/"), "/ref/", "/");
					var platformPath = (normalizedArtifacts + "/" + relPath).Replace('/', global::System.IO.Path.DirectorySeparatorChar);
					var artifactXml = global::System.IO.Path.ChangeExtension(platformPath, ".xml");
					if (yielded.Add(artifactXml))
						yield return artifactXml;
				}
			}
		}

		private static string ReplaceOrdinalIgnoreCase(string input, string oldValue, string newValue)
		{
			var idx = input.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
			if (idx < 0)
				return input;
			return input.Substring(0, idx) + newValue + input.Substring(idx + oldValue.Length);
		}

		/// <summary><c>&lt;summary&gt;</c> on one line, for a type symbol (handles <c>&lt;member&gt;</c>-wrapped XML from Roslyn).</summary>
		public static string GetTypeSummaryLine(string? xml)
		{
			if (string.IsNullOrWhiteSpace(xml))
				return "";
			try
			{
				var doc = XDocument.Parse("<root>" + xml + "</root>", LoadOptions.PreserveWhitespace);
				var root = doc.Root;
				if (root is null)
					return "";
				var sum = root.Element("summary");
				if (sum is null)
				{
					foreach (var e in root.Descendants())
					{
						if (e.Name.LocalName == "summary")
						{
							sum = e;
							break;
						}
					}
				}

				if (sum is null)
					return "";
				return CollapseToLine(FlattenBlock(sum));
			}
			catch
			{
				return "";
			}
		}

		/// <summary>Inner XML of <c>&lt;summary&gt;</c> and <c>&lt;remarks&gt;</c> for a type symbol.</summary>
		public static (string SummaryInnerXml, string RemarksInnerXml) GetTypeDocumentation(string? xml)
		{
			if (string.IsNullOrWhiteSpace(xml))
				return ("", "");
			try
			{
				var root = Parse(xml!);
				return (GetElementInnerXml(root.Element("summary")), GetElementInnerXml(root.Element("remarks")));
			}
			catch
			{
				return ("", "");
			}
		}

		private static string FlattenParam(XElement param)
		{
			var sb = new StringBuilder();
			foreach (var n in param.Nodes())
			{
				if (n is XElement e && e.Name.LocalName == "separator")
					continue;
				FlattenNodes(new[] { n }, sb);
			}

			return CollapseToLine(sb.ToString());
		}

		private static string CollapseToLine(string text) => WhitespaceCollapsePattern.Replace(text, " ").Trim();

		public static string FlattenBlockPublic(XElement? element) => FlattenBlock(element);

		private static string FlattenBlock(XElement? element)
		{
			if (element is null)
				return "";

			var sb = new StringBuilder();
			FlattenNodes(element.Nodes(), sb);
			return sb.ToString();
		}

		private static void FlattenNodes(IEnumerable<XNode> nodes, StringBuilder sb)
		{
			foreach (var n in nodes)
			{
				switch (n)
				{
					case XText t:
						sb.Append(XmlDocText.AtPosition(sb, t.Value));
						break;
					case XElement e when e.Name.LocalName == "para":
						XmlDocText.EnsureLineStart(sb);
						FlattenNodes(e.Nodes(), sb);
						XmlDocText.EnsureLineStart(sb);
						break;
					case XElement e when e.Name.LocalName == "br":
						sb.Append('\n');
						break;
					case XElement e when e.Name.LocalName == "code":
						sb.AppendLine();
						foreach (var c in e.Nodes())
						{
							if (c is XText tx)
								sb.Append("    ").AppendLine(tx.Value.TrimEnd());
						}

						break;
					case XElement e when e.Name.LocalName == "list":
						XmlDocText.AppendList(sb, e, FlattenNodes);
						break;
					case XElement e when e.Name.LocalName == "c":
						sb.Append(e.Value.Trim());
						break;
					case XElement e when e.Name.LocalName == "paramref":
						{
							var pn = e.Attribute("name")?.Value;
							if (!string.IsNullOrEmpty(pn))
								sb.Append(pn);
							break;
						}
					case XElement e when e.Name.LocalName == "typeparamref":
						{
							var tn = e.Attribute("name")?.Value;
							if (!string.IsNullOrEmpty(tn))
								sb.Append(tn);
							break;
						}
					case XElement e when e.Name.LocalName == "see":
						AppendSeeForListing(e, sb);
						break;
					case XElement e:
						FlattenNodes(e.Nodes(), sb);
						break;
				}
			}
		}

		private static void AppendSeeForListing(XElement e, StringBuilder sb)
		{
			var lang = e.Attribute("langword")?.Value;
			if (!string.IsNullOrEmpty(lang))
			{
				sb.Append(lang);
				return;
			}

			var href = e.Attribute("href")?.Value;
			if (!string.IsNullOrEmpty(href))
			{
				var vis = string.IsNullOrWhiteSpace(e.Value) ? href! : e.Value.Trim();
				sb.Append(vis);
				return;
			}

			var cref = e.Attribute("cref")?.Value;
			if (!string.IsNullOrEmpty(cref))
			{
				var vis = string.IsNullOrWhiteSpace(e.Value) ? XmlDocText.CrefShortName(cref!) : e.Value.Trim();
				sb.Append(vis);
				return;
			}

			FlattenNodes(e.Nodes(), sb);
		}
	}
}
