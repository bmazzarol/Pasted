using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Pasted.Tests;

public sealed class GeneratorFailureTests
{
    private sealed record TestFile(
        string Path,
        string Content,
        ImmutableArray<(string Key, string Value)> Options
    );

    private static (ImmutableArray<Diagnostic> Diagnostics, ImmutableList<string> Generated) Run(
        ImmutableArray<TestFile> files
    )
    {
        var additionalTexts = files
            .Select(file =>
                (AdditionalText)new TestAdditionalFile(file.Path, SourceText.From(file.Content))
            )
            .ToImmutableArray();

        var options = files.ToDictionary(
            file => file.Path,
            file => file.Options,
            StringComparer.Ordinal
        );

        var compilation = CSharpCompilation.Create(
            "name",
            [],
            [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var driver = CSharpGeneratorDriver
            .Create(new EmbeddedFilesSourceGenerator())
            .AddAdditionalTexts(additionalTexts)
            .WithUpdatedAnalyzerConfigOptions(new TestAnalyzerConfigOptionsProvider(options));

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);

        var generated = updated.SyntaxTrees.Select(tree => tree.ToString()).ToImmutableList();

        return (diagnostics, generated);
    }

    [Fact(
        DisplayName = "Files whose generated names differ only in case are reported as a collision"
    )]
    public void HintNamesThatDifferOnlyInCaseCollide()
    {
        var (diagnostics, generated) = Run([
            new TestFile("Templates/Report.txt", "one", [("embed", "true")]),
            new TestFile("Templates/report.md", "two", [("embed", "true")]),
        ]);

        // Roslyn compares hint names without regard to case, so these two files
        // would have crashed the generator if Pasted had not caught it
        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));

        var duplicates = diagnostics.Where(d => Is("PASTED003", d)).ToList();
        Assert.Equal(2, duplicates.Count);

        foreach (var diagnostic in duplicates)
        {
            Assert.NotEqual(Location.None, diagnostic.Location);
        }

        Assert.Empty(generated);
    }

    [Fact(DisplayName = "A stage that throws is reported in the file it was reading")]
    public void UnexpectedStageFailureIsLocatedInTheFile()
    {
        ImmutableArray<TestFile> files =
        [
            new TestFile("Templates/Greet.txt", "hello", [("embed", "true")]),
        ];
        var additionalTexts = files
            .Select(file =>
                (AdditionalText)new TestAdditionalFile(file.Path, SourceText.From(file.Content))
            )
            .ToImmutableArray();

        var compilation = CSharpCompilation.Create(
            "name",
            [],
            [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var driver = CSharpGeneratorDriver
            .Create(new EmbeddedFilesSourceGenerator())
            .AddAdditionalTexts(additionalTexts)
            .WithUpdatedAnalyzerConfigOptions(new ThrowingOptionsProvider());

        driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out _,
            out var diagnostics,
            TestContext.Current.CancellationToken
        );

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));

        var failure = diagnostics.FirstOrDefault(diagnostic => Is("PASTED004", diagnostic));
        Assert.NotNull(failure);
        Assert.NotEqual(Location.None, failure.Location);
        Assert.Contains(
            "Templates/Greet.txt",
            failure.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    private static bool Is(string id, Diagnostic diagnostic) =>
        diagnostic.Id.Equals(id, StringComparison.Ordinal);

    [Fact(
        DisplayName = "An embed option that is not a boolean is reported in the file it was set for"
    )]
    public void UnparsableEmbedOptionIsReported()
    {
        var (diagnostics, generated) = Run([
            new TestFile("Templates/Greet.txt", "hello", [("embed", "yes")]),
        ]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("PASTED001", d));
        Assert.NotNull(diagnostic);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains(
            "Templates/Greet.txt",
            diagnostic.Location.GetLineSpan().Path,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "'yes'",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.Empty(generated);
    }

    [Fact(DisplayName = "A file name that is not a valid identifier is reported, not swallowed")]
    public void InvalidDerivedNameIsReported()
    {
        var (diagnostics, generated) = Run([
            new TestFile("Templates/2024-report.txt", "hello", [("embed", "true")]),
        ]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("PASTED002", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "2024_report",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "name",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.Empty(generated);
    }

    [Fact(DisplayName = "A class name that is not a valid identifier is reported")]
    public void InvalidClassNameIsReported()
    {
        var (diagnostics, generated) = Run([
            new TestFile(
                "Templates/Greet.txt",
                "hello",
                [("embed", "true"), ("class_name", "My-Files")]
            ),
        ]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("PASTED002", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "class_name",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.Empty(generated);
    }

    [Fact(DisplayName = "A name that is more than a single identifier is reported")]
    public void NameThatParsesAsMoreThanAnIdentifierIsReported()
    {
        var (diagnostics, generated) = Run([
            new TestFile("Templates/Greet.txt", "hello", [("embed", "true"), ("name", "Item<T>")]),
        ]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("PASTED002", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "Item<T>",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.Empty(generated);
    }

    [Fact(DisplayName = "Two files whose derived names collide are reported")]
    public void DerivedNameCollisionIsReported()
    {
        var (diagnostics, generated) = Run([
            new TestFile("Templates/report.txt", "one", [("embed", "true")]),
            new TestFile("Templates/report.md", "two", [("embed", "true")]),
        ]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));

        var duplicates = diagnostics.Where(d => Is("PASTED003", d)).ToList();
        Assert.Equal(2, duplicates.Count);
        Assert.Empty(generated);
    }

    [Fact(DisplayName = "A file that does not collide still generates when others do")]
    public void UniqueFilesGenerateWhenDuplicatesAreReported()
    {
        var (diagnostics, generated) = Run([
            new TestFile("Templates/One.txt", "one", [("embed", "true"), ("name", "same")]),
            new TestFile("Templates/Two.txt", "two", [("embed", "true"), ("name", "same")]),
            new TestFile("Templates/Three.txt", "three", [("embed", "true"), ("name", "other")]),
        ]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));
        Assert.Equal(2, diagnostics.Count(d => Is("PASTED003", d)));

        var duplicates = diagnostics.Where(d => Is("PASTED003", d)).ToList();
        Assert.Equal(2, duplicates.Count);

        foreach (var diagnostic in duplicates)
        {
            var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
            Assert.Contains("One.txt", message, StringComparison.Ordinal);
            Assert.Contains("Two.txt", message, StringComparison.Ordinal);
        }

        Assert.Single(generated);
        Assert.Contains("const string other", generated[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "A file without the embed option is skipped quietly")]
    public void NotEmbeddedFilesAreSkipped()
    {
        var (diagnostics, generated) = Run([new TestFile("Templates/Greet.txt", "hello", [])]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));
        Assert.Empty(diagnostics);
        Assert.Empty(generated);
    }

    [Fact(DisplayName = "A valid configuration still generates a constant")]
    public void ValidConfigurationGenerates()
    {
        var (diagnostics, generated) = Run([
            new TestFile(
                "Templates/Greet.txt",
                "hello",
                [("embed", "true"), ("name", "greeting"), ("public", "true")]
            ),
        ]);

        Assert.DoesNotContain(diagnostics, diagnostic => Is("AD0001", diagnostic));
        Assert.Single(generated);
        Assert.Contains("public const string greeting", generated[0], StringComparison.Ordinal);
    }

    private sealed class TestAdditionalFile(string path, SourceText text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => text;
    }

    private sealed class TestAnalyzerConfigOptionsProvider(
        Dictionary<string, ImmutableArray<(string Key, string Value)>> options
    ) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => throw new NotSupportedException();

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            throw new NotSupportedException();

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            new TestAnalyzerConfigOptions(
                options.TryGetValue(textFile.Path, out var values)
                    ? values
                    : ImmutableArray<(string, string)>.Empty
            );
    }

    private sealed class ThrowingOptionsProvider : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions =>
            throw new InvalidOperationException("the options provider is broken");

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            throw new InvalidOperationException("the options provider is broken");

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            throw new InvalidOperationException("the options provider is broken");
    }

    private sealed class TestAnalyzerConfigOptions(
        ImmutableArray<(string Key, string Value)> values
    ) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            foreach (var candidate in values)
            {
                if (string.Equals(candidate.Key, key, StringComparison.Ordinal))
                {
                    value = candidate.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }
    }
}
