using System.Collections;
using System.Collections.Immutable;

namespace Nullean.Argh;

/// <summary>
/// An <see cref="ImmutableArray{T}"/> that compares by content. The records that flow through the incremental pipeline
/// hold their lists in this type: <see cref="ImmutableArray{T}"/> compares its backing array by reference, so two equal
/// records from consecutive runs would never match and every keystroke would regenerate everything.
/// </summary>
internal readonly struct EquatableArray<T>(ImmutableArray<T> array) : IEquatable<EquatableArray<T>>, IReadOnlyList<T>
{
	private readonly ImmutableArray<T> _array = array;

	public static readonly EquatableArray<T> Empty = new(ImmutableArray<T>.Empty);

	public ImmutableArray<T> AsImmutableArray() => _array;

	public bool IsDefault => _array.IsDefault;

	public bool IsDefaultOrEmpty => _array.IsDefaultOrEmpty;

	public bool IsEmpty => _array.IsEmpty;

	public int Length => _array.Length;

	int IReadOnlyCollection<T>.Count => _array.Length;

	public T this[int index] => _array[index];

	public static implicit operator EquatableArray<T>(ImmutableArray<T> array) => new(array);

	public static implicit operator ImmutableArray<T>(EquatableArray<T> array) => array._array;

	public bool Equals(EquatableArray<T> other)
	{
		// the same backing array, or both default
		if (_array.Equals(other._array))
			return true;
		if (_array.IsDefault || other._array.IsDefault || _array.Length != other._array.Length)
			return false;
		var comparer = EqualityComparer<T>.Default;
		for (var i = 0; i < _array.Length; i++)
		{
			if (!comparer.Equals(_array[i], other._array[i]))
				return false;
		}
		return true;
	}

	public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

	public override int GetHashCode()
	{
		if (_array.IsDefault)
			return 0;
		var hash = 17;
		foreach (var item in _array)
			hash = unchecked((hash * 31) + (item?.GetHashCode() ?? 0));
		return hash;
	}

	public ImmutableArray<T>.Enumerator GetEnumerator() => _array.GetEnumerator();

	IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)_array).GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable)_array).GetEnumerator();
}
