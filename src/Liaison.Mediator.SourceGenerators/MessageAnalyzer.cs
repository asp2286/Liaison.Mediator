using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Liaison.Mediator.SourceGenerators;

/// <summary>
/// The semantic half of the pipeline: turns a marked class into a <see cref="MediatorTarget"/> and a
/// declared or included type into a <see cref="MessageCandidate"/>. Nothing symbol-shaped leaves this class.
/// </summary>
internal static class MessageAnalyzer
{
    // global::-qualified, with keyword aliases: valid C# wherever the generated file puts it.
    private static readonly SymbolDisplayFormat CodeFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    // The same without the global:: prefix: the form a namespace declaration takes.
    private static readonly SymbolDisplayFormat NamespaceFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted);

    // The form the compiler itself prints in messages.
    private static readonly SymbolDisplayFormat MessageFormat = SymbolDisplayFormat.CSharpErrorMessageFormat;

    /// <summary>
    /// Analyzes one class that carries <c>[GeneratedMediator]</c>.
    /// </summary>
    public static MediatorTarget? AnalyzeMediator(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // On anything but a class the attribute is a misuse that the compiler reports itself.
        if (context.TargetSymbol is not INamedTypeSymbol { TypeKind: TypeKind.Class } type)
        {
            return null;
        }

        var displayName = type.ToDisplayString(MessageFormat);
        var typeName = type.ToDisplayString(NamespaceFormat);

        DiagnosticInfo? diagnostic = null;
        if (DescribeUnsupportedShape(type) is { } reason)
        {
            // The name, not the whole declaration: that would underline every member of the class.
            var location = context.TargetNode is BaseTypeDeclarationSyntax declaration
                ? declaration.Identifier.GetLocation()
                : context.TargetNode.GetLocation();

            diagnostic = Report(Diagnostics.InvalidMediatorClass, location, displayName, reason);
        }

        return new MediatorTarget(
            type.ContainingNamespace is { IsGlobalNamespace: false } containingNamespace
                ? containingNamespace.ToDisplayString(NamespaceFormat)
                : null,
            EscapeIdentifier(type.Name),
            displayName,
            typeName.Replace("@", string.Empty) + ".g.cs",
            diagnostic);
    }

    /// <summary>
    /// Analyzes one type declaration that has a base list.
    /// </summary>
    public static MessageCandidate? AnalyzeDeclaration(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        if (context.SemanticModel.GetDeclaredSymbol((TypeDeclarationSyntax)context.Node, cancellationToken) is not { } type)
        {
            return null;
        }

        // Abstract types are never the runtime type of a message, so they are neither known nor reported.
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

            return Skipped(typeName, displayName, genericDefinitionName: typeName, Report(descriptor, location, displayName));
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
    /// Analyzes the <c>[assembly: GeneratedMediatorInclude(...)]</c> attributes of one file.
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

    private static string? DescribeUnsupportedShape(INamedTypeSymbol type)
    {
        if (type.IsRecord)
        {
            return "it is a record. Declare a partial class.";
        }

        if (type.ContainingType is not null)
        {
            return "it is nested in another type. Declare it directly in a namespace.";
        }

        if (type.IsFileLocal)
        {
            return "it is file-local, and the generated part lives in a file of its own.";
        }

        if (type.Arity > 0)
        {
            return "it is generic.";
        }

        if (type.IsStatic)
        {
            return "it is static.";
        }

        if (type.IsAbstract)
        {
            return "it is abstract.";
        }

        return null;
    }

    private static MessageCandidate? AnalyzeInclude(ITypeSymbol? included, Compilation compilation, Location location)
    {
        if (included is null)
        {
            return Invalid("null", "null", "a message type is required.", location);
        }

        var typeName = included.ToDisplayString(CodeFormat);
        var displayName = included.ToDisplayString(MessageFormat);

        // An unresolved name is already a compiler error; do not pile a second one on top.
        if (included.TypeKind == TypeKind.Error)
        {
            return null;
        }

        if (included is not INamedTypeSymbol type || !IsConcrete(type))
        {
            return Invalid(
                typeName,
                displayName,
                "it is not a concrete class or struct, so it is never the runtime type of a message.",
                location);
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
                displayName,
                genericDefinitionName,
                Report(Diagnostics.InaccessibleType, location, displayName, hidden.ToDisplayString(MessageFormat)));
        }

        string? responseTypeName = null;
        var isResponsePublic = false;
        DiagnosticInfo? diagnostic = null;

        // The compiler has reported an unresolved response type; an overload would only repeat the error.
        if (responseTypes is { Count: 1 } && !ContainsErrorType(responseTypes[0]))
        {
            var responseType = responseTypes[0];

            // A class may implement an interface over a type that is less accessible than the class
            // itself, so an accessible request type says nothing about its response type.
            if (FindInaccessibleType(responseType, compilation) is { } hiddenResponse)
            {
                return Skipped(
                    typeName,
                    displayName,
                    genericDefinitionName,
                    Report(Diagnostics.InaccessibleType, location, displayName, hiddenResponse.ToDisplayString(MessageFormat)));
            }

            responseTypeName = responseType.ToDisplayString(CodeFormat);
            isResponsePublic = IsPublic(responseType);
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

        return new MessageCandidate(
            typeName,
            displayName,
            responseTypeName,
            isNotification,
            IsSealed: type.IsValueType || type.IsSealed,
            IsValueType: type.IsValueType,
            IsPublic: IsPublic(type),
            IsResponsePublic: isResponsePublic,
            genericDefinitionName,
            diagnostic);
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
    /// Returns the first part of <paramref name="type"/> that a generated mediator, a top-level class of
    /// this assembly, could not name: the type itself, a containing type, a type argument, or the
    /// element type of an array.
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

    /// <summary>
    /// Whether <paramref name="type"/> can appear in the signature of a public member: the type, its
    /// containing types and its type arguments are all public. The caller has established that it is accessible.
    /// </summary>
    private static bool IsPublic(ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return IsPublic(array.ElementType);

            case INamedTypeSymbol named:
                if (named.DeclaredAccessibility != Accessibility.Public)
                {
                    return false;
                }

                if (named.ContainingType is { } containingType && !IsPublic(containingType))
                {
                    return false;
                }

                foreach (var argument in named.TypeArguments)
                {
                    if (!IsPublic(argument))
                    {
                        return false;
                    }
                }

                return true;

            default:
                return true;
        }
    }

    private static string EscapeIdentifier(string name)
    {
        return SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
            ? "@" + name
            : name;
    }

    private static MessageCandidate Skipped(string typeName, string displayName, string? genericDefinitionName, DiagnosticInfo diagnostic)
    {
        return new MessageCandidate(
            typeName,
            displayName,
            ResponseTypeName: null,
            IsNotification: false,
            IsSealed: false,
            IsValueType: false,
            IsPublic: false,
            IsResponsePublic: false,
            genericDefinitionName,
            diagnostic);
    }

    private static MessageCandidate Invalid(string typeName, string displayName, string reason, Location location)
    {
        return Skipped(typeName, displayName, genericDefinitionName: null, Report(Diagnostics.InvalidInclude, location, displayName, reason));
    }

    private static DiagnosticInfo Report(DiagnosticDescriptor descriptor, Location? location, params string[] arguments)
    {
        return new DiagnosticInfo(descriptor, LocationInfo.From(location), new EquatableArray<string>(arguments));
    }
}
