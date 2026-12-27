using Liaison.Mediator.Benchmarks.R1.Messages;
using Liaison.Mediator.Benchmarks.R1.Prototypes;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.LibraryCore;

// The generated mediator of ADR-002, written by hand.
//
// This file stands in for what the generator will emit into the consumer's assembly for the message
// types OpenRequest, Ping and PingNotification. It differs from Prototypes/GeneratedMediator.cs in
// the two things the spike left open: the dispatch core is the library's (TypedDispatch in the
// Liaison.Mediator assembly, named in full below, as generated code would name it), and a failure
// of Send never leaves the call.

/// <summary>
/// One per scope. Typed overloads are reached by callers that hold this class;
/// callers that hold <see cref="IMediator"/> get the runtime-type path.
/// </summary>
internal sealed class LibraryCoreMediator : IMediator
{
    private static readonly Type[] s_notificationTypes = [typeof(PingNotification)];

    private readonly IServiceProvider _services;
    private readonly LibraryCoreMediatorState _state;
    private INotificationPublisher? _publisher;

    public LibraryCoreMediator(IServiceProvider services, LibraryCoreMediatorState state)
    {
        _services = services;
        _state = state;
    }

    // Resolved on the first Publish in this scope, so a scope that only sends does not pay for it.
    private INotificationPublisher Publisher
        => _publisher ??= _services.GetRequiredService<INotificationPublisher>();

    public Task<Pong> Send(OpenRequest request, CancellationToken cancellationToken = default)
    {
        // The dispatch key is the runtime type. OpenRequest is not sealed, and a subclass is a
        // different message, so the static type is used only once it is confirmed. The core
        // answers a null request with a failed task.
        if (request is not null && request.GetType() != typeof(OpenRequest))
        {
            return SendByRuntimeType<Pong>(request, cancellationToken);
        }

        return global::Liaison.Mediator.TypedDispatch.Send(_services, _state.OpenRequest, request!, cancellationToken);
    }

    public Task<Pong> Send(Ping request, CancellationToken cancellationToken = default)
    {
        // Ping is sealed: its runtime type is its static type, so there is nothing to confirm.
        return global::Liaison.Mediator.TypedDispatch.Send(_services, _state.Ping, request, cancellationToken);
    }

    public Task Publish(PingNotification notification, CancellationToken cancellationToken = default)
    {
        if (notification is null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        // PingNotification is sealed.
        return global::Liaison.Mediator.TypedDispatch.Publish(_services, Publisher, notification, cancellationToken);
    }

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromException<TResponse>(new ArgumentNullException(nameof(request)));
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
            return global::Liaison.Mediator.TypedDispatch.Publish(_services, Publisher, notification, cancellationToken);
        }

        return PublishByRuntimeType(notification, notificationType, cancellationToken);
    }

    // One type test per request type, as in the prototype.
    private Task<TResponse> SendByRuntimeType<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
    {
        var requestType = request.GetType();
        if (requestType == typeof(OpenRequest))
        {
            return global::Liaison.Mediator.TypedDispatch.SendAs<OpenRequest, Pong, TResponse>(_services, _state.OpenRequest, request, cancellationToken);
        }

        if (requestType == typeof(Ping))
        {
            return global::Liaison.Mediator.TypedDispatch.SendAs<Ping, Pong, TResponse>(_services, _state.Ping, request, cancellationToken);
        }

        return Task.FromException<TResponse>(MissingEntry.ForRequest(requestType));
    }

    private Task PublishByRuntimeType(INotification notification, Type notificationType, CancellationToken cancellationToken)
    {
        if (notificationType == typeof(PingNotification))
        {
            return global::Liaison.Mediator.TypedDispatch.Publish(_services, Publisher, (PingNotification)notification, cancellationToken);
        }

        throw MissingEntry.ForNotification(notificationType);
    }

    private static class Known<TNotification>
    {
        public static readonly bool Value = Array.IndexOf(s_notificationTypes, typeof(TNotification)) >= 0;
    }
}

/// <summary>
/// The same mediator with the other form of the runtime-type path for requests: the cast and the
/// test for a covariant call site are written out per request type, where
/// <see cref="LibraryCoreMediator"/> leaves both to the library's <c>SendAs</c>. It exists to price
/// <c>SendAs</c>; nothing else differs.
/// </summary>
internal sealed class LibraryCoreInlineMediator : IMediator
{
    private readonly IServiceProvider _services;
    private readonly LibraryCoreMediatorState _state;
    private readonly LibraryCoreMediator _mediator;

    public LibraryCoreInlineMediator(IServiceProvider services, LibraryCoreMediatorState state)
    {
        _services = services;
        _state = state;
        _mediator = new LibraryCoreMediator(services, state);
    }

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromException<TResponse>(new ArgumentNullException(nameof(request)));
        }

        var requestType = request.GetType();
        if (requestType == typeof(OpenRequest))
        {
            var task = global::Liaison.Mediator.TypedDispatch.Send(_services, _state.OpenRequest, (OpenRequest)(object)request, cancellationToken);
            return task as Task<TResponse> ?? Responses.Adapt<Pong, TResponse>(task);
        }

        if (requestType == typeof(Ping))
        {
            var task = global::Liaison.Mediator.TypedDispatch.Send(_services, _state.Ping, (Ping)(object)request, cancellationToken);
            return task as Task<TResponse> ?? Responses.Adapt<Pong, TResponse>(task);
        }

        return Task.FromException<TResponse>(MissingEntry.ForRequest(requestType));
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        return _mediator.Publish(notification, cancellationToken);
    }
}

/// <summary>
/// A third form of the runtime-type path for requests, between the other two: the mediator casts
/// the request, which it can do exactly because it has just tested the type, and one helper call
/// decides whether the call site needs a task of its own. The helper is <see cref="Tasks.As"/> in
/// this project; it stands in for a library method of the same shape.
/// </summary>
internal sealed class LibraryCoreAsMediator : IMediator
{
    private readonly IServiceProvider _services;
    private readonly LibraryCoreMediatorState _state;
    private readonly LibraryCoreMediator _mediator;

    public LibraryCoreAsMediator(IServiceProvider services, LibraryCoreMediatorState state)
    {
        _services = services;
        _state = state;
        _mediator = new LibraryCoreMediator(services, state);
    }

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromException<TResponse>(new ArgumentNullException(nameof(request)));
        }

        var requestType = request.GetType();
        if (requestType == typeof(OpenRequest))
        {
            return Tasks.As<Pong, TResponse>(
                global::Liaison.Mediator.TypedDispatch.Send(_services, _state.OpenRequest, (OpenRequest)(object)request, cancellationToken));
        }

        if (requestType == typeof(Ping))
        {
            return Tasks.As<Pong, TResponse>(
                global::Liaison.Mediator.TypedDispatch.Send(_services, _state.Ping, (Ping)(object)request, cancellationToken));
        }

        return Task.FromException<TResponse>(MissingEntry.ForRequest(requestType));
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        return _mediator.Publish(notification, cancellationToken);
    }
}

internal static class Tasks
{
    // Task<T> is invariant, and IRequest<out TResponse> is not: a call site that asks for a base
    // type of the handler's response gets a task of its own, every other call site the task as it is.
    public static Task<TTo> As<TFrom, TTo>(Task<TFrom> task)
        => task as Task<TTo> ?? Responses.Adapt<TFrom, TTo>(task);
}

/// <summary>
/// One per container: the library's state of each request type.
/// </summary>
internal sealed class LibraryCoreMediatorState
{
    public readonly global::Liaison.Mediator.RequestDispatchState<OpenRequest, Pong> OpenRequest = new();

    public readonly global::Liaison.Mediator.RequestDispatchState<Ping, Pong> Ping = new();
}

/// <summary>
/// The registration the generator would emit next to the mediator. Handlers and behaviors stay
/// registered by the user, as in every other mode.
/// </summary>
internal static class LibraryCoreMediatorRegistration
{
    // Factories instead of implementation types: on Native AOT the container would otherwise
    // construct the mediator through reflection in every scope.
    public static IServiceCollection AddLibraryCoreMediator(IServiceCollection services)
    {
        AddDefaults(services);
        services.AddScoped(static provider => Create(provider));
        services.AddScoped<IMediator>(static provider => Create(provider));
        return services;
    }

    public static IServiceCollection AddLibraryCoreInlineMediator(IServiceCollection services)
    {
        AddDefaults(services);
        services.AddScoped<IMediator>(static provider =>
            new LibraryCoreInlineMediator(provider, provider.GetRequiredService<LibraryCoreMediatorState>()));
        return services;
    }

    public static IServiceCollection AddLibraryCoreAsMediator(IServiceCollection services)
    {
        AddDefaults(services);
        services.AddScoped<IMediator>(static provider =>
            new LibraryCoreAsMediator(provider, provider.GetRequiredService<LibraryCoreMediatorState>()));
        return services;
    }

    private static void AddDefaults(IServiceCollection services)
    {
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(INotificationPublisher)))
        {
            services.AddSingleton<INotificationPublisher, ForeachAwaitNotificationPublisher>();
        }

        services.AddSingleton(static _ => new LibraryCoreMediatorState());
    }

    private static LibraryCoreMediator Create(IServiceProvider provider)
        => new(provider, provider.GetRequiredService<LibraryCoreMediatorState>());
}
