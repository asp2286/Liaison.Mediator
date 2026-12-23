namespace Liaison.Mediator.Benchmarks.R1.Messages;

/// <summary>
/// The measured notification, for both libraries.
/// </summary>
public sealed record PingNotification(int Value)
    : Liaison.Mediator.INotification,
      global::Mediator.INotification;

public sealed class PingNotificationHandler
    : Liaison.Mediator.INotificationHandler<PingNotification>,
      global::Mediator.INotificationHandler<PingNotification>
{
    public Task Handle(PingNotification notification, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    ValueTask global::Mediator.INotificationHandler<PingNotification>.Handle(PingNotification notification, CancellationToken cancellationToken)
    {
        return default;
    }
}
