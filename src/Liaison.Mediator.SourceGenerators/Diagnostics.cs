using Microsoft.CodeAnalysis;

namespace Liaison.Mediator.SourceGenerators;

internal static class Diagnostics
{
    private const string Category = "Liaison.Mediator";
    private const string HelpLink = "https://github.com/asp2286/Liaison.Mediator#source-generator-diagnostics";

    public static readonly DiagnosticDescriptor GenericMessageType = new(
        id: "LIAISONGEN001",
        title: "Generic message type is not in the dispatch table",
        messageFormat: "'{0}' is a generic type, so it is left out of the generated dispatch table. " +
            "Include each closed construction you dispatch with [assembly: LiaisonMediatorInclude(typeof(...))], " +
            "or mark the type abstract if it is only a base class.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The dispatch table holds one entry per closed message type. A generic declaration has no " +
            "single closed type, so sending or publishing it through the generated table throws " +
            "InvalidOperationException unless its closed constructions are included explicitly.",
        helpLinkUri: HelpLink);

    public static readonly DiagnosticDescriptor NestedInGenericType = new(
        id: "LIAISONGEN002",
        title: "Message type nested in a generic type is not in the dispatch table",
        messageFormat: "'{0}' is nested in a generic type, so it is left out of the generated dispatch table. " +
            "Move it out of the generic type, or include each closed construction you dispatch with " +
            "[assembly: LiaisonMediatorInclude(typeof(...))].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A type nested in a generic type is itself generic: it has a different closed type for every " +
            "construction of the containing type, so the generator cannot name a single entry for it.",
        helpLinkUri: HelpLink);

    public static readonly DiagnosticDescriptor AmbiguousRequest = new(
        id: "LIAISONGEN003",
        title: "Request type has more than one response type",
        messageFormat: "'{0}' implements IRequest<TResponse> for more than one response type ({1}), so no request " +
            "entry is generated for it. Use one request type per response type.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The dispatch table is keyed by the concrete request type and holds exactly one entry per type, " +
            "so a request type must have exactly one response type.",
        helpLinkUri: HelpLink);

    public static readonly DiagnosticDescriptor InaccessibleType = new(
        id: "LIAISONGEN004",
        title: "Message type is not accessible to the dispatch table",
        messageFormat: "'{0}' is left out of the generated dispatch table because '{1}' cannot be referenced from " +
            "generated code. Make '{1}' internal or public; private, protected and file-local types cannot be referenced.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The generated table is a top-level class in the same assembly. It can only reference message " +
            "types, and their response types, that are visible there.",
        helpLinkUri: HelpLink);

    public static readonly DiagnosticDescriptor InvalidInclude = new(
        id: "LIAISONGEN005",
        title: "LiaisonMediatorInclude cannot include this type",
        messageFormat: "[LiaisonMediatorInclude] cannot add '{0}' to the dispatch table: {1}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "LiaisonMediatorInclude accepts a concrete, closed class or struct that implements " +
            "IRequest<TResponse> for exactly one response type, or INotification.",
        helpLinkUri: HelpLink);
}
