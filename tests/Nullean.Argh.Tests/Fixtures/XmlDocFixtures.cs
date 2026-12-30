namespace Nullean.Argh.Tests.Fixtures;

/// <summary>
/// Commands whose docs use every tag,
/// over <c>two</c> lines.
/// </summary>
internal sealed class XmlDocCommands
{
	/// <summary>
	/// First line,
	/// same paragraph.
	/// <para>Second paragraph with <c>code</c>, <see langword="null"/> and <see cref="XmlDocCommands.Overload(string, int)"/>.</para>
	/// After it<br/>and after a break.
	/// <list type="number">
	///   <item><description>one</description></item>
	///   <item>
	///     two, over
	///     two lines
	///   </item>
	/// </list>
	/// <code>
	/// run --fast
	///   --twice
	/// </code>
	/// </summary>
	/// <remarks>
	/// Kept line one,
	/// kept line two.
	/// <para>A paragraph.</para>
	/// After it<br/>and after a break.
	/// <list type="bullet">
	///   <listheader><term>Term</term><description>Meaning</description></listheader>
	///   <item><term>fast</term><description>skips checks</description></item>
	///   <item><term>slow</term></item>
	///   <item><description>no term</description></item>
	/// </list>
	/// <list type="number">
	///   <item>first
	///     <list type="bullet"><item>nested</item></list>
	///   </item>
	///   <item>second</item>
	/// </list>
	/// <list type="table">
	///   <listheader><term>Code</term><description>Meaning</description></listheader>
	///   <item><term>0</term><description>success</description></item>
	/// </list>
	/// See <see cref="Overload(string, int)"/>, <see cref="List{T}"/>, <see cref="Dictionary{TKey, TValue}.Add(TKey, TValue)"/>,
	/// <see cref="Uri(string)"/> and <see cref="Overload(string, int)">the overload</see>.
	/// <example>
	/// <code>
	/// tags --level fast
	/// </code>
	/// </example>
	/// </remarks>
	/// <param name="level">
	/// -l, --level, The level,
	/// over <c>two</c> lines.
	/// <para>With a paragraph.</para>
	/// </param>
	public static void Tags(TestGlobalCliOptions o, string level) => Console.Out.WriteLine(level);

	internal static void Overload(string name, int count) => Console.Out.WriteLine(name + count);
}
