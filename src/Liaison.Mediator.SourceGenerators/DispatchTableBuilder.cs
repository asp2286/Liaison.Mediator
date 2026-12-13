using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Liaison.Mediator.SourceGenerators;

/// <summary>
/// Folds the per-type candidates into the two things the generator outputs:
/// the table model and the list of diagnostics.
/// </summary>
internal static class DispatchTableBuilder
{
    public static DispatchTableModel BuildTable(
        ImmutableArray<MessageCandidate> declared,
        ImmutableArray<MessageCandidate> included)
    {
        // Keyed by type name: partial declarations and redundant includes collapse into one entry,
        // and ordinal ordering keeps the generated file independent of declaration and file order.
        var requests = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var notifications = new SortedSet<string>(StringComparer.Ordinal);

        Collect(declared, requests, notifications);
        Collect(included, requests, notifications);

        var requestEntries = new RequestEntry[requests.Count];
        var index = 0;
        foreach (var pair in requests)
        {
            requestEntries[index++] = new RequestEntry(pair.Key, pair.Value);
        }

        var notificationEntries = new string[notifications.Count];
        notifications.CopyTo(notificationEntries);

        return new DispatchTableModel(
            new EquatableArray<RequestEntry>(requestEntries),
            new EquatableArray<string>(notificationEntries));
    }

    public static EquatableArray<DiagnosticInfo> BuildDiagnostics(
        ImmutableArray<MessageCandidate> declared,
        ImmutableArray<MessageCandidate> included)
    {
        // A generic declaration stops warning once one of its closed constructions is included:
        // from then on the include list is the author's statement of what gets dispatched.
        HashSet<string>? includedDefinitions = null;
        foreach (var candidate in included)
        {
            if (candidate.GenericDefinitionName is { } definition)
            {
                (includedDefinitions ??= new HashSet<string>(StringComparer.Ordinal)).Add(definition);
            }
        }

        var seen = new HashSet<DiagnosticInfo>();
        var diagnostics = new List<DiagnosticInfo>();

        foreach (var candidate in declared)
        {
            if (candidate.Diagnostic is not { } diagnostic)
            {
                continue;
            }

            if (candidate.GenericDefinitionName is { } definition
                && includedDefinitions is not null
                && includedDefinitions.Contains(definition))
            {
                continue;
            }

            // Each part of a partial type yields the same diagnostic; report it once.
            if (seen.Add(diagnostic))
            {
                diagnostics.Add(diagnostic);
            }
        }

        foreach (var candidate in included)
        {
            if (candidate.Diagnostic is { } diagnostic && seen.Add(diagnostic))
            {
                diagnostics.Add(diagnostic);
            }
        }

        diagnostics.Sort(Compare);

        return new EquatableArray<DiagnosticInfo>(diagnostics.ToArray());
    }

    private static void Collect(
        ImmutableArray<MessageCandidate> candidates,
        SortedDictionary<string, string> requests,
        SortedSet<string> notifications)
    {
        foreach (var candidate in candidates)
        {
            if (candidate.ResponseTypeName is { } responseTypeName)
            {
                requests[candidate.TypeName] = responseTypeName;
            }

            if (candidate.IsNotification)
            {
                notifications.Add(candidate.TypeName);
            }
        }
    }

    private static int Compare(DiagnosticInfo left, DiagnosticInfo right)
    {
        var result = string.CompareOrdinal(left.Location?.FilePath, right.Location?.FilePath);
        if (result != 0)
        {
            return result;
        }

        result = (left.Location?.TextSpan.Start ?? -1).CompareTo(right.Location?.TextSpan.Start ?? -1);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Descriptor.Id, right.Descriptor.Id);
        if (result != 0)
        {
            return result;
        }

        return string.CompareOrdinal(
            left.Arguments.Count > 0 ? left.Arguments[0] : null,
            right.Arguments.Count > 0 ? right.Arguments[0] : null);
    }
}
