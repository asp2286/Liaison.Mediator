using Liaison.Mediator;

namespace AotSmokeTest.Generated;

// The application that Program.cs checks: its mediator, its messages, and what handles them.

// The source generator writes the other part of this class: an implementation of IMediator, and
// an overload of Send or Publish for each message type the mediator knows.
[GeneratedMediator]
public sealed partial class AppMediator
{
}

// What the handlers and behaviors of one container did, in the order they did it.
public sealed class Journal
{
    private readonly List<string> _entries = new();

    public void Add(string entry)
    {
        _entries.Add(entry);
    }

    // The entries added since the last call. They are forgotten, so each check sees only its own.
    public string Take()
    {
        var entries = string.Join(" ", _entries);
        _entries.Clear();

        return entries;
    }
}

// A sealed reference type with a reference-type response.
public sealed record Ping(string Message) : IRequest<Pong>;

public sealed record Pong(string Message);

public sealed class PingHandler : IRequestHandler<Ping, Pong>
{
    public Task<Pong> Handle(Ping request, CancellationToken cancellationToken)
    {
        return Task.FromResult(new Pong($"{request.Message}-pong"));
    }
}

// An open type and a subclass of it are two messages, each with a handler of its own. The
// subclass sorts after its base type, and the mediator tests the types it knows in the order of
// their names: a test that also accepted subclasses would stop at the base type.
public class OpenRequest : IRequest<string>
{
}

public sealed class SubclassRequest : OpenRequest
{
}

public sealed class OpenRequestHandler : IRequestHandler<OpenRequest, string>
{
    public Task<string> Handle(OpenRequest request, CancellationToken cancellationToken)
    {
        return Task.FromResult("open");
    }
}

public sealed class SubclassRequestHandler : IRequestHandler<SubclassRequest, string>
{
    public Task<string> Handle(SubclassRequest request, CancellationToken cancellationToken)
    {
        return Task.FromResult("subclass");
    }
}

// A value-type request with a value-type response.
public readonly record struct Measure(int Value) : IRequest<int>;

public sealed class MeasureHandler : IRequestHandler<Measure, int>
{
    public Task<int> Handle(Measure request, CancellationToken cancellationToken)
    {
        return Task.FromResult(request.Value + 1);
    }
}

public sealed class Doubling : IPipelineBehavior<Measure, int>
{
    public async Task<int> Handle(Measure request, RequestHandlerDelegate<int> next, CancellationToken cancellationToken)
    {
        return 2 * await next();
    }
}

// A command. Its response is Unit, which is a value type.
public sealed record Command : IRequest;

public sealed class CommandHandler(Journal journal) : IRequestHandler<Command, Unit>
{
    public Task<Unit> Handle(Command request, CancellationToken cancellationToken)
    {
        journal.Add("command");

        return Task.FromResult(Unit.Value);
    }
}

public sealed class CommandBehavior(Journal journal) : IPipelineBehavior<Command, Unit>
{
    public Task<Unit> Handle(Command request, RequestHandlerDelegate<Unit> next, CancellationToken cancellationToken)
    {
        journal.Add("behavior");

        return next();
    }
}

// A generic request. The mediator knows the constructions that the application includes.
public sealed record Lookup<T>(T Key) : IRequest<T>;

public sealed class IntLookupHandler : IRequestHandler<Lookup<int>, int>
{
    public Task<int> Handle(Lookup<int> request, CancellationToken cancellationToken)
    {
        return Task.FromResult(request.Key);
    }
}

// A behavior for every request type, registered as an open generic.
public sealed class Recording<TRequest, TResponse>(Journal journal) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        journal.Add("recording");

        return next();
    }
}

// A sealed reference type with two handlers.
public sealed record Pinged(string Message) : INotification;

public sealed class FirstPingedHandler(Journal journal) : INotificationHandler<Pinged>
{
    public Task Handle(Pinged notification, CancellationToken cancellationToken)
    {
        journal.Add($"first:{notification.Message}");

        return Task.CompletedTask;
    }
}

public sealed class SecondPingedHandler(Journal journal) : INotificationHandler<Pinged>
{
    public Task Handle(Pinged notification, CancellationToken cancellationToken)
    {
        journal.Add($"second:{notification.Message}");

        return Task.CompletedTask;
    }
}

// A value type.
public readonly record struct Ticked(int Value) : INotification;

public sealed class TickedHandler(Journal journal) : INotificationHandler<Ticked>
{
    public Task Handle(Ticked notification, CancellationToken cancellationToken)
    {
        journal.Add($"ticked:{notification.Value}");

        return Task.CompletedTask;
    }
}

// An open type and a subclass of it, as for requests.
public class OpenNotification : INotification
{
}

public sealed class SubclassNotification : OpenNotification
{
}

public sealed class OpenNotificationHandler(Journal journal) : INotificationHandler<OpenNotification>
{
    public Task Handle(OpenNotification notification, CancellationToken cancellationToken)
    {
        journal.Add("open");

        return Task.CompletedTask;
    }
}

public sealed class SubclassNotificationHandler(Journal journal) : INotificationHandler<SubclassNotification>
{
    public Task Handle(SubclassNotification notification, CancellationToken cancellationToken)
    {
        journal.Add("subclass");

        return Task.CompletedTask;
    }
}

// A type the mediator knows and nobody handles.
public sealed record Unheard : INotification;

// A generic notification, as for requests.
public sealed record Envelope<T>(T Value) : INotification;

public sealed class IntEnvelopeHandler(Journal journal) : INotificationHandler<Envelope<int>>
{
    public Task Handle(Envelope<int> notification, CancellationToken cancellationToken)
    {
        journal.Add($"envelope:{notification.Value}");

        return Task.CompletedTask;
    }
}

// A publisher of the application's own, which runs the handlers in reverse order.
public sealed class ReversingPublisher : INotificationPublisher
{
    public async Task Publish(
        IEnumerable<NotificationHandlerExecutor> handlerExecutors,
        INotification notification,
        CancellationToken cancellationToken)
    {
        foreach (var executor in handlerExecutors.Reverse())
        {
            await executor.HandlerCallback(notification, cancellationToken);
        }
    }
}
