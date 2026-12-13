using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Liaison.Mediator.SourceGenerators;

/// <summary>
/// The semantic half of the pipeline: turns a declared or included type into a
/// <see cref="MessageCandidate"/>. Nothing symbol-shaped leaves this class.
/// </summary>
internal static class MessageAnalyzer
{
    // global::-qualified, with keyword aliases: valid C# wherever the generated file puts it.
    private static readonly SymbolDisplayFormat CodeFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    // The form the compiler itself prints in messages.
    private static readonly SymbolDisplayFormat MessageFormat = SymbolDisplayFormat.CSharpErrorMessageFormat;

    /// <summary>
    /// Analyzes one type declaration that has a base list.
    /// </summary>
    public static MessageCandidate? AnalyzeDeclaration(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        if (context.SemanticModel.GetDeclaredSymbol((TypeDeclarationSyntax)context.Node, cancellationToken) is not { } type)
        {
            return null;
        }

        // Abstract types are never the runtime type of a message, so they need no entry and no warning.
        if (!IsConcrete(type) || !TryGetMessageShape(type, out var isNotification, out var responseTypes))
        {
            return null;
        }

        var typeName = type.ToDisplayString(CodeFormat);
        var displayName = type.ToDisplayString(MessageFormat);

        // Every part of a partial type reports the same first location, so the parts collapse into one candidate.
        var location = type.Locations.IsEmpty ? null : type.Locations[0];

        if (type.IsGenericType)
        {
            // IsGenericType is also true for a non-generic type nested in a generic one.
            var descriptor = type.Arity > 0 ? Diagnostics.GenericMessageType : Diagnostics.NestedInGenericType;

            return Skipped(typeName, genericDefinitionName: typeName, Report(descriptor, location, displayName));
        }

        return Describe(
            type,
            typeName,
            displayName,
            genericDefinitionName: null,
            isNotification,
            responseTypes,
            context.SemanticModel.Compilation,
            location);
    }

    /// <summary>
    /// Analyzes the <c>[assembly: LiaisonMediatorInclude(...)]</c> attributes of one file.
    /// </summary>
    public static EquatableArray<MessageCandidate> AnalyzeIncludes(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        var compilation = context.SemanticModel.Compilation;
        var candidates = new List<MessageCandidate>(context.Attributes.Length);

        foreach (var attribute in context.Attributes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The attributes of every file hang off the same assembly symbol; each file answers for its own.
            if (attribute.ApplicationSyntaxReference is not { } application
                || application.SyntaxTree != context.TargetNode.SyntaxTree)
            {
                continue;
            }

            // Anything else is a malformed usage that the compiler reports on its own.
            if (attribute.ConstructorArguments.Length != 1
                || attribute.ConstructorArguments[0].Kind != TypedConstantKind.Type)
            {
                continue;
            }

            var location = application.GetSyntax(cancellationToken).GetLocation();

            if (AnalyzeInclude(attribute.ConstructorArguments[0].Value as ITypeSymbol, compilation, location) is { } candidate)
            {
                candidates.Add(candidate);
            }
        }

        return candidates.Count == 0
            ? EquatableArray<MessageCandidate>.Empty
            : new EquatableArray<MessageCandidate>(candidates.ToArray());
    }

    private static MessageCandidate? AnalyzeInclude(ITypeSymbol? included, Compilation compilation, Location location)
    {
        if (included is null)
        {
            return Invalid("null", "null", "a message type is required.", location);
        }

        var typeName = included.ToDisplayString(CodeFormat);
        var displayName = included.ToDisplayString(MessageFormat);

        if (included is not INamedTypeSymbol type || type.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            // An unresolved name is already a compiler error; do not pile a second one on top.
            return included.TypeKind == TypeKind.Error
                ? null
                : Invalid(typeName, displayName, "only concrete classes and structs can be dispatched.", location);
        }

        // Checked before the error-type test: the placeholder arguments of typeof(Envelope<>) are error types too.
        if (IsUnbound(type))
        {
            return Invalid(
                typeName,
                displayName,
                "it is an unbound generic type. Name the closed construction you dispatch, for example typeof(Envelope<Order>).",
                location);
        }

        if (ContainsErrorType(type))
        {
            return null;
        }

        if (type.IsAbstract)
        {
            return Invalid(typeName, displayName, "it is abstract, and only concrete types are ever dispatched.", location);
        }

        if (type.IsRefLikeType)
        {
            return Invalid(typeName, displayName, "a ref struct cannot be a message type.", location);
        }

        if (!TryGetMessageShape(type, out var isNotification, out var responseTypes))
        {
            return Invalid(typeName, displayName, "it implements neither IRequest<TResponse> nor INotification.", location);
        }

        return Describe(
            type,
            typeName,
            displayName,
            type.IsGenericType ? type.OriginalDefinition.ToDisplayString(CodeFormat) : null,
            isNotification,
            responseTypes,
            compilation,
            location);
    }

    /// <summary>
    /// Shared tail for declared and included types: <paramref name="type"/> is a closed, concrete message type.
    /// </summary>
    private static MessageCandidate? Describe(
        INamedTypeSymbol type,
        string typeName,
        string displayName,
        string? genericDefinitionName,
        bool isNotification,
        List<ITypeSymbol>? responseTypes,
        Compilation compilation,
        Location? location)
    {
        if (FindInaccessibleType(type, compilation) is { } hidden)
        {
            return Skipped(
                typeName,
                genericDefinitionName,
                Report(Diagnostics.InaccessibleType, location, displayName, hidden.ToDisplayString(MessageFormat)));
        }

        string? responseTypeName = null;
        DiagnosticInfo? diagnostic = null;

        if (responseTypes is { Count: 1 })
        {
            var responseType = responseTypes[0];

            if (ContainsErrorType(responseType))
            {
                // The compiler has reported the unresolved response type; an entry would only repeat the error.
            }
            else if (FindInaccessibleType(responseType, compilation) is { } hiddenResponse)
            {
                return Skipped(
                    typeName,
                    genericDefinitionName,
                    Report(Diagnostics.InaccessibleType, location, displayName, hiddenResponse.ToDisplayString(MessageFormat)));
            }
            else
            {
                responseTypeName = responseType.ToDisplayString(CodeFormat);
            }
        }
        else if (responseTypes is { Count: > 1 })
        {
            var names = new List<string>(responseTypes.Count);
            foreach (var responseType in responseTypes)
            {
                names.Add(responseType.ToDisplayString(MessageFormat));
            }

            names.Sort(System.StringComparer.Ordinal);
            diagnostic = Report(Diagnostics.AmbiguousRequest, location, displayName, string.Join(", ", names));
        }

        if (responseTypeName is null && !isNotification && diagnostic is null)
        {
            return null;
        }

        return new MessageCandidate(typeName, responseTypeName, isNotification, genericDefinitionName, diagnostic);
    }

    private static bool IsConcrete(INamedTypeSymbol type)
    {
        return type.TypeKind is TypeKind.Class or TypeKind.Struct
            && !type.IsAbstract
            && !type.IsStatic
            && !type.IsRefLikeType;
    }

    /// <summary>
    /// Collects the mediator interfaces of <paramref name="type"/>, inherited ones included.
    /// The non-generic <c>IRequest</c> needs no case of its own: it derives from <c>IRequest&lt;Unit&gt;</c>.
    /// </summary>
    private static bool TryGetMessageShape(INamedTypeSymbol type, out bool isNotification, out List<ITypeSymbol>? responseTypes)
    {
        isNotification = false;
        responseTypes = null;

        foreach (var candidate in type.AllInterfaces)
        {
            if (!IsMediatorInterface(candidate))
            {
                continue;
            }

            if (candidate.Arity == 0 && candidate.Name == "INotification")
            {
                isNotification = true;
            }
            else if (candidate.Arity == 1 && candidate.Name == "IRequest")
            {
                responseTypes ??= new List<ITypeSymbol>(1);
                AddDistinct(responseTypes, candidate.TypeArguments[0]);
            }
        }

        return isNotification || responseTypes is not null;
    }

    // Matched by name: comparing against symbols would mean a compilation lookup per declaration.
    private static bool IsMediatorInterface(INamedTypeSymbol symbol)
    {
        return symbol.ContainingType is null
            && symbol.ContainingNamespace is
            {
                Name: "Mediator",
                ContainingNamespace: { Name: "Liaison", ContainingNamespace.IsGlobalNamespace: true },
            };
    }

    private static void AddDistinct(List<ITypeSymbol> types, ITypeSymbol type)
    {
        foreach (var existing in types)
        {
            // Default comparison ignores nullable annotations: IRequest<string> and IRequest<string?> are one interface.
            if (SymbolEqualityComparer.Default.Equals(existing, type))
            {
                return;
            }
        }

        types.Add(type);
    }

    private static bool IsUnbound(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsUnboundGenericType)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsErrorType(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Error)
        {
            return true;
        }

        switch (type)
        {
            case IArrayTypeSymbol array:
                return ContainsErrorType(array.ElementType);

            case INamedTypeSymbol named:
                if (named.ContainingType is { } containingType && ContainsErrorType(containingType))
                {
                    return true;
                }

                foreach (var argument in named.TypeArguments)
                {
                    if (ContainsErrorType(argument))
                    {
                        return true;
                    }
                }

                return false;

            default:
                return false;
        }
    }

    /// <summary>
    /// Returns the first part of <paramref name="type"/> that the generated class — a top-level type of
    /// this assembly — could not name: the type itself, a containing type, or a type argument.
    /// </summary>
    private static ITypeSymbol? FindInaccessibleType(ITypeSymbol type, Compilation compilation)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return FindInaccessibleType(array.ElementType, compilation);

            case INamedTypeSymbol named:
                if (named.ContainingType is { } containingType
                    && FindInaccessibleType(containingType, compilation) is { } outer)
                {
                    return outer;
                }

                // File-local types pass the accessibility check, yet no other file can name them.
                if (named.IsFileLocal || !compilation.IsSymbolAccessibleWithin(named.OriginalDefinition, compilation.Assembly))
                {
                    return named;
                }

                foreach (var argument in named.TypeArguments)
                {
                    if (FindInaccessibleType(argument, compilation) is { } inner)
                    {
                        return inner;
                    }
                }

                return null;

            default:
                return null;
        }
    }

    private static MessageCandidate Skipped(string typeName, string? genericDefinitionName, DiagnosticInfo diagnostic)
    {
        return new MessageCandidate(typeName, ResponseTypeName: null, IsNotification: false, genericDefinitionName, diagnostic);
    }

    private static MessageCandidate Invalid(string typeName, string displayName, string reason, Location location)
    {
        return Skipped(typeName, genericDefinitionName: null, Report(Diagnostics.InvalidInclude, location, displayName, reason));
    }

    private static DiagnosticInfo Report(DiagnosticDescriptor descriptor, Location? location, params string[] arguments)
    {
        return new DiagnosticInfo(descriptor, LocationInfo.From(location), new EquatableArray<string>(arguments));
    }
}
