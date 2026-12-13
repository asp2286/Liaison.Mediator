; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 1.2.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
LIAISONGEN001 | Liaison.Mediator | Warning | Generic message type is not in the dispatch table
LIAISONGEN002 | Liaison.Mediator | Warning | Message type nested in a generic type is not in the dispatch table
LIAISONGEN003 | Liaison.Mediator | Warning | Request type has more than one response type
LIAISONGEN004 | Liaison.Mediator | Warning | Message type is not accessible to the dispatch table
LIAISONGEN005 | Liaison.Mediator | Error | LiaisonMediatorInclude cannot include this type
