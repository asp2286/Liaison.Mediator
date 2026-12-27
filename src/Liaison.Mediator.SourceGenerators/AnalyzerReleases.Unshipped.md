; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
LIAISONGEN001 | Liaison.Mediator | Warning | Generic message type is not known to the generated mediator
LIAISONGEN002 | Liaison.Mediator | Warning | Message type nested in a generic type is not known to the generated mediator
LIAISONGEN003 | Liaison.Mediator | Warning | Request type has more than one response type
LIAISONGEN004 | Liaison.Mediator | Warning | Generated code cannot refer to a message type or to its response type
LIAISONGEN005 | Liaison.Mediator | Error | GeneratedMediatorInclude cannot include this type
LIAISONGEN006 | Liaison.Mediator | Error | This class cannot be a generated mediator
