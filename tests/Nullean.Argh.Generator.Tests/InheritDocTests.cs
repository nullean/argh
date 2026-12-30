using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Argh.Generator.Tests;

/// <summary><c>&lt;inheritdoc/&gt;</c> gives the docs of the member it names, or else of the interface or base member.</summary>
public class InheritDocTests
{
	private const string Library =
		"""
		namespace Lib;

		public abstract class DeleterBase
		{
			/// <summary>Deletes.</summary>
			/// <param name="path">-p, --path, --from, What to delete.</param>
			public abstract void Delete(string path);
		}
		""";

	private const string App =
		"""
		using Nullean.Argh;
		using Nullean.Argh.Builder;

		namespace App;

		public interface ICopier
		{
			/// <summary>Copies.</summary>
			/// <remarks>Keeps the source.</remarks>
			/// <param name="target">-t, --target, --to, Where to.</param>
			void Copy(string target);

			/// <summary>Copies often.</summary>
			void Copy(string target, int times);
		}

		public class Copier : ICopier
		{
			/// <inheritdoc/>
			public void Copy(string target) { }

			void ICopier.Copy(string target, int times) { }
		}

		public abstract class MoverBase
		{
			/// <summary>Moves.</summary>
			public abstract void Move(string path);
		}

		public abstract class MiddleMover : MoverBase
		{
			/// <inheritdoc/>
			public abstract override void Move(string path);
		}

		public class Mover : MiddleMover
		{
			/// <inheritdoc/>
			public override void Move(string path) { }
		}

		public abstract class UndocumentedMover : MoverBase
		{
			public abstract override void Move(string path);
		}

		public class SilentMover : UndocumentedMover
		{
			/// <inheritdoc/>
			public override void Move(string path) { }
		}

		public class UndocumentedCopier : ICopier
		{
			public virtual void Copy(string target) { }

			void ICopier.Copy(string target, int times) { }
		}

		public class SilentCopier : UndocumentedCopier
		{
			/// <inheritdoc/>
			public override void Copy(string target) { }
		}

		public class Deleter : Lib.DeleterBase
		{
			/// <inheritdoc/>
			public override void Delete(string path) { }
		}

		public static class Handlers
		{
			/// <inheritdoc cref="ICopier.Copy(string)"/>
			public static void Named(string target) { }

			/// <inheritdoc cref="ICopier.Copy(string, int)"/>
			public static void NamedOverload(string target, int times) { }

			/// <inheritdoc cref="Lib.DeleterBase.Delete(string)"/>
			public static void NamedInLibrary(string path) { }

			/// <summary>Own summary.</summary>
			/// <inheritdoc cref="Copier.Copy"/>
			public static void Own(string target) { }

			/// <summary>First. <inheritdoc cref="ICopier.Copy(string)"/></summary>
			public static void Nested(string target) { }

			/// <inheritdoc cref="CycleB"/>
			public static void CycleA() { }

			/// <summary>From the cycle.</summary>
			/// <inheritdoc cref="CycleA"/>
			public static void CycleB() { }

			public static void WithOptions([AsParameters] Options options) { }
		}

		public interface IOptions
		{
			/// <summary>-l, --level, --depth, How deep.</summary>
			int Level { get; }
		}

		public record Options : IOptions
		{
			/// <inheritdoc/>
			public int Level { get; init; }
		}

		/// <summary>Works with files.</summary>
		/// <remarks>See the manual.</remarks>
		public interface IFiles;

		/// <inheritdoc/>
		public class FileCommands : IFiles
		{
			public void List() { }
		}

		public static class CliRegistration
		{
			public static void Configure(IArghRootBuilder app) => app.REGISTRATION;
		}
		""";

	private static readonly List<MetadataReference> References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
		.Split(Path.PathSeparator)
		.Append(typeof(Nullean.Argh.Builder.IArghBuilder).Assembly.Location)
		.Distinct()
		.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p))
		.ToList();

	private static CSharpCompilation Compile(string assemblyName, string source, DocumentationMode mode, IEnumerable<MetadataReference> references) =>
		CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), new CSharpParseOptions(documentationMode: mode), assemblyName + ".cs")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
		);

	/// <summary>The code generated for one registration.</summary>
	private static string Generate(string registration, DocumentationMode mode)
	{
		var directory = Directory.CreateTempSubdirectory("argh-docs-");
		try
		{
			var path = Path.Combine(directory.FullName, "Lib.dll");
			using (var dll = File.Create(path))
			using (var xml = File.Create(Path.ChangeExtension(path, ".xml")))
				Compile("Lib", Library, DocumentationMode.Parse, References).Emit(dll, xmlDocumentationStream: xml).Success.Should().BeTrue();

			var app = Compile("App", App.Replace("REGISTRATION", registration), mode, References.Append(MetadataReference.CreateFromFile(path)));
			app.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
			var result = CSharpGeneratorDriver.Create(new CliParserGenerator()).RunGenerators(app).GetRunResult();
			return string.Join("\n", result.GeneratedTrees.Select(static t => t.ToString()));
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}

	// Without GenerateDocumentationFile the compiler doesn't parse doc comments (None).
	[Test]
	[Arguments("Map<Copier>()", "Copies.", "Where to.", "-t, --to, --target <string>")]
	[Arguments("Map<Copier>()", "Keeps the source.")]
	[Arguments("Map<Mover>()", "Moves.")]
	[Arguments("Map<SilentMover>()", "Moves.")]
	[Arguments("Map<SilentCopier>()", "Copies.", "Where to.", "-t, --to, --target <string>")]
	[Arguments("Map<Deleter>()", "Deletes.", "What to delete.", "-p, --from, --path <string>")]
	[Arguments("Map(\"named\", Handlers.Named)", "Copies.", "Where to.", "-t, --to, --target <string>")]
	[Arguments("Map(\"named\", Handlers.NamedOverload)", "Copies often.")]
	[Arguments("Map(\"named\", Handlers.NamedInLibrary)", "Deletes.", "What to delete.")]
	[Arguments("Map(\"own\", Handlers.Own)", "Own summary.", "Keeps the source.", "Where to.")]
	[Arguments("Map(\"nested\", Handlers.Nested)", "First. Copies.")]
	[Arguments("Map(\"cycle\", Handlers.CycleA)", "From the cycle.")]
	[Arguments("Map(\"options\", Handlers.WithOptions)", "How deep.", "-l, --depth, --level <int>")]
	[Arguments("MapNamespace<FileCommands>(\"files\")", "Works with files.", "See the manual.")]
	public void Docs_are_inherited(string registration, params string[] expected)
	{
		foreach (var mode in new[] { DocumentationMode.None, DocumentationMode.Parse })
		{
			var generated = Generate(registration, mode);
			foreach (var text in expected)
				generated.Should().Contain(text);
			generated.Should().NotContain("inheritdoc");
		}
	}

	[Test]
	public void Own_tags_win_over_inherited_ones() => Generate("Map(\"own\", Handlers.Own)", DocumentationMode.None).Should().NotContain("Copies.");
}
