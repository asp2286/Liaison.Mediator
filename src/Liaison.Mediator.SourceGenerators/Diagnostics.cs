using Microsoft.CodeAnalysis;

namespace Liaison.Mediator.SourceGenerators;

internal static class Diagnostics
{
    private const string Category = "Liaison.Mediator";

    public static readonly DiagnosticDescriptor GenericMessageType = new(
        id: "LIAISONGEN001",
        title: "Generic message type is not known to the generated mediator",
        messageFormat: "'{0}' is a generic type, so the generated mediator does not know it. " +
            "Include each closed construction you dispatch with [assembly: GeneratedMediatorInclude(typeof(...))], " +
            "or mark the type abstract if it is only a base class.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A generated mediator dispatches closed message types. A generic declaration has no single " +
            "closed type, so sending or publishing one of its constructions fails with InvalidOperationException " +
            "unless that construction is included explicitly.");

    public static readonly DiagnosticDescriptor NestedInGenericType = new(
        id: "LIAISONGEN002",
        title: "Message type nested in a generic type is not known to the generated mediator",
        messageFormat: "'{0}' is nested in a generic type, so the generated mediator does not know it. " +
            "Move it out of the generic type, or include each closed construction you dispatch with " +
            "[assembly: GeneratedMediatorInclude(typeof(...))].",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A type nested in a generic type is itself generic: it has a different closed type for every " +
            "construction of the containing type, so the generator cannot name a single type for it.");

    public static readonly DiagnosticDescriptor AmbiguousRequest = new(
        id: "LIAISONGEN003",
        title: "Request type has more than one response type",
        messageFormat: "'{0}' implements IRequest<TResponse> for more than one response type ({1}), so the " +
            "generated mediator does not send it. Use one request type per response type.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A generated mediator finds the handler of a request by the request type alone, so a request " +
            "type must have exactly one response type.");

    public static readonly DiagnosticDescriptor InaccessibleType = new(
        id: "LIAISONGEN004",
        title: "Generated code cannot refer to a message type or to its response type",
        messageFormat: "The generated mediator does not know '{0}' because generated code cannot refer to '{1}'. " +
            "A type that generated code names must be public, or internal to this project; a private, protected " +
            "or file-local type cannot be named.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A generated mediator is a top-level class of the project. It can only name message types, " +
            "and response types, that are visible there.");

    public static readonly DiagnosticDescriptor InvalidInclude = new(
        id: "LIAISONGEN005",
        title: "GeneratedMediatorInclude cannot include this type",
        messageFormat: "[GeneratedMediatorInclude] cannot make '{0}' known to the generated mediator: {1}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "GeneratedMediatorInclude accepts a concrete, closed class or struct that implements " +
            "IRequest<TResponse> for exactly one response type, or INotification.");

    public static readonly DiagnosticDescriptor InvalidMediatorClass = new(
        id: "LIAISONGEN006",
        title: "This class cannot be a generated mediator",
        messageFormat: "'{0}' cannot be a generated mediator: {1}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "GeneratedMediator applies to a top-level, non-generic partial class that is not static, " +
            "abstract, file-local or a record. The generator adds the IMediator implementation to that class.");
}
