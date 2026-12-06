using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.Generators.Tests;

public sealed class EnumDescriptionGeneratorTests
{
    private const string Source = """
        using System.ComponentModel;

        namespace Sample
        {
            public enum Rating
            {
                Perfect,
                [Description("Bad")]
                Fail,
                [Description("Say \"hi\"")]
                Quoted,
                Alias = Perfect,
            }

            internal enum Hidden { One }

            public class Outer
            {
                public enum Nested { [Description("Inner")] Value }

                private enum Private { Value }
            }

            public static class Probe
            {
                public static string[] Read() =>
                [
                    Rating.Perfect.GetDescription(),
                    Rating.Fail.GetDescription(),
                    Rating.Quoted.GetDescription(),
                    ((Rating)99).GetDescription(),
                    Hidden.One.GetDescription(),
                    Outer.Nested.Value.GetDescription(),
                ];
            }
        }
        """;

    [Fact]
    public void GetDescription_IsTheDescriptionText_OrTheMemberName()
    {
        var (compilation, generated) = Run(Source);

        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        Probe(compilation).ShouldBe(["Perfect", "Bad", "Say \"hi\"", "99", "One", "Inner"]);
        generated.ShouldContain(text => text.Contains("public static class RatingDescriptionExtensions"));
        generated.ShouldContain(text => text.Contains("internal static class HiddenDescriptionExtensions"));
        generated.ShouldContain(text => text.Contains("public static class OuterNestedDescriptionExtensions"));
    }

    [Fact]
    public void PrivateNestedEnum_HasNoGetDescription()
    {
        var (_, generated) = Run(Source);

        generated.ShouldNotContain(text => text.Contains("OuterPrivateDescriptionExtensions"));
    }

    private static (Compilation Compilation, string[] Generated) Run(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(File.Exists)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "EnumDescriptionTests",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        CSharpGeneratorDriver
            .Create(new EnumDescriptionGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var generated = output.SyntaxTrees.Skip(1).Select(tree => tree.GetText().ToString()).ToArray();
        return (output, generated);
    }

    private static string[] Probe(Compilation compilation)
    {
        using var stream = new MemoryStream();
        compilation.Emit(stream).Success.ShouldBeTrue();
        var assembly = Assembly.Load(stream.ToArray());
        return (string[])assembly.GetType("Sample.Probe")!.GetMethod("Read")!.Invoke(null, null)!;
    }
}
