using Microsoft.CodeAnalysis;

namespace Pasted;

/// <summary>
/// Every diagnostic Pasted can report, so a file that cannot be embedded points
/// at the file that caused it instead of crashing the generator with AD0001.
/// </summary>
internal static class Descriptors
{
    private const string Category = "Pasted";

    /// <summary>
    /// An additional file sets <c>embed</c> to something that is not a boolean.
    /// </summary>
    internal static readonly DiagnosticDescriptor InvalidEmbedOption = new DiagnosticDescriptor(
        "PASTED001",
        "Embed option error",
        "The embed option for {0} is '{1}', which is not a boolean. The file was not embedded.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    /// <summary>
    /// The namespace, class name or field name an additional file asks for is
    /// not something C# can compile.
    /// </summary>
    internal static readonly DiagnosticDescriptor InvalidGeneratedName = new DiagnosticDescriptor(
        "PASTED002",
        "Generated name error",
        "{0} is not a valid C# identifier, so {1} cannot be embedded. Check the {2} option.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// Two additional files resolve to the same generated constant.
    /// </summary>
    internal static readonly DiagnosticDescriptor DuplicateEmbeddedFile = new DiagnosticDescriptor(
        "PASTED003",
        "Duplicate embedded file",
        "{0} and {1} both embed as {2}. Set the name option so each file has its own constant.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A stage of the generator threw something it should not have.
    /// </summary>
    internal static readonly DiagnosticDescriptor GeneratorFailure = new DiagnosticDescriptor(
        "PASTED004",
        "Generator failure",
        "The Pasted generator failed for {0}: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
