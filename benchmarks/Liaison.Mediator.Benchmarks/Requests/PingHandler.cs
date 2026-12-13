namespace Liaison.Mediator.Benchmarks.Requests;

public sealed class PingHandler
    : Liaison.Mediator.IRequestHandler<Ping, Pong>,
      MediatR.IRequestHandler<Ping, Pong>,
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
