namespace Liaison.Mediator.SourceGenerators;

/// <summary>
/// Names of the pipeline stages, so tests can assert which of them were served from cache.
/// </summary>
internal static class TrackingNames
{
    public const string DeclaredMessages = nameof(DeclaredMessages);
    public const string IncludedMessages = nameof(IncludedMessages);
    public const string LibraryPresent = nameof(LibraryPresent);
    public const string DispatchTable = nameof(DispatchTable);
    public const string Diagnostics = nameof(Diagnostics);
}
