namespace Liaison.Mediator.Benchmarks.Requests;

public sealed class PingNotificationHandler
    : Liaison.Mediator.INotificationHandler<PingNotification>,
      MediatR.INotificationHandler<PingNotification>,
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
