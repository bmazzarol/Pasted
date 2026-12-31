using System.Collections.Immutable;
using System.Text;
using Firebreak;
using Microsoft.CodeAnalysis;

namespace Pasted;

/// <summary>
/// Source generator for Pasted embedded files.
/// </summary>
/// <remarks>
/// The generator wires the pipeline and emits what survives it. Turning a file
/// into a model is <see cref="RenderModelBuilder" />, and the diagnostics are
/// <see cref="Descriptors" />.
/// </remarks>
#pragma warning disable RS1038
[Generator]
#pragma warning restore RS1038
public sealed class EmbeddedFilesSourceGenerator : IIncrementalGenerator
{
    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var renderModelProvider = context
            .AdditionalTextsProvider.Combine(context.AnalyzerConfigOptionsProvider)
            .Select(
                static (context, token) =>
                    RenderModelBuilder.Build(context.Left, context.Right, token)
            )
            .PartitionResults();

        context.RegisterSourceOutput(renderModelProvider, EmitPass);
    }

    /// <summary>
    /// Emits every model built in this pass. The hint names are claimed per
    /// pass, so two files that resolve to the same constant are reported
    /// instead of crashing the generator.
    /// </summary>
    /// <param name="spc">The source production context for this pass.</param>
    /// <param name="partition">The models that built, and the failures.</param>
    private static void EmitPass(
        SourceProductionContext spc,
        PartitionedResult<RenderModel> partition
    )
    {
        spc.ReportDiagnostics(partition.Errors);

        // a pass level registry, because Roslyn compares hint names
        // without regard to case and a duplicate drops the whole output
        var hintNames = new HintNameRegistry();

        // one builder for the whole pass; Render clears it before writing
        var builder = new StringBuilder();

        foreach (var model in DistinctModels(partition.Values, spc))
        {
            spc.AddSourceOrReport(
                hintNames,
                HintName(model),
                Result.Capture(
                    () => Render(builder, model),
                    exception => FailureInModel(Descriptors.GeneratorFailure, model, exception)
                )
            );
        }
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

                spc.ReportDiagnostics(
                    GenerationError.AtLine(
                        Descriptors.DuplicateEmbeddedFile,
                        string.Empty,
                        model.Path,
                        model.Text,
                        0,
                        ImmutableArray.Create(model.Path, other.Path, ConstantName(model))
                    )
                );
            }
        }

        return kept.ToImmutableList();
    }

    // A stage that throws for a reason nobody predicted has no syntax node to
    // blame, so the file the model came from gets the squiggle.
    private static GenerationError FailureInModel(
        DiagnosticDescriptor descriptor,
        RenderModel model,
        Exception exception
    ) =>
        GenerationError.AtLine(
            descriptor,
            string.Empty,
            model.Path,
            model.Text,
            0,
            ImmutableArray.Create(model.Path, exception.Message)
        );

    private static string ConstantName(RenderModel model) =>
        $"{model.Namespace}.{model.ClassName}.{model.FieldName}";

    private static string HintName(RenderModel model) => $"{ConstantName(model)}.g.cs";

    // One builder for the whole pass: Render clears it before writing, so the
    // buffer is reused across models and a model that throws cannot leak its
    // partial text into the next one.
    private static string Render(StringBuilder builder, RenderModel model)
    {
        builder.Clear();
        builder.WriteTemplate(model);
        return builder.ToString();
    }
}
