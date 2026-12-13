using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Firebreak;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Pasted.Extensions;

namespace Pasted;

/// <summary>
/// Source generator for Pasted embedded files.
/// </summary>
#pragma warning disable RS1038
[Generator]
#pragma warning restore RS1038
public sealed class EmbeddedFilesSourceGenerator : IIncrementalGenerator
{
    private const string DefaultNamespace = "Pasted";
    private const string DefaultClassName = "EmbeddedFiles";
    private const string DiagnosticCategory = "Pasted";

    /// <summary>
    /// An additional file sets <c>embed</c> to something that is not a boolean.
    /// </summary>
    private static readonly DiagnosticDescriptor InvalidEmbedOption = new DiagnosticDescriptor(
        "PASTED001",
        "Embed option error",
        "The embed option for {0} is '{1}', which is not a boolean. The file was not embedded.",
        DiagnosticCategory,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    /// <summary>
    /// The namespace, class name or field name an additional file asks for is
    /// not something C# can compile.
    /// </summary>
    private static readonly DiagnosticDescriptor InvalidGeneratedName = new DiagnosticDescriptor(
        "PASTED002",
        "Generated name error",
        "{0} is not a valid C# identifier, so {1} cannot be embedded. Check the {2} option.",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// Two additional files resolve to the same generated constant.
    /// </summary>
    private static readonly DiagnosticDescriptor DuplicateEmbeddedFile = new DiagnosticDescriptor(
        "PASTED003",
        "Duplicate embedded file",
        "{0} and {1} both embed as {2}. Set the name option so each file has its own constant.",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A stage of the generator threw something it should not have.
    /// </summary>
    private static readonly DiagnosticDescriptor GeneratorFailure = new DiagnosticDescriptor(
        "PASTED004",
        "Generator failure",
        "The Pasted generator failed for {0}: {1}",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var renderModelProvider = context
            .AdditionalTextsProvider.Combine(context.AnalyzerConfigOptionsProvider)
            .Select(
                static (context, token) => BuildRenderModel(context.Item1, context.Item2, token)
            )
            .PartitionResults();

        context.RegisterSourceOutput(
            renderModelProvider,
            (spc, partition) =>
            {
                spc.ReportDiagnostics(partition.Errors);

                // a pass level registry, because Roslyn compares hint names
                // without regard to case and a duplicate drops the whole output
                var hintNames = new HintNameRegistry();

                foreach (var model in DistinctModels(partition.Values, spc))
                {
                    spc.AddSourceOrReport(
                        hintNames,
                        HintName(model),
                        FirebreakPipeline.Capture(
                            () => Render(model),
                            exception =>
                                FailureInFile(GeneratorFailure, model.Path, model.Text, exception)
                        )
                    );
                }
            }
        );
    }

    private static Result<RenderModel> BuildRenderModel(
        AdditionalText file,
        AnalyzerConfigOptionsProvider optionsProvider,
        CancellationToken token
    )
    {
        // read the file outside the stage so a failure inside it still has a
        // file to point at
        var text = TextOf(file, token);

        return FirebreakPipeline.Capture(
            () =>
            {
                var options = optionsProvider.GetOptions(file);

                if (!options.TryGetValue(ConfigOptions.Embed, out var embedValue))
                {
                    return NotEmbedded(file, text);
                }

                if (!bool.TryParse(embedValue, out var embed))
                {
                    throw new LocatedFailureException(
                        InvalidEmbedOption.FailFile(
                            $"The embed option for {file.Path} is '{embedValue}', which is not a boolean.",
                            file.Path,
                            text,
                            FirstLineSpan(text),
                            ImmutableArray.Create(file.Path, embedValue)
                        )
                    );
                }

                if (!embed)
                {
                    return NotEmbedded(file, text);
                }

                var namespaceName = options.TryGetValue(ConfigOptions.Namespace, out var ns)
                    ? ns
                    : DefaultNamespace;
                var className = options.TryGetValue(ConfigOptions.ClassName, out var cn)
                    ? cn
                    : DefaultClassName;
                var fieldName = options.TryGetValue(ConfigOptions.FieldName, out var fn)
                    ? fn
                    : DerivedFieldName(file.Path);

                if (!IsValidNamespace(namespaceName))
                {
                    throw IdentifierFailure(
                        InvalidGeneratedName,
                        namespaceName,
                        file,
                        text,
                        "namespace"
                    );
                }

                if (!IsValidIdentifier(className))
                {
                    throw IdentifierFailure(
                        InvalidGeneratedName,
                        className,
                        file,
                        text,
                        "class_name"
                    );
                }

                if (!IsValidIdentifier(fieldName))
                {
                    throw IdentifierFailure(InvalidGeneratedName, fieldName, file, text, "name");
                }

                var content = text.ToString().Replace("\"", "\"\"");
                var visibility = options.IsEnabled(ConfigOptions.Public) ? "public" : "internal";

                return new RenderModel(
                    file.Path,
                    namespaceName,
                    className,
                    fieldName,
                    content,
                    visibility,
                    text,
                    true
                );
            },
            exception => FailureInFile(GeneratorFailure, file.Path, text, exception)
        );
    }

    // A stage that throws for a reason nobody predicted has no syntax node to
    // blame, so the additional file it was reading gets the squiggle.
    private static GenerationError FailureInFile(
        DiagnosticDescriptor descriptor,
        string path,
        SourceText text,
        Exception exception
    ) =>
        GenerationError.AtFile(
            descriptor,
            exception.Message,
            path,
            text,
            FirstLineSpan(text),
            ImmutableArray.Create(path, exception.Message)
        );

    private static SourceText TextOf(AdditionalText file, CancellationToken token)
    {
        try
        {
            return file.GetText(token) ?? SourceText.From(string.Empty);
        }
        catch (Exception)
        {
            // the text is only needed to put the diagnostic somewhere. A file
            // that cannot be read still names itself in the failure
            return SourceText.From(string.Empty);
        }
    }

    private static LocatedFailureException IdentifierFailure(
        DiagnosticDescriptor descriptor,
        string name,
        AdditionalText file,
        SourceText text,
        string option
    )
    {
        return new LocatedFailureException(
            descriptor.FailFile(
                $"{name} is not a valid C# identifier, so {file.Path} cannot be embedded. Check the {option} option.",
                file.Path,
                text,
                FirstLineSpan(text),
                ImmutableArray.Create(name, file.Path, option)
            )
        );
    }

    /// <summary>
    /// Keeps the files that generate something, and reports the ones that would
    /// generate the same constant twice.
    /// </summary>
    private static ImmutableList<RenderModel> DistinctModels(
        ImmutableArray<RenderModel> models,
        SourceProductionContext spc
    )
    {
        var embedded = models.Where(static model => model.Embedded).ToImmutableArray();
        if (embedded.IsEmpty)
        {
            return ImmutableList<RenderModel>.Empty;
        }

        var kept = new List<RenderModel>();

        foreach (
            var group in embedded.GroupBy(
                static model => HintName(model),
                StringComparer.OrdinalIgnoreCase
            )
        )
        {
            var members = group.ToList();
            if (members.Count == 1)
            {
                kept.Add(members[0]);
                continue;
            }

            foreach (var model in members)
            {
                var other = members.First(candidate =>
                    !string.Equals(candidate.Path, model.Path, StringComparison.Ordinal)
                );

                spc.ReportDiagnostic(
                    DuplicateEmbeddedFile
                        .FailFile(
                            $"{model.Path} and {other.Path} both embed as {ConstantName(model)}. Set the name option so each file has its own constant.",
                            model.Path,
                            model.Text,
                            FirstLineSpan(model.Text),
                            ImmutableArray.Create(model.Path, other.Path, ConstantName(model))
                        )
                        .ToDiagnostic()
                );
            }
        }

        return kept.ToImmutableList();
    }

    private static string ConstantName(RenderModel model) =>
        $"{model.Namespace}.{model.ClassName}.{model.FieldName}";

    private static string HintName(RenderModel model) => $"{ConstantName(model)}.g.cs";

    private static string Render(RenderModel model)
    {
        var builder = new StringBuilder();
        builder.WriteTemplate(model);
        return builder.ToString();
    }

    private static RenderModel NotEmbedded(AdditionalText file, SourceText text) =>
        new RenderModel(
            file.Path,
            DefaultNamespace,
            DefaultClassName,
            string.Empty,
            string.Empty,
            "internal",
            text,
            false
        );

    private static string DerivedFieldName(string path) =>
        Path.GetFileNameWithoutExtension(path).Replace('-', '_').Replace('.', '_');

    private static bool IsValidNamespace(string value)
    {
        if (value is null || value.Length == 0)
        {
            return false;
        }

        return value.Split('.').All(segment => IsValidIdentifier(segment));
    }

    private static bool IsValidIdentifier(string value)
    {
        if (value is null || value.Length == 0)
        {
            return false;
        }

        // Letting the compiler parse the declaration is cheaper, and more
        // accurate, than keeping a table of reserved words: a dash, a leading
        // digit or a keyword all produce a parse error here.
        var tree = CSharpSyntaxTree.ParseText($"internal static class {value} {{ }}");
        if (
            tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
        )
        {
            return false;
        }

        // a parse that comes back as anything other than one bare name is not a
        // name. Item<T> parses, but as a generic class, and it cannot be a field
        var declaration = tree.GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .ToList();

        return declaration.Count == 1
            && string.Equals(declaration[0].Identifier.Text, value, StringComparison.Ordinal)
            && declaration[0].TypeParameterList is null
            && declaration[0].Members.Count == 0;
    }

    private static TextSpan FirstLineSpan(SourceText text)
    {
        if (text.Length == 0)
        {
            return new TextSpan(0, 0);
        }

        var end = text.ToString().IndexOf('\n');
        if (end < 0)
        {
            end = text.Length;
        }

        return new TextSpan(0, Math.Max(end, 1));
    }
}
