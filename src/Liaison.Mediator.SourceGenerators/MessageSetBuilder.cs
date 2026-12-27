using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Liaison.Mediator.SourceGenerators;

/// <summary>
/// Folds the per-type candidates into the two things the generator works from:
/// the set of message types and the list of diagnostics.
/// </summary>
internal static class MessageSetBuilder
{
    public static MessageSet BuildMessages(
        ImmutableArray<MessageCandidate> declared,
        ImmutableArray<MessageCandidate> included)
    {
        // Keyed by type name: partial declarations and redundant includes collapse into one entry,
        // and ordinal ordering keeps the generated file independent of declaration and file order.
        var requests = new SortedDictionary<string, RequestModel>(StringComparer.Ordinal);
        var notifications = new SortedDictionary<string, NotificationModel>(StringComparer.Ordinal);

        Collect(declared, requests, notifications);
        Collect(included, requests, notifications);

        var requestModels = new RequestModel[requests.Count];
        requests.Values.CopyTo(requestModels, 0);

        var notificationModels = new NotificationModel[notifications.Count];
        notifications.Values.CopyTo(notificationModels, 0);

        return new MessageSet(
            new EquatableArray<RequestModel>(requestModels),
            new EquatableArray<NotificationModel>(notificationModels));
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
        SortedDictionary<string, RequestModel> requests,
        SortedDictionary<string, NotificationModel> notifications)
    {
        foreach (var candidate in candidates)
        {
            if (candidate.ResponseTypeName is { } responseTypeName)
            {
                requests[candidate.TypeName] = new RequestModel(
                    candidate.TypeName,
                    candidate.DisplayName,
                    responseTypeName,
                    candidate.IsSealed,
                    candidate.IsPublic && candidate.IsResponsePublic);
            }

            if (candidate.IsNotification)
            {
                notifications[candidate.TypeName] = new NotificationModel(
                    candidate.TypeName,
                    candidate.DisplayName,
                    candidate.IsSealed,
                    candidate.IsValueType,
                    candidate.IsPublic);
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

        // No two of these share a position: each belongs to one type declaration or one attribute.
        return (left.Location?.TextSpan.Start ?? -1).CompareTo(right.Location?.TextSpan.Start ?? -1);
    }
}
