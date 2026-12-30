using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nullean.Argh;

/// <summary>
/// Treats two compilations as equal when they differ only in code that cannot change the CLI: the bodies of methods and
/// accessors that register nothing, ordinary comments and whitespace. Of a constructor's body, what it sets does count. As the comparer of the pipeline's compilation input
/// it stops the pipeline before any semantic analysis when someone types in the body of a handler.
/// </summary>
/// <remarks>
/// Everything else counts as a change: declarations, attributes, initializers, doc comments, directives, options and
/// references. An unneeded analysis only costs time, but a missed one leaves stale generated code.
/// </remarks>
internal sealed class DeclarationComparer(Func<SyntaxNode, bool> isRegistration) : IEqualityComparer<Compilation>
{
	public bool Equals(Compilation? x, Compilation? y) => SameDeclarations(x, y, []);

	public int GetHashCode(Compilation compilation) => compilation.AssemblyName?.GetHashCode() ?? 0;

	/// <param name="before">The compilation the pipeline holds.</param>
	/// <param name="after">The compilation of this run.</param>
	/// <param name="compared">Results so far. Projects often reference the same project along several paths.</param>
	private bool SameDeclarations(Compilation? before, Compilation? after, Dictionary<(Compilation, Compilation), bool> compared)
	{
		if (ReferenceEquals(before, after))
			return true;
		if (before is not CSharpCompilation || after is not CSharpCompilation)
			return false;
		if (compared.TryGetValue((before, after), out var known))
			return known;

		var same = before.AssemblyName == after.AssemblyName && before.Options.Equals(after.Options) && SameReferences(before, after, compared) && SameTrees(
			before,
			after
		);
		compared[(before, after)] = same;
		return same;
	}

	private bool SameReferences(Compilation before, Compilation after, Dictionary<(Compilation, Compilation), bool> compared)
	{
		var (oldReferences, references) = (before.ExternalReferences, after.ExternalReferences);
		if (oldReferences.Length != references.Length)
			return false;
		for (var i = 0; i < references.Length; i++)
		{
			if (ReferenceEquals(oldReferences[i], references[i]))
				continue;
			if (oldReferences[i] is not CompilationReference oldProject || references[i] is not CompilationReference project)
				return false;
			if (!oldProject.Properties.Equals(project.Properties) || !SameDeclarations(oldProject.Compilation, project.Compilation, compared))
				return false;
		}
		return true;
	}

	private bool SameTrees(Compilation before, Compilation after)
	{
		using var oldTrees = before.SyntaxTrees.GetEnumerator();
		using var trees = after.SyntaxTrees.GetEnumerator();
		while (true)
		{
			var hasOld = oldTrees.MoveNext();
			if (hasOld != trees.MoveNext())
				return false;
			if (!hasOld)
				return true;
			if (!ReferenceEquals(oldTrees.Current, trees.Current) && !SameDeclarations(oldTrees.Current, trees.Current))
				return false;
		}
	}

	private bool SameDeclarations(SyntaxTree before, SyntaxTree after)
	{
		if (before.FilePath != after.FilePath || !before.Options.Equals(after.Options))
			return false;

		// An explicit stack, because a long fluent chain of registrations nests deeply.
		var pending = new Stack<(SyntaxNodeOrToken Before, SyntaxNodeOrToken After)>();
		pending.Push((before.GetRoot(), after.GetRoot()));
		while (pending.Count > 0)
		{
			var (old, current) = pending.Pop();
			// The IDE's parser reuses every node an edit doesn't touch, so this skips nearly all of the file.
			if (old.IsIncrementallyIdenticalTo(current))
				continue;
			if (old.RawKind != current.RawKind || old.IsMissing != current.IsMissing)
				return false;
			if (old.IsToken)
			{
				if (old.AsToken().Text != current.AsToken().Text || !SameTrivia(old.AsToken(), current.AsToken()))
					return false;
				continue;
			}
			if (IsBodyWithoutRegistrations(old.AsNode()!) && IsBodyWithoutRegistrations(current.AsNode()!))
			{
				if (SameEffects(old.Parent, current.Parent))
					continue;
				return false;
			}

			var (oldChildren, children) = (old.ChildNodesAndTokens(), current.ChildNodesAndTokens());
			if (oldChildren.Count != children.Count)
				return false;
			for (var i = 0; i < children.Count; i++)
				pending.Push((oldChildren[i], children[i]));
		}
		return true;
	}

	/// <summary>
	/// The body of a member or a local function that registers no commands. One that holds a directive doesn't count, since
	/// <c>#nullable</c> and the like also apply to the code after it.
	/// </summary>
	private bool IsBodyWithoutRegistrations(SyntaxNode node) =>
		node is BlockSyntax or ArrowExpressionClauseSyntax &&
			node.Parent is BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax &&
			!node.ContainsDirectives && !node.DescendantNodes().Any(isRegistration);

	/// <summary>Whether two bodies, when they are those of a constructor, set the same members.</summary>
	private static bool SameEffects(SyntaxNode? before, SyntaxNode? after) =>
		before is not ConstructorDeclarationSyntax old || after is not ConstructorDeclarationSyntax current || ConstructorEffects.Of(old).SetEquals(
			ConstructorEffects.Of(current)
		);

	/// <summary>Compares doc comments and directives, the only trivia that matters outside a body.</summary>
	private static bool SameTrivia(SyntaxToken before, SyntaxToken after)
	{
		return (!before.HasLeadingTrivia && !after.HasLeadingTrivia) || Relevant(before).SequenceEqual(Relevant(after), StringComparer.Ordinal);

		static IEnumerable<string> Relevant(SyntaxToken token)
		{
			var trivia = token.LeadingTrivia.Where(static t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia)).ToList();
			// Without a documentation file, doc comments are parsed as ordinary ones, and any comment after one hides it.
			if (!trivia.Any(static t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) && t.ToString().StartsWith("///", StringComparison.Ordinal)))
				trivia.RemoveAll(static t => !t.HasStructure);
			return trivia.Select(static t => t.ToFullString());
		}
	}
}
