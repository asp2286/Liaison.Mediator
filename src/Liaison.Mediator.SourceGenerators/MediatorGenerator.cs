using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Liaison.Mediator.SourceGenerators;

/// <summary>
/// Implements <c>IMediator</c> in every partial class marked with <c>[GeneratedMediator]</c>: typed
/// <c>Send</c> and <c>Publish</c> overloads, the entry points that dispatch by runtime type, and the
/// registration. All of them end in the library's <c>TypedDispatch</c>.
/// </summary>
/// <remarks>
/// Discovery is by message type, never by handler: handlers and behaviors stay registered in user code.
/// A mediator knows a type when it is declared in this compilation, or named by
/// <c>[assembly: GeneratedMediatorInclude(typeof(...))]</c>, and implements
/// <c>IRequest&lt;TResponse&gt;</c> or <c>INotification</c>. A project that marks no class gets no
/// source and no diagnostics.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class MediatorGenerator : IIncrementalGenerator
{
    private const string MediatorAttributeMetadataName = "Liaison.Mediator.GeneratedMediatorAttribute";
    private const string IncludeAttributeMetadataName = "Liaison.Mediator.GeneratedMediatorIncludeAttribute";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var mediators = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                MediatorAttributeMetadataName,
                static (node, _) => node is TypeDeclarationSyntax,
                static (attributeContext, cancellationToken) => MessageAnalyzer.AnalyzeMediator(attributeContext, cancellationToken))
            .Where(static target => target is not null)
            .Select(static (target, _) => target!)
            .WithTrackingName(TrackingNames.Mediators);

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

        var candidates = declared.Collect().Combine(included.Collect());

        // From here on the pipeline carries value-equal models only: an edit that leaves the
        // set of message types alone ends at these two stages and the outputs are reused.
        var messages = candidates
            .Select(static (pair, _) => MessageSetBuilder.BuildMessages(pair.Left, pair.Right))
            .WithTrackingName(TrackingNames.Messages);

        var diagnostics = candidates
            .Select(static (pair, _) => MessageSetBuilder.BuildDiagnostics(pair.Left, pair.Right))
            .WithTrackingName(TrackingNames.Diagnostics);

        context.RegisterSourceOutput(
            mediators.Collect().Combine(messages),
            static (productionContext, input) =>
            {
                var (targets, messageSet) = input;

                // A class marked twice is a compiler error, and it arrives here twice. One file per class.
                HashSet<string>? emitted = null;

                foreach (var target in targets)
                {
                    if (target.Diagnostic is not null || !(emitted ??= new HashSet<string>(StringComparer.Ordinal)).Add(target.HintName))
                    {
                        continue;
                    }

                    productionContext.AddSource(
                        target.HintName,
                        SourceText.From(MediatorEmitter.Emit(target, messageSet), Encoding.UTF8));
                }
            });

        // The compilation joins only here, at the reporting step, to give each diagnostic a location
        // inside its syntax tree: #pragma warning disable does not apply to a path-only location.
        // It costs one cheap callback per run and stays out of the stages that feed the generated source.
        context.RegisterSourceOutput(
            mediators.Collect().Combine(diagnostics).Combine(context.CompilationProvider),
            static (productionContext, input) =>
            {
                var ((targets, pending), compilation) = input;

                // Nothing was asked for, so nothing is said either.
                if (targets.IsEmpty)
                {
                    return;
                }

                foreach (var target in targets)
                {
                    if (target.Diagnostic is { } diagnostic)
                    {
                        productionContext.ReportDiagnostic(diagnostic.ToDiagnostic(compilation));
                    }
                }

                foreach (var diagnostic in pending)
                {
                    productionContext.ReportDiagnostic(diagnostic.ToDiagnostic(compilation));
                }
            });
    }
}
