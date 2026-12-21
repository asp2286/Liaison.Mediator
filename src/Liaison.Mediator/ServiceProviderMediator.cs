using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator;

internal sealed class ServiceProviderMediator : IMediator
{
    internal const string RequiresDynamicCodeMessage =
        "The mediator's dependency-injection dispatch builds closed generic wrapper types at runtime. " +
        "Use MediatorBuilder for Native AOT scenarios, or wait for the source-generated registration " +
        "planned for a future release.";

    private readonly IServiceProvider _serviceProvider;
    private readonly INotificationPublisher _notificationPublisher;
    private readonly ConcurrentDictionary<Type, IRequestHandlerWrapper> _requestHandlerWrappers = new();
    private readonly ConcurrentDictionary<Type, INotificationHandlerWrapper> _notificationHandlerWrappers = new();

    // Exactly one dispatch source is set, decided by the constructor: the reflection
    // factories (legacy mode) or the dispatch table (table mode). The modes never mix.
    private readonly Func<Type, IRequestHandlerWrapper>? _createRequestHandlerWrapper;
    private readonly Func<Type, INotificationHandlerWrapper>? _createNotificationHandlerWrapper;
    private readonly IMediatorDispatchTable? _dispatchTable;

    [RequiresDynamicCode(RequiresDynamicCodeMessage)]
    [UnconditionalSuppressMessage("Trimming", "IL2111:ReflectionToDynamicallyAccessedMembers",
        Justification = "The factory delegate is only ever invoked with request.GetType() of instances that are " +
            "statically typed as IRequest<TResponse> at the Send call site, so the trimmer has already preserved " +
            "the IRequest<> interface implementation the annotated parameter asks for. This holds only while " +
            "CreateRequestHandlerWrapper inspects no interface other than IRequest<>; widening that inspection " +
            "requires revisiting this suppression.")]
    public ServiceProviderMediator(IServiceProvider serviceProvider, INotificationPublisher notificationPublisher)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _notificationPublisher = notificationPublisher ?? throw new ArgumentNullException(nameof(notificationPublisher));
        _createRequestHandlerWrapper = CreateRequestHandlerWrapper;
        _createNotificationHandlerWrapper = CreateNotificationHandlerWrapper;
    }

    // Internal on purpose: the container's constructor selection only considers public
    // constructors, so registering the type directly can never silently pick table mode.
    // This constructor is reachable exclusively through AddMediator(IMediatorDispatchTable).
    internal ServiceProviderMediator(
        IServiceProvider serviceProvider,
        INotificationPublisher notificationPublisher,
        IMediatorDispatchTable dispatchTable)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _notificationPublisher = notificationPublisher ?? throw new ArgumentNullException(nameof(notificationPublisher));
        _dispatchTable = dispatchTable ?? throw new ArgumentNullException(nameof(dispatchTable));
    }

    public async Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var requestType = request.GetType();
        var wrapper = GetRequestHandlerWrapper(requestType);
        var responseTask = wrapper.Handle(request, cancellationToken);
        object? response;
        if (responseTask.Status == TaskStatus.RanToCompletion)
        {
            response = responseTask.Result;
        }
        else
        {
            response = await responseTask.ConfigureAwait(false);
        }

        if (response is null)
        {
            if (default(TResponse) is null)
            {
                return default!;
            }

            throw new InvalidOperationException(
                $"The handler for request type '{requestType.FullName}' returned null but '{typeof(TResponse).FullName}' is not nullable.");
        }

        if (response is TResponse typedResponse)
        {
            return typedResponse;
        }

        throw new InvalidOperationException(
            $"Handler registered for '{requestType.FullName}' returned '{response.GetType().FullName}' which cannot be cast to '{typeof(TResponse).FullName}'.");
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        if (notification is null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        var notificationType = notification.GetType();
        var wrapper = GetNotificationHandlerWrapper(notificationType);

        return wrapper.Handle(notification, cancellationToken);
    }

    private IRequestHandlerWrapper GetRequestHandlerWrapper(Type requestType)
    {
        if (_dispatchTable is null)
        {
            return _requestHandlerWrappers.GetOrAdd(requestType, _createRequestHandlerWrapper!);
        }

        if (_requestHandlerWrappers.TryGetValue(requestType, out var wrapper))
        {
            return wrapper;
        }

        var entry = _dispatchTable.FindRequestEntry(requestType)
            ?? throw new InvalidOperationException(
                $"Request type '{requestType.FullName}' has no entry in the mediator dispatch table. " +
                "Table-based dispatch never falls back to reflection: rebuild the table so it covers this type " +
                "(for source-generated tables, declare the type in the generating compilation or opt it in via " +
                "the include attribute).");

        return _requestHandlerWrappers.GetOrAdd(requestType, entry.CreateWrapper(_serviceProvider));
    }

    private INotificationHandlerWrapper GetNotificationHandlerWrapper(Type notificationType)
    {
        if (_dispatchTable is null)
        {
            return _notificationHandlerWrappers.GetOrAdd(notificationType, _createNotificationHandlerWrapper!);
        }

        if (_notificationHandlerWrappers.TryGetValue(notificationType, out var wrapper))
        {
            return wrapper;
        }

        var entry = _dispatchTable.FindNotificationEntry(notificationType)
            ?? throw new InvalidOperationException(
                $"Notification type '{notificationType.FullName}' has no entry in the mediator dispatch table. " +
                "Table-based dispatch never falls back to reflection: rebuild the table so it covers this type " +
                "(for source-generated tables, declare the type in the generating compilation or opt it in via " +
                "the include attribute).");

        return _notificationHandlerWrappers.GetOrAdd(notificationType, entry.CreateWrapper(_serviceProvider, _notificationPublisher));
    }

    internal static IRequestHandlerWrapper CreateRequestWrapper<TRequest, TResponse>(IServiceProvider serviceProvider)
        where TRequest : IRequest<TResponse>
    {
        return new ServiceProviderRequestHandlerWrapper<TRequest, TResponse>(serviceProvider);
    }

    internal static INotificationHandlerWrapper CreateNotificationWrapper<TNotification>(
        IServiceProvider serviceProvider,
        INotificationPublisher notificationPublisher)
        where TNotification : INotification
    {
        return new ServiceProviderNotificationHandlerWrapper<TNotification>(serviceProvider, notificationPublisher);
    }

    [RequiresDynamicCode(RequiresDynamicCodeMessage)]
    private IRequestHandlerWrapper CreateRequestHandlerWrapper(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] Type requestType)
    {
        var requestInterface = requestType
            .GetTypeInfo()
            .ImplementedInterfaces
            .Where(static candidate => candidate.IsGenericType)
            .Where(static candidate => candidate.GetGenericTypeDefinition() == typeof(IRequest<>))
            .Select(static candidate => new
            {
                RequestInterface = candidate,
                ResponseType = candidate.GetGenericArguments()[0],
            })
            .FirstOrDefault();

        if (requestInterface is null)
        {
            throw new InvalidOperationException($"Request type '{requestType.FullName}' does not implement '{typeof(IRequest<>).FullName}'.");
        }

        var wrapperType = typeof(ServiceProviderRequestHandlerWrapper<,>).MakeGenericType(requestType, requestInterface.ResponseType);

        return (IRequestHandlerWrapper)Activator.CreateInstance(wrapperType, _serviceProvider)!;
    }

    [RequiresDynamicCode(RequiresDynamicCodeMessage)]
    private INotificationHandlerWrapper CreateNotificationHandlerWrapper(Type notificationType)
    {
        var wrapperType = typeof(ServiceProviderNotificationHandlerWrapper<>).MakeGenericType(notificationType);

        return (INotificationHandlerWrapper)Activator.CreateInstance(wrapperType, _serviceProvider, _notificationPublisher)!;
    }

    private sealed class ServiceProviderRequestHandlerWrapper<TRequest, TResponse> : IRequestHandlerWrapper
        where TRequest : IRequest<TResponse>
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly bool _hasPipelineBehaviors;

        public ServiceProviderRequestHandlerWrapper(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            EnsureExactlyOneHandler(serviceProvider);
            _hasPipelineBehaviors = HasPipelineBehaviors(serviceProvider);
        }

        public async Task<object?> Handle(object request, CancellationToken cancellationToken)
        {
            if (request is not TRequest typedRequest)
            {
                throw new ArgumentException($"Request must be of type {typeof(TRequest)}.", nameof(request));
            }

            var handler = _serviceProvider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();
            if (!_hasPipelineBehaviors)
            {
                var handlerTask = handler.Handle(typedRequest, cancellationToken);
                if (handlerTask.Status == TaskStatus.RanToCompletion)
                {
                    return handlerTask.Result;
                }

                return await handlerTask.ConfigureAwait(false);
            }

            var behaviorEnumerable = _serviceProvider.GetServices<IPipelineBehavior<TRequest, TResponse>>();
            var behaviors = behaviorEnumerable as IPipelineBehavior<TRequest, TResponse>[] ?? behaviorEnumerable.ToArray();
            if (behaviors.Length == 0)
            {
                var handlerTask = handler.Handle(typedRequest, cancellationToken);
                if (handlerTask.Status == TaskStatus.RanToCompletion)
                {
                    return handlerTask.Result;
                }

                return await handlerTask.ConfigureAwait(false);
            }

            if (behaviors.Length == 1)
            {
                // Fast path: avoid the general index-based runner for single-behavior pipelines.
                var execution = new SingleBehaviorExecution(typedRequest, cancellationToken, handler);
                var pipelineTask = behaviors[0].Handle(typedRequest, execution.Next, cancellationToken);
                if (pipelineTask.Status == TaskStatus.RanToCompletion)
                {
                    return pipelineTask.Result;
                }

                return await pipelineTask.ConfigureAwait(false);
            }

            // Two or more behaviors. The first one is invoked directly, without a "next" hop of its own.
            var pipeline = new PipelineExecution(typedRequest, cancellationToken, handler, behaviors);
            var task = pipeline.InvokeBehavior(0);
            if (task.Status == TaskStatus.RanToCompletion)
            {
                return task.Result;
            }

            return await task.ConfigureAwait(false);
        }

        private static void EnsureExactlyOneHandler(IServiceProvider serviceProvider)
        {
            var handlerEnumerable = serviceProvider.GetServices<IRequestHandler<TRequest, TResponse>>();
            if (handlerEnumerable is IRequestHandler<TRequest, TResponse>[] handlerArray)
            {
                if (handlerArray.Length == 0)
                {
                    throw new InvalidOperationException($"No handler registered for request type '{typeof(TRequest).FullName}'.");
                }

                if (handlerArray.Length > 1)
                {
                    throw new InvalidOperationException($"Multiple handlers registered for request type '{typeof(TRequest).FullName}'.");
                }

                return;
            }

            using var enumerator = handlerEnumerable.GetEnumerator();
            if (!enumerator.MoveNext())
            {
                throw new InvalidOperationException($"No handler registered for request type '{typeof(TRequest).FullName}'.");
            }

            if (enumerator.MoveNext())
            {
                throw new InvalidOperationException($"Multiple handlers registered for request type '{typeof(TRequest).FullName}'.");
            }
        }

        private static bool HasPipelineBehaviors(IServiceProvider serviceProvider)
        {
            var behaviorsEnumerable = serviceProvider.GetServices<IPipelineBehavior<TRequest, TResponse>>();
            if (behaviorsEnumerable is IPipelineBehavior<TRequest, TResponse>[] behaviorsArray)
            {
                return behaviorsArray.Length > 0;
            }

            using var enumerator = behaviorsEnumerable.GetEnumerator();
            return enumerator.MoveNext();
        }

        // Per-Send state of a pipeline with two or more behaviors.
        //
        // Invariant: the "next" a behavior receives is bound to that behavior's position. Every call
        // runs the rest of the pipeline from there, so a behavior that calls it again (a retry) gets
        // the inner behaviors again, as in builder mode. One cursor shared by all positions cannot
        // give that: it only moves forward, so a second call skips whatever lies in between.
        // Nothing here is mutable, which also keeps overlapping calls to "next" independent.
        private sealed class PipelineExecution
        {
            private readonly TRequest _request;
            private readonly CancellationToken _cancellationToken;
            private readonly IRequestHandler<TRequest, TResponse> _handler;
            private readonly IPipelineBehavior<TRequest, TResponse>[] _behaviors;

            public PipelineExecution(
                TRequest request,
                CancellationToken cancellationToken,
                IRequestHandler<TRequest, TResponse> handler,
                IPipelineBehavior<TRequest, TResponse>[] behaviors)
            {
                _request = request;
                _cancellationToken = cancellationToken;
                _handler = handler;
                _behaviors = behaviors;
            }

            public Task<TResponse> InvokeBehavior(int index)
            {
                var following = index + 1;
                RequestHandlerDelegate<TResponse> next;
                if (following == _behaviors.Length)
                {
                    next = InvokeHandler;
                }
                else
                {
                    switch (following)
                    {
                        case 1:
                            next = InvokeSecondBehavior;
                            break;
                        case 2:
                            next = InvokeThirdBehavior;
                            break;
                        case 3:
                            next = InvokeFourthBehavior;
                            break;
                        case 4:
                            next = InvokeFifthBehavior;
                            break;
                        default:
                            next = new Position(this, following).Invoke;
                            break;
                    }
                }

                return _behaviors[index].Handle(_request, next, _cancellationToken);
            }

            private Task<TResponse> InvokeHandler()
                => _handler.Handle(_request, _cancellationToken);

            // A delegate is a target and a method, so each position reached through this object needs
            // a method of its own. These four keep pipelines of up to five behaviors free of Position
            // objects: each removes one allocation per Send from every pipeline long enough to reach
            // its behavior. Deeper positions get a Position.
            private Task<TResponse> InvokeSecondBehavior()
                => InvokeBehavior(1);

            private Task<TResponse> InvokeThirdBehavior()
                => InvokeBehavior(2);

            private Task<TResponse> InvokeFourthBehavior()
                => InvokeBehavior(3);

            private Task<TResponse> InvokeFifthBehavior()
                => InvokeBehavior(4);

            private sealed class Position
            {
                private readonly PipelineExecution _execution;
                private readonly int _index;

                public Position(PipelineExecution execution, int index)
                {
                    _execution = execution;
                    _index = index;
                }

                public Task<TResponse> Invoke()
                    => _execution.InvokeBehavior(_index);
            }
        }

        private sealed class SingleBehaviorExecution
        {
            private readonly TRequest _request;
            private readonly CancellationToken _cancellationToken;
            private readonly IRequestHandler<TRequest, TResponse> _handler;

            public RequestHandlerDelegate<TResponse> Next { get; }

            public SingleBehaviorExecution(
                TRequest request,
                CancellationToken cancellationToken,
                IRequestHandler<TRequest, TResponse> handler)
            {
                _request = request;
                _cancellationToken = cancellationToken;
                _handler = handler;
                Next = InvokeHandler;
            }

            private Task<TResponse> InvokeHandler()
                => _handler.Handle(_request, _cancellationToken);
        }
    }

    private sealed class ServiceProviderNotificationHandlerWrapper<TNotification> : INotificationHandlerWrapper
        where TNotification : INotification
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly INotificationPublisher _notificationPublisher;
        private readonly NotificationPublisherKind _publisherKind;

        public ServiceProviderNotificationHandlerWrapper(IServiceProvider serviceProvider, INotificationPublisher notificationPublisher)
        {
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            _notificationPublisher = notificationPublisher ?? throw new ArgumentNullException(nameof(notificationPublisher));
            _publisherKind = NotificationPublisherKindResolver.Get(notificationPublisher);
        }

        public Task Handle(object notification, CancellationToken cancellationToken)
        {
            if (notification is not TNotification typedNotification)
            {
                throw new ArgumentException($"Notification must be of type {typeof(TNotification)}.", nameof(notification));
            }

            var handlerEnumerable = _serviceProvider.GetServices<INotificationHandler<TNotification>>();
            var handlers = handlerEnumerable as INotificationHandler<TNotification>[] ?? handlerEnumerable.ToArray();
            if (handlers.Length == 0)
            {
                return Task.CompletedTask;
            }

            return _publisherKind switch
            {
                NotificationPublisherKind.ForeachAwait => PublishForeachAwait(handlers, typedNotification, cancellationToken),
                NotificationPublisherKind.TaskWhenAll => PublishTaskWhenAll(handlers, typedNotification, cancellationToken),
                _ => PublishWithPublisher(handlers, typedNotification, cancellationToken),
            };
        }

        private static Task PublishForeachAwait(
            INotificationHandler<TNotification>[] handlers,
            TNotification notification,
            CancellationToken cancellationToken)
        {
            for (var i = 0; i < handlers.Length; i++)
            {
                var task = handlers[i].Handle(notification, cancellationToken);
                if (task.Status != TaskStatus.RanToCompletion)
                {
                    return PublishForeachAwaitSlow(i, task, handlers, notification, cancellationToken);
                }
            }

            return Task.CompletedTask;
        }

        private static async Task PublishForeachAwaitSlow(
            int startIndex,
            Task firstTask,
            INotificationHandler<TNotification>[] handlers,
            TNotification notification,
            CancellationToken cancellationToken)
        {
            await firstTask.ConfigureAwait(false);
            for (var i = startIndex + 1; i < handlers.Length; i++)
            {
                await handlers[i].Handle(notification, cancellationToken).ConfigureAwait(false);
            }
        }

        private static Task PublishTaskWhenAll(
            INotificationHandler<TNotification>[] handlers,
            TNotification notification,
            CancellationToken cancellationToken)
        {
            if (handlers.Length == 1)
            {
                return InvokeHandler(handlers[0], notification, cancellationToken);
            }

            var tasks = new Task[handlers.Length];
            for (var i = 0; i < handlers.Length; i++)
            {
                tasks[i] = InvokeHandler(handlers[i], notification, cancellationToken);
            }

            return Task.WhenAll(tasks);
        }

        private static Task InvokeHandler(
            INotificationHandler<TNotification> handler,
            TNotification notification,
            CancellationToken cancellationToken)
        {
            // A synchronous throw must not stop the remaining handlers from starting;
            // it has to surface through the aggregate task like any other failure.
            try
            {
                return handler.Handle(notification, cancellationToken);
            }
            catch (Exception exception)
            {
                return Task.FromException(exception);
            }
        }

        private Task PublishWithPublisher(
            INotificationHandler<TNotification>[] handlers,
            TNotification notification,
            CancellationToken cancellationToken)
        {
            var executors = new NotificationHandlerExecutor[handlers.Length];
            for (var i = 0; i < handlers.Length; i++)
            {
                var handler = handlers[i];
                executors[i] = new NotificationHandlerExecutor(
                    handler,
                    (not, ct) => handler.Handle((TNotification)not, ct));
            }

            return _notificationPublisher.Publish(executors, notification, cancellationToken);
        }
    }

    private enum NotificationPublisherKind
    {
        Other = 0,
        ForeachAwait = 1,
        TaskWhenAll = 2,
    }

    private static class NotificationPublisherKindResolver
    {
        public static NotificationPublisherKind Get(INotificationPublisher publisher)
            => publisher switch
            {
                ForeachAwaitNotificationPublisher => NotificationPublisherKind.ForeachAwait,
                TaskWhenAllNotificationPublisher => NotificationPublisherKind.TaskWhenAll,
                _ => NotificationPublisherKind.Other,
            };
    }
}
