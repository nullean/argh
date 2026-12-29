using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Nullean.Argh;

namespace Nullean.Argh.Tests.Fixtures;

/// <summary>Handlers covering the collection shapes and scalar types the generator binds, registered under the <c>bind</c> namespace.</summary>
internal static class BindingShapeHandlers
{
	private static string Join<T>(IEnumerable<T> items) =>
		string.Join(",", items.Select(i => Convert.ToString(i, System.Globalization.CultureInfo.InvariantCulture)));

	// Collections: repeated --flag value
	public static void IListCmd(TestGlobalCliOptions g, IList<int> values) => Console.Out.WriteLine("ilist:" + Join(values) + ":" + values.Count);

	public static void ICollectionCmd(TestGlobalCliOptions g, ICollection<int> values) =>
		Console.Out.WriteLine("icollection:" + Join(values) + ":" + values.Count);

	public static void IReadOnlyCollectionCmd(TestGlobalCliOptions g, IReadOnlyCollection<int> values) =>
		Console.Out.WriteLine("ireadonlycollection:" + Join(values) + ":" + values.Count);

	public static void ISetCmd(TestGlobalCliOptions g, ISet<int> values) => Console.Out.WriteLine("iset:" + Join(values.OrderBy(x => x)) + ":" + values.Count);

	public static void HashSetCmd(TestGlobalCliOptions g, HashSet<int> values) =>
		Console.Out.WriteLine("hashset:" + Join(values.OrderBy(x => x)) + ":" + values.Count);

	public static void ImmutableArrayCmd(TestGlobalCliOptions g, ImmutableArray<int> values) =>
		Console.Out.WriteLine("immutablearray:" + Join(values) + ":" + values.Length);

	public static void IEnumerableCmd(TestGlobalCliOptions g, IEnumerable<int> values) => Console.Out.WriteLine("ienumerable:" + Join(values));

	public static void ISetEnumCmd(TestGlobalCliOptions g, ISet<TestColor> colors) => Console.Out.WriteLine("iset-enum:" + Join(colors.OrderBy(x => (int)x)));

	// Collections: [CollectionSyntax] separator
	public static void ImmutableArraySepCmd(TestGlobalCliOptions g, [CollectionSyntax(Separator = ",")] ImmutableArray<string> names) =>
		Console.Out.WriteLine("immutablearray-sep:" + Join(names));

	public static void HashSetSepCmd(TestGlobalCliOptions g, [CollectionSyntax(Separator = ",")] HashSet<int> values) =>
		Console.Out.WriteLine("hashset-sep:" + Join(values.OrderBy(x => x)));

	// Collections: optional
	public static void OptIListCmd(TestGlobalCliOptions g, IList<int>? values = null) =>
		Console.Out.WriteLine("opt-ilist:" + (values is null ? "null" : Join(values)));

	public static void OptISetCmd(TestGlobalCliOptions g, ISet<int>? values = null) =>
		Console.Out.WriteLine("opt-iset:" + (values is null ? "null" : Join(values.OrderBy(x => x))));

	public static void OptImmutableArrayCmd(TestGlobalCliOptions g, ImmutableArray<int> values = default) =>
		Console.Out.WriteLine("opt-immutablearray:" + (values.IsDefaultOrEmpty ? "empty" : Join(values)));

	// Collections: count constraints
	public static void MinIEnumerableCmd(TestGlobalCliOptions g, [MinLength(2)] IEnumerable<int> values) =>
		Console.Out.WriteLine("min-ienumerable:" + Join(values));

	public static void MaxIEnumerableCmd(TestGlobalCliOptions g, [MaxLength(2)] IEnumerable<int> values) =>
		Console.Out.WriteLine("max-ienumerable:" + Join(values));

	public static void MinICollectionCmd(TestGlobalCliOptions g, [MinLength(2)] ICollection<int> values) =>
		Console.Out.WriteLine("min-icollection:" + Join(values));

	public static void MaxImmutableArrayCmd(TestGlobalCliOptions g, [MaxLength(2)] ImmutableArray<int> values) =>
		Console.Out.WriteLine("max-immutablearray:" + Join(values));

	public static void MinHashSetCmd(TestGlobalCliOptions g, [MinLength(2)] HashSet<int> values) =>
		Console.Out.WriteLine("min-hashset:" + Join(values.OrderBy(x => x)));

	public static void MinIReadOnlyCollectionCmd(TestGlobalCliOptions g, [MinLength(2)] IReadOnlyCollection<int> values) =>
		Console.Out.WriteLine("min-ireadonlycollection:" + Join(values));

	// Scalars
	public static void GuidCmd(TestGlobalCliOptions g, Guid id) => Console.Out.WriteLine("guid:" + id.ToString("D"));

	public static void OptGuidCmd(TestGlobalCliOptions g, Guid? id = null) =>
		Console.Out.WriteLine("opt-guid:" + (id is null ? "null" : id.Value.ToString("D")));

	public static void GuidArgCmd(TestGlobalCliOptions g, [Argument] Guid id) => Console.Out.WriteLine("guid-arg:" + id.ToString("D"));

	public static void GuidEnvCmd(TestGlobalCliOptions g, [Env("ARGH_BIND_GUID")] Guid? id = null) =>
		Console.Out.WriteLine("guid-env:" + (id is null ? "null" : id.Value.ToString("D")));

	public static void CharCmd(TestGlobalCliOptions g, char letter) => Console.Out.WriteLine("char:" + letter);

	public static void OptCharCmd(TestGlobalCliOptions g, char? letter = null) =>
		Console.Out.WriteLine("opt-char:" + (letter is null ? "null" : letter.Value.ToString()));

	public static void ByteCmd(TestGlobalCliOptions g, byte level) => Console.Out.WriteLine("byte:" + level);

	public static void OptByteCmd(TestGlobalCliOptions g, byte? level = null) =>
		Console.Out.WriteLine("opt-byte:" + (level is null ? "null" : level.Value.ToString()));

	public static void ByteDefaultCmd(TestGlobalCliOptions g, byte level = 7, char sep = ',') => Console.Out.WriteLine("byte-default:" + level + sep);

	public static void GuidListCmd(TestGlobalCliOptions g, List<Guid> ids) =>
		Console.Out.WriteLine("guid-list:" + string.Join(",", ids.Select(i => i.ToString("D"))));

	public static void ByteArrayCmd(TestGlobalCliOptions g, ImmutableArray<byte> bytes) => Console.Out.WriteLine("byte-array:" + Join(bytes));

	public static void CharSetCmd(TestGlobalCliOptions g, HashSet<char> letters) =>
		Console.Out.WriteLine("char-set:" + new string(letters.OrderBy(c => c).ToArray()));

	public static void GuidVariadicCmd(TestGlobalCliOptions g, [Argument] Guid[] ids) => Console.Out.WriteLine("guid-variadic:" + ids.Length);
}
