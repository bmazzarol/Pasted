using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Firebreak;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Pasted;

/// <summary>
/// Turns an additional file and its analyzer configuration into the render
/// model, or into the located failure that stops it being embedded.
/// </summary>
/// <remarks>
/// Every option is optional, so a missing one falls back to the documented
/// default rather than failing. The three generated names are checked together
/// and every bad one is reported, because a file that needs three edits should
/// hear about all three at once rather than one per generator run.
/// </remarks>
internal static class RenderModelBuilder
{
    private const string DefaultNamespace = "Pasted";
    private const string DefaultClassName = "EmbeddedFiles";

    /// <summary>
    /// The render model for <paramref name="file" />, or the failure that stops
    /// it being embedded.
    /// </summary>
    /// <param name="file">The additional file to embed.</param>
    /// <param name="optionsProvider">The provider that holds the file's options.</param>
    /// <param name="token">The cancellation token from the driver.</param>
    /// <returns>Ok with the model, or Err with every reason it cannot be embedded.</returns>
    internal static Result<RenderModel> Build(
        AdditionalText file,
        AnalyzerConfigOptionsProvider optionsProvider,
        CancellationToken token
    )
    {
        // read the file outside the stage so a failure inside it still has a
        // file to point at
        var text = TextOf(file, token);

        return Result
            .Capture(
                () => Model(file, optionsProvider, text),
                exception =>
                    Descriptors.GeneratorFailure.FailLine(file, 0, file.Path, exception.Message)
            )
            .FlatMap(model =>
                // a file that is not embedded carries no names to check, so the
                // guards only run against a model that will generate
                model.Embedded
                    ? ValidateNames(model, file)
                    : Result.Ok(model)
            );
    }

    /// <summary>
    /// Every name the generated declaration cannot carry, reported together so
    /// one file edit does not hide the next.
    /// </summary>
    private static Result<RenderModel> ValidateNames(RenderModel model, AdditionalText file) =>
        Result.Validate(
            model,
            m =>
                ValidNamespace(m.Namespace)
                    ? null
                    : InvalidName(m.Namespace, file, ConfigOptions.Namespace),
            m =>
                ValidIdentifier(m.ClassName)
                    ? null
                    : InvalidName(m.ClassName, file, ConfigOptions.ClassName),
            m =>
                ValidIdentifier(m.FieldName)
                    ? null
                    : InvalidName(m.FieldName, file, ConfigOptions.FieldName)
        );

    /// <summary>
    /// The model for a file. A missing name option falls back to its documented
    /// default rather than failing, and a malformed embed option fails the file.
    /// </summary>
    private static RenderModel Model(
        AdditionalText file,
        AnalyzerConfigOptionsProvider optionsProvider,
        SourceText text
    )
    {
        var options = optionsProvider.GetOptions(file);

        // a file is embedded only when it asks to be, so a missing or false
        // option is quiet and a malformed one is not
        if (!options.TryGetValue(ConfigOptions.Embed, out var embedValue))
        {
            return NotEmbedded(file, text);
        }

        if (!bool.TryParse(embedValue, out var embed))
        {
            throw new LocatedFailureException(
                Descriptors.InvalidEmbedOption.FailLine(file, 0, file.Path, embedValue)
            );
        }

        if (!embed)
        {
            return NotEmbedded(file, text);
        }

        return new RenderModel(
            file.Path,
            options
                .TryGetString(ConfigOptions.Namespace, Descriptors.InvalidGeneratedName)
                .UnwrapOr(DefaultNamespace),
            options
                .TryGetString(ConfigOptions.ClassName, Descriptors.InvalidGeneratedName)
                .UnwrapOr(DefaultClassName),
            options
                .TryGetString(ConfigOptions.FieldName, Descriptors.InvalidGeneratedName)
                .UnwrapOr(DerivedFieldName(file.Path)),
            text.ToString().Replace("\"", "\"\""),
            options.IsEnabled(ConfigOptions.Public) ? "public" : "internal",
            text,
            true
        );
    }

    /// <summary>
    /// A name the generated declaration cannot carry, located at the file that
    /// asked for it.
    /// </summary>
    private static GenerationError InvalidName(string name, AdditionalText file, string option) =>
        Descriptors.InvalidGeneratedName.FailLine(file, 0, name, file.Path, option);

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

    private static bool ValidNamespace(string value)
    {
        if (value is null || value.Length == 0)
        {
            return false;
        }

        return value.Split('.').All(segment => ValidIdentifier(segment));
    }

    private static bool ValidIdentifier(string value)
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
}
