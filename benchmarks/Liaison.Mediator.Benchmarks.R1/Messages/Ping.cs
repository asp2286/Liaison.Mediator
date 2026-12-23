namespace Liaison.Mediator.Benchmarks.R1.Messages;

/// <summary>
/// The measured request. It implements both libraries' request interfaces, so every row sends the same object.
/// </summary>
public sealed record Ping(int Value)
    : Liaison.Mediator.IRequest<Pong>,
      global::Mediator.IRequest<Pong>;

public sealed record Pong(int Value);

public sealed class PingHandler
    : Liaison.Mediator.IRequestHandler<Ping, Pong>,
      global::Mediator.IRequestHandler<Ping, Pong>
{
    public Task<Pong> Handle(Ping request, CancellationToken cancellationToken)
    {
        return Task.FromResult(new Pong(request.Value + 1));
    }

    ValueTask<Pong> global::Mediator.IRequestHandler<Ping, Pong>.Handle(Ping request, CancellationToken cancellationToken)
    {
        return new ValueTask<Pong>(new Pong(request.Value + 1));
    }
}

/// <summary>
/// Pass-through behavior for both libraries.
/// </summary>
public sealed class PingPipeline
    : Liaison.Mediator.IPipelineBehavior<Ping, Pong>,
      global::Mediator.IPipelineBehavior<Ping, Pong>
{
    Task<Pong> Liaison.Mediator.IPipelineBehavior<Ping, Pong>.Handle(
        Ping request,
        Liaison.Mediator.RequestHandlerDelegate<Pong> next,
        CancellationToken cancellationToken)
    {
        return next();
    }

    ValueTask<Pong> global::Mediator.IPipelineBehavior<Ping, Pong>.Handle(
        Ping message,
        global::Mediator.MessageHandlerDelegate<Ping, Pong> next,
        CancellationToken cancellationToken)
    {
        return next(message, cancellationToken);
    }
}
