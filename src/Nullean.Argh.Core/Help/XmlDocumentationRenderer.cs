using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Nullean.Argh.Help;

/// <summary>Renders XML doc comment inner XML as formatted, optionally ANSI-colored terminal text.</summary>
public static class XmlDocumentationRenderer
{
	/// <summary>
	/// Writes the content of an XML doc element (e.g. a <c>&lt;summary&gt;</c> or <c>&lt;remarks&gt;</c> inner XML)
	/// to <paramref name="writer"/>, applying terminal formatting and indenting each output line with <paramref name="lineIndent"/>.
	/// </summary>
	/// <param name="writer">Target text writer.</param>
	/// <param name="lineIndent">Prefix prepended to every output line.</param>
	/// <param name="elementInnerXml">Raw inner XML of the doc element.</param>
	/// <param name="isRemarks"><see langword="true"/> when rendering a <c>&lt;remarks&gt;</c> block (keeps the line breaks of the comment); <see langword="false"/> to break only at paragraphs, <c>&lt;br/&gt;</c>, lists and code.</param>
	public static void WriteIndentedDoc(TextWriter writer, string lineIndent, string elementInnerXml, bool isRemarks)
	{
		if (string.IsNullOrWhiteSpace(elementInnerXml))
			return;

		try
		{
			var wrapper = XElement.Parse("<x>" + elementInnerXml + "</x>", LoadOptions.PreserveWhitespace);
			if (!isRemarks)
				wrapper = XmlDocText.CollapseWhitespace(wrapper);
			// Avoid stacked blank lines from para/list (para behaves like <br/>, not blank paragraphs).
			var rendered = CollapseBlankRuns(RenderNodes(wrapper.Nodes(), isRemarks).Replace("\r\n", "\n")).TrimEnd();
			if (!isRemarks)
				rendered = rendered.TrimStart('\n');

			WriteRenderedLines(writer, lineIndent, rendered, isRemarks);
		}
		catch
		{
			var fallback = elementInnerXml.Replace("\r\n", "\n");
			if (!isRemarks)
				fallback = Regex.Replace(fallback, @"\s+", " ").Trim();
			else
				fallback = CollapseBlankRuns(fallback).TrimEnd('\n', '\r');
			WriteRenderedLines(writer, lineIndent, fallback, isRemarks);
		}
	}

	private static void WriteRenderedLines(TextWriter writer, string lineIndent, string rendered, bool isRemarks)
	{
		foreach (var part in rendered.Split('\n'))
		{
			var line = part.TrimEnd('\r');
			if (string.IsNullOrEmpty(line))
			{
				writer.WriteLine();
				continue;
			}

			string output;
			if (line.IndexOf('\x1b') >= 0)
				output = line;
			else
				output = isRemarks ? CliHelpFormatting.DocRemarksLine(line) : CliHelpFormatting.DocSummaryLine(line);
			if (CliHelpFormatting.UseAnsiColors && output.IndexOf('\x1b') >= 0)
				output += "\x1b[0m";
			writer.WriteLine(lineIndent + output);
		}
	}

	/// <summary>Merge runs of 2+ newlines into a single newline so remarks are not padded with empty rows.</summary>
	private static string CollapseBlankRuns(string rendered)
	{
		if (string.IsNullOrEmpty(rendered))
			return rendered;
		return Regex.Replace(rendered, @"\n{2,}", "\n");
	}

	private static string RenderNodes(IEnumerable<XNode> nodes, bool inRemarks)
	{
		var sb = new StringBuilder();
		FlattenNodes(nodes, sb, inRemarks);
		return sb.ToString();
	}

	private static void FlattenNodes(IEnumerable<XNode> nodes, StringBuilder sb, bool inRemarks)
	{
		foreach (var n in nodes)
		{
			switch (n)
			{
				case XText t:
					if (string.IsNullOrEmpty(t.Value))
						break;
					var text = XmlDocText.AtPosition(sb, t.Value);
					sb.Append(inRemarks ? CliHelpFormatting.DocRemarksPlainText(text) : CliHelpFormatting.DocSummaryPlainText(text));
					break;
				case XElement e when e.Name.LocalName == "para":
					XmlDocText.EnsureLineStart(sb);
					FlattenNodes(e.Nodes(), sb, inRemarks);
					XmlDocText.EnsureLineStart(sb);
					break;
				case XElement e when e.Name.LocalName == "br":
					sb.Append('\n');
					break;
				case XElement e when e.Name.LocalName == "code":
					XmlDocText.EnsureLineStart(sb);
					foreach (var c in e.Nodes())
					{
						if (c is not XText tx)
							continue;
						var raw = tx.Value.Replace("\r\n", "\n");
						foreach (var seg in raw.Split('\n'))
						{
							var trimmed = seg.TrimEnd();
							if (trimmed.Length == 0)
								continue;
							sb.Append(CliHelpFormatting.CodeBlockLine(CliHelpFormatting.XmlDocCodeLinePrefix + trimmed)).AppendLine();
						}
					}

					break;
				case XElement e when e.Name.LocalName == "c":
					sb.Append(CliHelpFormatting.DocInlineCodeSpan(e.Value.Trim(), inRemarks));
					break;
				case XElement e when e.Name.LocalName == "b":
					sb.Append(CliHelpFormatting.DocBoldSpan(CollectPlain(e), inRemarks));
					break;
				case XElement e when e.Name.LocalName == "i":
					sb.Append(CliHelpFormatting.DocItalicSpan(CollectPlain(e), inRemarks));
					break;
				case XElement e when e.Name.LocalName == "u":
					sb.Append(CliHelpFormatting.DocUnderlineSpan(CollectPlain(e), inRemarks));
					break;
				case XElement e when e.Name.LocalName == "paramref":
					{
						var name = e.Attribute("name")?.Value;
						if (name != null && !string.IsNullOrEmpty(name))
							sb.Append(CliHelpFormatting.DocParamRef(name, inRemarks));
						break;
					}
				case XElement e when e.Name.LocalName == "typeparamref":
					{
						var name = e.Attribute("name")?.Value;
						if (name != null && !string.IsNullOrEmpty(name))
							sb.Append(CliHelpFormatting.DocParamRef(name, inRemarks));
						break;
					}
				case XElement { Name.LocalName: "see" } e:
					AppendSeeElement(e, sb, inRemarks);
					break;
				case XElement { Name.LocalName: "a" } e:
					{
						var href = e.Attribute("href")?.Value;
						var vis = e.Value.Trim();
						if (string.IsNullOrEmpty(vis))
							vis = href ?? "";
						sb.Append(CliHelpFormatting.Osc8Hyperlink(href ?? "", vis, inRemarks));
						break;
					}
				case XElement e when e.Name.LocalName == "exception":
					{
						var cref = e.Attribute("cref")?.Value;
						if (cref != null && !string.IsNullOrEmpty(cref))
						{
							sb.Append(CliHelpFormatting.DocRefCref(XmlDocText.CrefShortName(cref), inRemarks));
							sb.Append(' ');
						}
						FlattenNodes(e.Nodes(), sb, inRemarks);
						break;
					}
				case XElement e when e.Name.LocalName == "list":
					XmlDocText.AppendList(sb, e, (nodes, item) => FlattenNodes(nodes, item, inRemarks));
					break;
				case XElement e when e.Name.LocalName == "example":
					if (sb.Length > 0 && sb[sb.Length - 1] != '\n')
						sb.AppendLine();
					sb.Append(CliHelpFormatting.ExampleSectionTitle());
					sb.AppendLine();
					FlattenNodes(e.Nodes(), sb, inRemarks);
					break;
				case XElement e:
					FlattenNodes(e.Nodes(), sb, inRemarks);
					break;
			}
		}
	}

	private static string CollectPlain(XElement e)
	{
		var sb = new StringBuilder();
		FlattenPlain(e.Nodes(), sb);
		return sb.ToString();
	}

	private static void FlattenPlain(IEnumerable<XNode> nodes, StringBuilder sb)
	{
		foreach (var n in nodes)
		{
			switch (n)
			{
				case XText t:
					sb.Append(t.Value);
					break;
				case XElement el:
					FlattenPlain(el.Nodes(), sb);
					break;
			}
		}
	}

	private static void AppendSeeElement(XElement e, StringBuilder sb, bool inRemarks)
	{
		var lang = e.Attribute("langword")?.Value;
		if (lang != null && !string.IsNullOrEmpty(lang))
		{
			sb.Append(CliHelpFormatting.DocLangwordSpan(lang, inRemarks));
			return;
		}

		var href = e.Attribute("href")?.Value;
		if (href != null && !string.IsNullOrEmpty(href))
		{
			var vis = string.IsNullOrWhiteSpace(e.Value) ? href : e.Value.Trim();
			sb.Append(CliHelpFormatting.Osc8Hyperlink(href, vis, inRemarks));
			return;
		}

		var cref = e.Attribute("cref")?.Value;
		if (cref != null && !string.IsNullOrEmpty(cref))
		{
			var vis = string.IsNullOrWhiteSpace(e.Value) ? XmlDocText.CrefShortName(cref) : e.Value.Trim();
			sb.Append(CliHelpFormatting.DocRefCref(vis, inRemarks));
			return;
		}

		FlattenNodes(e.Nodes(), sb, inRemarks);
	}
}
