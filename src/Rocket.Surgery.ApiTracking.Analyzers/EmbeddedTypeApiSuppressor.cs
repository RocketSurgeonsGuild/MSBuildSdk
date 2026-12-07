using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Rocket.Surgery.ApiTracking.Analyzers;

/// <summary>
///     Suppresses Microsoft.CodeAnalysis.PublicApiAnalyzers' RS0016 (public) and RS0051 (internal) "not part of the declared API" for
///     symbols declared in a type marked <c>[Microsoft.CodeAnalysis.Embedded]</c>, and for that attribute type itself.
/// </summary>
/// <remarks>
///     Embedded types are private copies a compiler, generator or source package compiles into each assembly (the JetBrains annotations,
///     a generator's attributes, polyfills): they aren't part of the assembly's API, and the copies would otherwise fill the tracking
///     files. A suppressed diagnostic is also left out by the api-tracking tool.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class EmbeddedTypeApiSuppressor : DiagnosticSuppressor
{
    private const string EmbeddedAttributeName = "Microsoft.CodeAnalysis.EmbeddedAttribute";

    private const string Justification =
        "Types marked [Microsoft.CodeAnalysis.Embedded] are private copies compiled into each assembly, not part of its declared API";

    internal static readonly SuppressionDescriptor PublicApi = new("RSGAPI0001", "RS0016", Justification);
    internal static readonly SuppressionDescriptor InternalApi = new("RSGAPI0002", "RS0051", Justification);

    /// <inheritdoc />
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } = ImmutableArray.Create(PublicApi, InternalApi);

    /// <inheritdoc />
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (var diagnostic in context.ReportedDiagnostics)
        {
            var descriptor = diagnostic.Id switch
            {
                "RS0016" => PublicApi,
                "RS0051" => InternalApi,
                _ => null,
            };
            if (descriptor is null || diagnostic.Location.SourceTree is not { } tree) continue;

            var model = context.GetSemanticModel(tree);
            var node = tree.GetRoot(context.CancellationToken).FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            ISymbol? symbol = null;
            for (var current = node; current is not null && symbol is null; current = current.Parent)
            {
                symbol = model.GetDeclaredSymbol(current, context.CancellationToken);
            }

            if (symbol is not null && IsEmbedded(symbol))
            {
                context.ReportSuppression(Suppression.Create(descriptor, diagnostic));
            }
        }
    }

    private static bool IsEmbedded(ISymbol symbol)
    {
        for (var type = symbol as INamedTypeSymbol ?? symbol.ContainingType; type is not null; type = type.ContainingType)
        {
            if (IsEmbeddedAttribute(type)) return true;
            foreach (var attribute in type.GetAttributes())
            {
                if (attribute.AttributeClass is { } attributeClass && IsEmbeddedAttribute(attributeClass)) return true;
            }
        }

        return false;
    }

    // Compared by name: a compilation can see several copies of the attribute (its own and the ones source packages add).
    private static bool IsEmbeddedAttribute(INamedTypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::" + EmbeddedAttributeName;
}
