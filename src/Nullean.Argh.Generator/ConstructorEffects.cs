using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nullean.Argh;

/// <summary>
/// What the body of a constructor may set, by syntax alone. It decides which defaults are read at run time, so unlike other bodies
/// it can change the CLI.
/// </summary>
internal static class ConstructorEffects
{
	/// <summary>Stands for every member: the constructor calls a method of its own type, which may set any.</summary>
	public const string Any = "*";

	/// <summary>The names on the left of an assignment, or passed by reference.</summary>
	public static HashSet<string> Of(ConstructorDeclarationSyntax constructor)
	{
		var names = new HashSet<string>(StringComparer.Ordinal);
		foreach (var node in ((SyntaxNode?)constructor.Body ?? constructor.ExpressionBody)?.DescendantNodes() ?? [])
		{
			switch (node)
			{
				case AssignmentExpressionSyntax assignment:
					Add(assignment.Left);
					break;
				case ArgumentSyntax argument when !argument.RefKindKeyword.IsKind(SyntaxKind.None):
					Add(argument.Expression);
					break;
				case InvocationExpressionSyntax { Expression: SimpleNameSyntax { Identifier.Text: not "nameof" } }:
				case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: InstanceExpressionSyntax } }:
					names.Add(Any);
					break;
			}
		}
		return names;

		void Add(SyntaxNode target)
		{
			foreach (var name in target.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
				names.Add(name.Identifier.ValueText);
		}
	}
}
