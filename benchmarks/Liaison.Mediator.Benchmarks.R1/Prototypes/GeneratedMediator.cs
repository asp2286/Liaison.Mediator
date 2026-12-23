using System.Collections.Frozen;
using Liaison.Mediator.Benchmarks.R1.Messages;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.Prototypes;

// Shape "generated mediator", written by hand.
//
// This file stands in for what a generator would emit into the consumer's assembly for the message
// types OpenRequest, Ping and PingNotification: an IMediator implementation with one typed overload
// per message type, and a runtime-type path behind the IMediator entry points. Message types appear
// in ordinal order of their full names, as generated code would list them.

/// <summary>
/// One per scope. Typed overloads are reached by callers that hold this class;
/// callers that hold <see cref="IMediator"/> get the runtime-type path.
/// </summary>
internal sealed class GeneratedMediator : IMediator
{
    private static readonly Type[] s_notificationTypes = [typeof(PingNotification)];

    private readonly IServiceProvider _services;
    private readonly GeneratedMediatorState _state;
    private INotificationPublisher? _publisher;

    public GeneratedMediator(IServiceProvider services, GeneratedMediatorState state)
    {
        _services = services;
        _state = state;
    }

    // Resolved on the first Publish in this scope, so a scope that only sends does not pay for it.
    private INotificationPublisher Publisher
        => _publisher ??= _services.GetRequiredService<INotificationPublisher>();

    public Task<Pong> Send(OpenRequest request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        // The dispatch key is the runtime type. OpenRequest is not sealed, and a subclass is a
        // different message, so the static type is used only once it is confirmed.
        if (request.GetType() != typeof(OpenRequest))
        {
            return SendByRuntimeType<Pong>(request, cancellationToken);
        }

        return TypedDispatch.Send(_services, _state.OpenRequest, request, cancellationToken);
    }

    public Task<Pong> Send(Ping request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        // Ping is sealed: its runtime type is its static type, so there is nothing to confirm.
        return TypedDispatch.Send(_services, _state.Ping, request, cancellationToken);
    }

    public Task Publish(PingNotification notification, CancellationToken cancellationToken = default)
    {
        if (notification is null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        // PingNotification is sealed.
        return TypedDispatch.Publish(_services, Publisher, notification, cancellationToken);
    }

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        return SendByRuntimeType(request, cancellationToken);
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        if (notification is null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        // The static type is the dispatch key only when it is confirmed equal to the runtime type
        // and is a type this mediator was generated for. Otherwise the runtime type decides, and a
        // type the generator never saw is a missing entry.
        var notificationType = notification.GetType();
        if (notificationType == typeof(TNotification) && Known<TNotification>.Value)
        {
            return TypedDispatch.Publish(_services, Publisher, notification, cancellationToken);
        }

        return PublishByRuntimeType(notification, notificationType, cancellationToken);
    }

    // One type test per request type: the form for a small set of message types.
    // GeneratedLookupMediator shows the form whose cost does not grow with the set.
    private Task<TResponse> SendByRuntimeType<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
    {
        var requestType = request.GetType();
        if (requestType == typeof(OpenRequest))
        {
            var task = TypedDispatch.Send(_services, _state.OpenRequest, (OpenRequest)(object)request, cancellationToken);
            return task as Task<TResponse> ?? Responses.Adapt<Pong, TResponse>(task);
        }

        if (requestType == typeof(Ping))
        {
            var task = TypedDispatch.Send(_services, _state.Ping, (Ping)(object)request, cancellationToken);
            return task as Task<TResponse> ?? Responses.Adapt<Pong, TResponse>(task);
        }

        throw MissingEntry.ForRequest(requestType);
    }

    private Task PublishByRuntimeType(INotification notification, Type notificationType, CancellationToken cancellationToken)
    {
        if (notificationType == typeof(PingNotification))
        {
            return TypedDispatch.Publish(_services, Publisher, (PingNotification)notification, cancellationToken);
        }

        throw MissingEntry.ForNotification(notificationType);
    }

    private static class Known<TNotification>
    {
        public static readonly bool Value = Array.IndexOf(s_notificationTypes, typeof(TNotification)) >= 0;
    }
}

/// <summary>
/// The same mediator with the other form of the runtime-type path for requests: one lookup in a
/// frozen dictionary and a jump, instead of one type test per request type.
/// </summary>
internal sealed class GeneratedLookupMediator : IMediator
{
    private const int OpenRequestIndex = 0;
    private const int PingIndex = 1;

    private static readonly FrozenDictionary<Type, int> s_requestIndexes = CreateRequestIndexes();

    private readonly GeneratedMediator _mediator;

    public GeneratedLookupMediator(GeneratedMediator mediator)
    {
        _mediator = mediator;
    }

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var requestType = request.GetType();
        if (!s_requestIndexes.TryGetValue(requestType, out var index))
        {
            throw MissingEntry.ForRequest(requestType);
        }

        switch (index)
        {
            case OpenRequestIndex:
            {
                var task = _mediator.Send((OpenRequest)(object)request, cancellationToken);
                return task as Task<TResponse> ?? Responses.Adapt<Pong, TResponse>(task);
            }

            case PingIndex:
            {
                var task = _mediator.Send((Ping)(object)request, cancellationToken);
                return task as Task<TResponse> ?? Responses.Adapt<Pong, TResponse>(task);
            }

            default:
                throw MissingEntry.ForRequest(requestType);
        }
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        return _mediator.Publish(notification, cancellationToken);
    }

    private static FrozenDictionary<Type, int> CreateRequestIndexes()
    {
        var indexes = new Dictionary<Type, int>
        {
            [typeof(OpenRequest)] = OpenRequestIndex,
            [typeof(Ping)] = PingIndex,
        };

        // See LookupFiller: these keys give the dictionary the size it has in a larger application.
        foreach (var filler in LookupFiller.Types)
        {
            indexes.Add(filler, -1);
        }

        return indexes.ToFrozenDictionary();
    }
}

/// <summary>
/// One per container: what the container knows about each request type.
/// </summary>
internal sealed class GeneratedMediatorState
{
    public readonly RequestState<OpenRequest, Pong> OpenRequest = new();

    public readonly RequestState<Ping, Pong> Ping = new();
}

/// <summary>
/// The registration the generator would emit next to the mediator. Handlers and behaviors stay
/// registered by the user, as in every other mode.
/// </summary>
internal static class GeneratedMediatorRegistration
{
    // Factories instead of implementation types: on Native AOT the container would otherwise
    // construct the mediator through reflection in every scope.
    public static IServiceCollection AddGeneratedMediator(IServiceCollection services)
    {
        AddDefaults(services);
        services.AddScoped(static provider => Create(provider));
        services.AddScoped<IMediator>(static provider => Create(provider));
        return services;
    }

    public static IServiceCollection AddGeneratedLookupMediator(IServiceCollection services)
    {
        AddDefaults(services);
        services.AddScoped<IMediator>(static provider => new GeneratedLookupMediator(Create(provider)));
        return services;
    }

    private static void AddDefaults(IServiceCollection services)
    {
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(INotificationPublisher)))
        {
            services.AddSingleton<INotificationPublisher, ForeachAwaitNotificationPublisher>();
        }

        services.AddSingleton(static _ => new GeneratedMediatorState());
    }

    private static GeneratedMediator Create(IServiceProvider provider)
        => new(provider, provider.GetRequiredService<GeneratedMediatorState>());
}
