namespace Liaison.Mediator.Benchmarks.R1.Messages;

/// <summary>
/// A request type that is not sealed. Nothing measures it: the self-checks use it to prove that a
/// subclass is a different message, and it gives the prototypes a second request type to tell apart.
/// It implements only the Liaison interface, so the competitor's generator ignores it.
/// </summary>
public record OpenRequest(int Value) : Liaison.Mediator.IRequest<Pong>;

/// <summary>
/// Known to no table and no generated mediator.
/// </summary>
public sealed record DerivedOpenRequest(int Value) : OpenRequest(Value);

/// <summary>
/// A request type no dispatch path was told about.
/// </summary>
public sealed record UnknownRequest(int Value) : Liaison.Mediator.IRequest<Pong>;

/// <summary>
/// A notification type no dispatch path was told about.
/// </summary>
public sealed record UnknownNotification(int Value) : Liaison.Mediator.INotification;
