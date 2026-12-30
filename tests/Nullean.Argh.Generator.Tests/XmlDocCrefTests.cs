using AwesomeAssertions;
using Nullean.Argh.Help;

namespace Nullean.Argh.Generator.Tests;

public class XmlDocCrefTests
{
	[Test]
	[Arguments("M:Ns.T.M(System.String,System.Int32)", "M")]
	[Arguments("M:Ns.T.M``1(System.Collections.Generic.List{``0})", "M")]
	[Arguments("M:Ns.T.#ctor(System.String)", "T")]
	[Arguments("T:System.Collections.Generic.List`1", "List")]
	[Arguments("P:Ns.T.Name", "Name")]
	[Arguments("T.M(System.String)", "M")]
	[Arguments("List{System.String}", "List")]
	[Arguments("Dictionary{TKey, TValue}.Add(TKey, TValue)", "Add")]
	[Arguments("global::Ns.T", "T")]
	[Arguments("M", "M")]
	[Arguments("", "")]
	public void Cref_shows_the_member_name(string cref, string expected) => XmlDocText.CrefShortName(cref).Should().Be(expected);
}
