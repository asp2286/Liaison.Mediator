using System.Collections.Frozen;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.Prototypes;

// Shape "dispatch table", as well as that shape can be built, written by hand.
//
// The table mode in the library (AddMediator(IMediatorDispatchTable)) reuses the container-mode
// wrappers: an object-typed Handle that returns Task<object?>, and wrapper caches rebuilt in every
// scope. Those costs are not part of the shape. This prototype keeps what the shape cannot lose,
// a lookup by the runtime type and a virtual call into a closed-generic entry, and drops the rest:
// entries are typed by response, hold their state per container, and end in TypedDispatch like the
// generated mediator does.
//
// Everything in this file would live in the library, and the entry and table types would be public.
// The generator's output for this shape is the table definition: one line per message type.

/// <summary>
/// The library's mediator for this shape. One per scope.
/// </summary>
internal sealed class TypedTableMediator : IMediator
{
    private readonly IServiceProvider _services;
    private readonly TypedTable _table;
    private INotificationPublisher? _publisher;

    public TypedTableMediator(IServiceProvider services, TypedTable table)
    {
        _services = services;
        _table = table;
    }

    private INotificationPublisher Publisher
        => _publisher ??= _services.GetRequiredService<INotificationPublisher>();

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var entry = _table.FindRequest(request.GetType());
        if (entry is RequestEntry<TResponse> typed)
        {
            return typed.Send(_services, request, cancellationToken);
        }

        // A covariant call site: the entry is typed by the handler's response, not by TResponse.
        return Responses.Adapt<TResponse>(entry.SendUntyped(_services, request, cancellationToken));
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        if (notification is null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        // The table is the only thing that knows which types exist, so every Publish looks the
        // runtime type up: a type without an entry has to be a missing-entry error, and a table
        // is an instance, so "known" cannot be a static fact about TNotification.
        var entry = _table.FindNotification(notification.GetType());
        return entry.Publish(_services, Publisher, notification, cancellationToken);
    }
}

/// <summary>
/// The entries of one container. Request entries carry per-container state, so each container
/// gets its own from the shared <see cref="TypedTableDefinition"/>.
/// </summary>
internal sealed class TypedTable
{
    private readonly FrozenDictionary<Type, RequestEntry> _requests;
    private readonly FrozenDictionary<Type, NotificationEntry> _notifications;

    public TypedTable(FrozenDictionary<Type, RequestEntry> requests, FrozenDictionary<Type, NotificationEntry> notifications)
    {
        _requests = requests;
        _notifications = notifications;
    }

    public RequestEntry FindRequest(Type requestType)
    {
        if (!_requests.TryGetValue(requestType, out var entry))
        {
            throw MissingEntry.ForRequest(requestType);
        }

        return entry;
    }

    public NotificationEntry FindNotification(Type notificationType)
    {
        if (!_notifications.TryGetValue(notificationType, out var entry))
        {
            throw MissingEntry.ForNotification(notificationType);
        }

        return entry;
    }
}

internal abstract class RequestEntry
{
    public abstract Task<object?> SendUntyped(IServiceProvider services, object request, CancellationToken cancellationToken);
}

internal abstract class RequestEntry<TResponse> : RequestEntry
{
    public abstract Task<TResponse> Send(IServiceProvider services, IRequest<TResponse> request, CancellationToken cancellationToken);
}

internal sealed class RequestEntry<TRequest, TResponse> : RequestEntry<TResponse>
    where TRequest : IRequest<TResponse>
{
    private readonly RequestState<TRequest, TResponse> _state = new();

    public override Task<TResponse> Send(IServiceProvider services, IRequest<TResponse> request, CancellationToken cancellationToken)
        => TypedDispatch.Send(services, _state, (TRequest)request, cancellationToken);

    public override async Task<object?> SendUntyped(IServiceProvider services, object request, CancellationToken cancellationToken)
        => await TypedDispatch.Send(services, _state, (TRequest)request, cancellationToken).ConfigureAwait(false);
}

internal abstract class NotificationEntry
{
    public abstract Task Publish(
        IServiceProvider services,
        INotificationPublisher publisher,
        INotification notification,
        CancellationToken cancellationToken);
}

internal sealed class NotificationEntry<TNotification> : NotificationEntry
    where TNotification : INotification
{
    public override Task Publish(
        IServiceProvider services,
        INotificationPublisher publisher,
        INotification notification,
        CancellationToken cancellationToken)
        => TypedDispatch.Publish(services, publisher, (TNotification)notification, cancellationToken);
}

/// <summary>
/// What the generator emits for this shape: the list of message types, closed at compile time.
/// Immutable once built and shareable between containers.
/// </summary>
internal sealed class TypedTableDefinition
{
    private readonly List<KeyValuePair<Type, Func<RequestEntry>>> _requests = [];
    private readonly List<KeyValuePair<Type, NotificationEntry>> _notifications = [];

    public TypedTableDefinition Request<TRequest, TResponse>()
        where TRequest : IRequest<TResponse>
    {
        _requests.Add(new(typeof(TRequest), static () => new RequestEntry<TRequest, TResponse>()));
        return this;
    }

    public TypedTableDefinition Notification<TNotification>()
        where TNotification : INotification
    {
        _notifications.Add(new(typeof(TNotification), new NotificationEntry<TNotification>()));
        return this;
    }

    public TypedTable CreateTable()
    {
        var requests = new Dictionary<Type, RequestEntry>();
        foreach (var request in _requests)
        {
            requests.Add(request.Key, request.Value());
        }

        var notifications = new Dictionary<Type, NotificationEntry>();
        foreach (var notification in _notifications)
        {
            notifications.Add(notification.Key, notification.Value);
        }

        // See LookupFiller: these keys give the dictionaries the size they have in a larger
        // application. Nothing sends the filler types, so their entries are never used.
        var unusedRequest = new RequestEntry<UnusedRequest, Unit>();
        var unusedNotification = new NotificationEntry<UnusedNotification>();
        foreach (var filler in LookupFiller.Types)
        {
            requests.Add(filler, unusedRequest);
            notifications.Add(filler, unusedNotification);
        }

        return new TypedTable(requests.ToFrozenDictionary(), notifications.ToFrozenDictionary());
    }

    private sealed class UnusedRequest : IRequest<Unit>;

    private sealed class UnusedNotification : INotification;
}

/// <summary>
/// The library's registration for this shape. Handlers and behaviors stay registered by the user.
/// </summary>
internal static class TypedTableRegistration
{
    public static IServiceCollection AddTypedTableMediator(IServiceCollection services, TypedTableDefinition definition)
    {
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(INotificationPublisher)))
        {
            services.AddSingleton<INotificationPublisher, ForeachAwaitNotificationPublisher>();
        }

        services.AddSingleton(_ => definition.CreateTable());
        services.AddScoped<IMediator>(static provider => new TypedTableMediator(provider, provider.GetRequiredService<TypedTable>()));
        return services;
    }
}
