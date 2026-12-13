using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Liaison.Mediator.SourceGenerators;

/// <summary>
/// Generates <c>Liaison.Mediator.Generated.LiaisonMediatorDispatch</c>: a dispatch table with one
/// entry per request and notification type, for <c>services.AddMediator(LiaisonMediatorDispatch.Table)</c>.
/// </summary>
/// <remarks>
/// Discovery is by message type, never by handler: registration stays explicit and in user code.
/// A type gets an entry when it is declared in this compilation, or named by
/// <c>[assembly: LiaisonMediatorInclude(typeof(...))]</c>, and implements
/// <c>IRequest&lt;TResponse&gt;</c> or <c>INotification</c>.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class DispatchTableGenerator : IIncrementalGenerator
{
    private const string IncludeAttributeMetadataName = "Liaison.Mediator.LiaisonMediatorIncludeAttribute";

    // The factory surface the generated code calls. Absent before Liaison.Mediator 1.2.
    private const string DispatchFactoryMetadataName = "Liaison.Mediator.MediatorDispatch";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // A type can only implement an interface through a base list, so the syntax filter
        // discards every other declaration before any semantic work happens.
        var declared = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is TypeDeclarationSyntax { BaseList: not null } and not InterfaceDeclarationSyntax,
                static (syntaxContext, cancellationToken) => MessageAnalyzer.AnalyzeDeclaration(syntaxContext, cancellationToken))
            .Where(static candidate => candidate is not null)
            .Select(static (candidate, _) => candidate!)
            .WithTrackingName(TrackingNames.DeclaredMessages);

        var included = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                IncludeAttributeMetadataName,
                static (node, _) => node is CompilationUnitSyntax,
                static (attributeContext, cancellationToken) => MessageAnalyzer.AnalyzeIncludes(attributeContext, cancellationToken))
            .SelectMany(static (candidates, _) => candidates)
            .WithTrackingName(TrackingNames.IncludedMessages);

        // Without the factory surface there is nothing the table could be built from, so the
        // generator stays silent rather than emit code that cannot compile.
        var libraryPresent = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName(DispatchFactoryMetadataName) is not null)
            .WithTrackingName(TrackingNames.LibraryPresent);

        var candidates = declared.Collect().Combine(included.Collect());

        // From here on the pipeline carries value-equal models only: an edit that leaves the
        // set of message types alone ends at these two stages and the outputs are reused.
        var table = candidates
            .Select(static (pair, _) => DispatchTableBuilder.BuildTable(pair.Left, pair.Right))
            .WithTrackingName(TrackingNames.DispatchTable);

        var diagnostics = candidates
            .Select(static (pair, _) => DispatchTableBuilder.BuildDiagnostics(pair.Left, pair.Right))
            .WithTrackingName(TrackingNames.Diagnostics);

        context.RegisterSourceOutput(
            table.Combine(libraryPresent),
            static (productionContext, input) =>
            {
                if (!input.Right)
                {
                    return;
                }

                productionContext.AddSource(
                    DispatchTableEmitter.HintName,
                    SourceText.From(DispatchTableEmitter.Emit(input.Left), Encoding.UTF8));
            });

        // The compilation joins only here, at the reporting step, to give each diagnostic a location
        // inside its syntax tree: #pragma warning disable does not apply to a path-only location.
        // It costs one cheap callback per run and stays out of the stages that feed the generated source.
        context.RegisterSourceOutput(
            diagnostics.Combine(libraryPresent).Combine(context.CompilationProvider),
            static (productionContext, input) =>
            {
                var ((pending, isLibraryPresent), compilation) = input;
                if (!isLibraryPresent)
                {
                    return;
                }

                foreach (var diagnostic in pending)
                {
                    productionContext.ReportDiagnostic(diagnostic.ToDiagnostic(compilation));
                }
            });
    }
}
