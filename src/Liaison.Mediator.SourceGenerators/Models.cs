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
/// One message type the generator looked at: table entries to emit, a diagnostic
/// explaining what was left out, or both (a notification whose request side is ambiguous).
/// </summary>
/// <param name="TypeName">Fully qualified, <c>global::</c>-prefixed name; the ordering and de-duplication key.</param>
/// <param name="ResponseTypeName">Set when a request entry is emitted.</param>
/// <param name="IsNotification">Set when a notification entry is emitted.</param>
/// <param name="GenericDefinitionName">
/// For a generic type, or a type nested in one: the name of its open definition. Ties a
/// skipped generic declaration to the closed constructions that were included explicitly.
/// </param>
/// <param name="Diagnostic">Why the type, or its request side, was left out.</param>
internal sealed record MessageCandidate(
    string TypeName,
    string? ResponseTypeName,
    bool IsNotification,
    string? GenericDefinitionName,
    DiagnosticInfo? Diagnostic);

internal readonly record struct RequestEntry(string RequestTypeName, string ResponseTypeName);

/// <summary>
/// The table to emit: entries sorted by type name so the generated file is stable.
/// </summary>
internal sealed record DispatchTableModel(
    EquatableArray<RequestEntry> Requests,
    EquatableArray<string> Notifications);
