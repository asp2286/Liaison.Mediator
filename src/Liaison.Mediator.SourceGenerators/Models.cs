using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Liaison.Mediator.SourceGenerators;

// Everything that flows between pipeline stages is plain data with value equality.
// Symbols, syntax nodes and Location objects would keep an old Compilation alive and
// would never compare equal across runs, defeating the incremental cache.

/// <summary>
/// A source position reduced to data, turned back into a <see cref="Location"/> only when reporting.
/// </summary>
internal readonly record struct LocationInfo(string FilePath, TextSpan TextSpan, LinePositionSpan LineSpan)
{
    public static LocationInfo? From(Location? location)
    {
        if (location?.SourceTree is null)
        {
            return null;
        }

        return new LocationInfo(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span);
    }

    /// <summary>
    /// Re-attaches the position to its syntax tree. Only a location that belongs to a tree
    /// honours <c>#pragma warning disable</c>, so the path-only form is a last resort.
    /// </summary>
    public Location ToLocation(Compilation compilation)
    {
        SyntaxTree? match = null;

        foreach (var tree in compilation.SyntaxTrees)
        {
            if (!string.Equals(tree.FilePath, FilePath, StringComparison.Ordinal))
            {
                continue;
            }

            if (match is not null)
            {
                // Two trees share the path: guessing could point at the wrong file.
                match = null;
                break;
            }

            match = tree;
        }

        if (match is not null && TextSpan.End <= match.Length)
        {
            return Location.Create(match, TextSpan);
        }

        return Location.Create(FilePath, TextSpan, LineSpan);
    }
}

internal sealed record DiagnosticInfo(
    DiagnosticDescriptor Descriptor,
    LocationInfo? Location,
    EquatableArray<string> Arguments)
{
    public Diagnostic ToDiagnostic(Compilation compilation)
    {
        var arguments = new object[Arguments.Count];
        for (var index = 0; index < arguments.Length; index++)
        {
            arguments[index] = Arguments[index];
        }

        return Diagnostic.Create(Descriptor, Location?.ToLocation(compilation), arguments);
    }
}

/// <summary>
/// A class marked with <c>[GeneratedMediator]</c>.
/// </summary>
/// <param name="Namespace">Ready to emit; <see langword="null"/> for the global namespace.</param>
/// <param name="Name">The class name, ready to emit.</param>
/// <param name="DisplayName">The name as the compiler prints it; used in messages.</param>
/// <param name="HintName">The name of the generated file.</param>
/// <param name="Diagnostic">Set when the class cannot be a generated mediator; nothing is emitted for it then.</param>
internal sealed record MediatorTarget(
    string? Namespace,
    string Name,
    string DisplayName,
    string HintName,
    DiagnosticInfo? Diagnostic);

/// <summary>
/// One message type the generator looked at: what to emit for it, a diagnostic
/// explaining what was left out, or both (a notification whose request side is ambiguous).
/// </summary>
/// <param name="TypeName">Fully qualified, <c>global::</c>-prefixed name; the ordering and de-duplication key.</param>
/// <param name="DisplayName">The name as the compiler prints it; used in comments and documentation.</param>
/// <param name="ResponseTypeName">Set when the type is sent as a request.</param>
/// <param name="IsNotification">Set when the type is published as a notification.</param>
/// <param name="IsSealed">
/// No other type can be the runtime type of a value that is statically of this type: a sealed class or a struct.
/// </param>
/// <param name="IsValueType">A struct: a value of it is never null.</param>
/// <param name="IsPublic">The type can appear in a public signature.</param>
/// <param name="IsResponsePublic">
/// The response type can appear in a public signature. It is a question of its own: a public class
/// may implement <c>IRequest&lt;TResponse&gt;</c> over an internal type.
/// </param>
/// <param name="GenericDefinitionName">
/// For a generic type, or a type nested in one: the name of its open definition. Ties a
/// skipped generic declaration to the closed constructions that were included explicitly.
/// </param>
/// <param name="Diagnostic">Why the type, or its request side, was left out.</param>
internal sealed record MessageCandidate(
    string TypeName,
    string DisplayName,
    string? ResponseTypeName,
    bool IsNotification,
    bool IsSealed,
    bool IsValueType,
    bool IsPublic,
    bool IsResponsePublic,
    string? GenericDefinitionName,
    DiagnosticInfo? Diagnostic);

internal readonly record struct RequestModel(
    string TypeName,
    string DisplayName,
    string ResponseTypeName,
    bool IsSealed,
    bool IsPublic);

internal readonly record struct NotificationModel(
    string TypeName,
    string DisplayName,
    bool IsSealed,
    bool IsValueType,
    bool IsPublic);

/// <summary>
/// The message types a generated mediator knows, sorted by type name so the generated file is stable.
/// </summary>
internal sealed record MessageSet(
    EquatableArray<RequestModel> Requests,
    EquatableArray<NotificationModel> Notifications);
