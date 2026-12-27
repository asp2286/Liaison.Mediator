using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// A mediator over <see cref="TypedDispatch"/>, written by hand. It uses the core the way the output
/// of the source generator does: it finds the message by its runtime type, hands a type it knows to
/// the core, and reports any other type as a missing entry. It keeps the core under test apart from
/// the generator; <see cref="GeneratedTestMediator"/> is the generated counterpart.
/// </summary>
/// <remarks>
/// <para>
/// Generated code names each message type and tests for it. This mediator is told its message types
/// by each test, so it keeps a route per type and looks it up.
/// </para>
/// <para>
/// What happens here and not in the core is what generated code has to do itself: the null checks,
/// the missing-entry errors, and resolving the publisher on the first Publish in a scope.
/// </para>
/// </remarks>
internal sealed class TypedCoreMediator : IMediator
{
    private readonly IServiceProvider _services;
    private readonly Routes _routes;
    private INotificationPublisher? _publisher;

    private TypedCoreMediator(IServiceProvider services, Routes routes)
    {
        _services = services;
        _routes = routes;
    }

    // A failure of Send never leaves the call, so a null request and an unknown type are failed tasks.
    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromException<TResponse>(new ArgumentNullException(nameof(request)));
        }

        var requestType = request.GetType();
        if (!_routes.Requests.TryGetValue(requestType, out var route))
        {
            return Task.FromException<TResponse>(new InvalidOperationException(
                $"Request type '{requestType.FullName}' is not known to this mediator. " +
                "Dispatch never falls back to reflection: declare the type among the mediator's known messages."));
        }

        return route.Send(_services, request, cancellationToken);
    }

    // A failure of Publish surfaces where it does in the container modes: these two leave the call.
    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        if (notification is null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        var notificationType = notification.GetType();
        if (!_routes.Notifications.TryGetValue(notificationType, out var route))
        {
            throw new InvalidOperationException(
                $"Notification type '{notificationType.FullName}' is not known to this mediator. " +
                "Dispatch never falls back to reflection: declare the type among the mediator's known messages.");
        }

        // Resolved on the first Publish in this scope, so a scope that only sends resolves none.
        _publisher ??= _services.GetRequiredService<INotificationPublisher>();

        return route.Publish(_services, _publisher, notification, cancellationToken);
    }

    /// <summary>
    /// The registration generated code would emit next to its mediator. Handlers and behaviors
    /// stay registered by the caller, as in every other mode.
    /// </summary>
    public static IServiceCollection AddTo(IServiceCollection services, KnownMessages messages)
    {
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(INotificationPublisher)))
        {
            services.AddSingleton<INotificationPublisher, ForeachAwaitNotificationPublisher>();
        }

        // One set of routes per container: each holds the state of its request type for that container.
        services.AddSingleton(_ => messages.CreateRoutes());
        services.AddScoped<IMediator>(static provider => new TypedCoreMediator(provider, provider.GetRequiredService<Routes>()));

        return services;
    }

    internal sealed class Routes
    {
        public Routes(Dictionary<Type, RequestRoute> requests, Dictionary<Type, NotificationRoute> notifications)
        {
            Requests = requests;
            Notifications = notifications;
        }

        public Dictionary<Type, RequestRoute> Requests { get; }

        public Dictionary<Type, NotificationRoute> Notifications { get; }
    }

    internal abstract class RequestRoute
    {
        public abstract Task<TResponse> Send<TResponse>(
            IServiceProvider services,
            IRequest<TResponse> request,
            CancellationToken cancellationToken);
    }

    internal sealed class RequestRoute<TRequest, THandlerResponse> : RequestRoute
        where TRequest : IRequest<THandlerResponse>
    {
        private readonly RequestDispatchState<TRequest, THandlerResponse> _state = new();

        public override Task<TResponse> Send<TResponse>(
            IServiceProvider services,
            IRequest<TResponse> request,
            CancellationToken cancellationToken)
            => TypedDispatch.SendAs<TRequest, THandlerResponse, TResponse>(services, _state, request, cancellationToken);
    }

    internal abstract class NotificationRoute
    {
        public abstract Task Publish(
            IServiceProvider services,
            INotificationPublisher publisher,
            INotification notification,
            CancellationToken cancellationToken);
    }

    internal sealed class NotificationRoute<TNotification> : NotificationRoute
        where TNotification : INotification
    {
        public override Task Publish(
            IServiceProvider services,
            INotificationPublisher publisher,
            INotification notification,
            CancellationToken cancellationToken)
            => TypedDispatch.Publish(services, publisher, (TNotification)notification, cancellationToken);
    }
}

/// <summary>
/// The message types a <see cref="TypedCoreMediator"/> knows, as generated code knows the types it
/// was generated for.
/// </summary>
internal sealed class KnownMessages
{
    private readonly Dictionary<Type, Func<TypedCoreMediator.RequestRoute>> _requests = new();
    private readonly Dictionary<Type, Func<TypedCoreMediator.NotificationRoute>> _notifications = new();

    public KnownMessages Request<TRequest, TResponse>()
        where TRequest : IRequest<TResponse>
    {
        _requests[typeof(TRequest)] = static () => new TypedCoreMediator.RequestRoute<TRequest, TResponse>();

        return this;
    }

    public KnownMessages Notification<TNotification>()
        where TNotification : INotification
    {
        _notifications[typeof(TNotification)] = static () => new TypedCoreMediator.NotificationRoute<TNotification>();

        return this;
    }

    internal TypedCoreMediator.Routes CreateRoutes()
    {
        return new TypedCoreMediator.Routes(
            _requests.ToDictionary(static known => known.Key, static known => known.Value()),
            _notifications.ToDictionary(static known => known.Key, static known => known.Value()));
    }
}
