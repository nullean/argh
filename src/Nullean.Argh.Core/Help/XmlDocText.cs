using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Nullean.Argh.Help;

/// <summary>What the runtime help renderer and the source generator, which compiles this file too, share for XML doc comments.</summary>
internal static class XmlDocText
{
	/// <summary>
	/// The member name of a <c>cref</c>, without namespace, type, parameters or type parameters. Takes the compiler's
	/// documentation ID (<c>M:Ns.T.M(System.String)</c>) and the text as written in source (<c>T.M(string)</c>).
	/// </summary>
	public static string CrefShortName(string cref)
	{
		if (string.IsNullOrEmpty(cref))
			return "";

		// Parameter and type parameter lists hold dots of their own.
		var path = new StringBuilder();
		var depth = 0;
		for (var i = cref.Length > 1 && cref[1] == ':' ? 2 : 0; i < cref.Length && cref[i] != '('; i++)
		{
			if (cref[i] == '{')
				depth++;
			else if (cref[i] == '}')
				depth--;
			else if (depth == 0)
				path.Append(cref[i]);
		}

		var segments = path.ToString().Split('.');
		var name = segments[segments.Length - 1];
		if (name == "#ctor" && segments.Length > 1)
			name = segments[segments.Length - 2];
		var arity = name.IndexOf('`');
		return arity > 0 ? name.Substring(0, arity) : name;
	}

	/// <summary>A copy of <paramref name="element"/> with every run of whitespace collapsed to one space, except inside <c>&lt;code&gt;</c>.</summary>
	public static XElement CollapseWhitespace(XElement element)
	{
		var copy = new XElement(element);
		foreach (var text in copy.DescendantNodes().OfType<XText>().ToList())
		{
			if (!text.Ancestors().Any(static a => a.Name.LocalName == "code"))
				text.Value = Regex.Replace(text.Value, @"\s+", " ");
		}

		return copy;
	}

	/// <summary>Ends the current line, dropping the spaces at its end, unless <paramref name="sb"/> is already at the start of one.</summary>
	public static void EnsureLineStart(StringBuilder sb)
	{
		while (sb.Length > 0 && sb[sb.Length - 1] is ' ' or '\t')
			sb.Length--;
		if (!IsAtLineStart(sb))
			sb.Append('\n');
	}

	/// <summary>The text to append for <paramref name="text"/>: without its leading spaces at the start of a line.</summary>
	public static string AtPosition(StringBuilder sb, string text) => IsAtLineStart(sb) ? text.TrimStart(' ') : text;

	/// <summary>
	/// Writes a <c>&lt;list&gt;</c>, one line per item: <c>1.</c> for numbered lists and <c>-</c> for the others, with
	/// <c>term: description</c> when an item has both. <paramref name="flatten"/> writes the content of an element.
	/// </summary>
	public static void AppendList(StringBuilder sb, XElement list, Action<IEnumerable<XNode>, StringBuilder> flatten)
	{
		EnsureLineStart(sb);
		list = CollapseWhitespace(list);
		var isNumbered = list.Attribute("type")?.Value == "number";
		var number = 1;
		foreach (var item in list.Elements())
		{
			if (item.Name.LocalName == "listheader")
				sb.Append("  ");
			else if (item.Name.LocalName != "item")
				continue;
			else if (isNumbered)
				sb.Append("  ").Append(number++).Append(". ");
			else
				sb.Append("  - ");

			var parts = item.Elements().Where(static e => e.Name.LocalName is "term" or "description").Select(e => Flatten(e.Nodes())).ToList();
			// Lines after the first, such as a nested list, sit under the item's text.
			sb.Append((parts.Count > 0 ? string.Join(": ", parts) : Flatten(item.Nodes())).Replace("\n", "\n    ")).Append('\n');
		}

		string Flatten(IEnumerable<XNode> nodes)
		{
			var text = new StringBuilder();
			flatten(nodes, text);
			return text.ToString().TrimEnd();
		}
	}

	private static bool IsAtLineStart(StringBuilder sb) => sb.Length == 0 || sb[sb.Length - 1] == '\n';
}
