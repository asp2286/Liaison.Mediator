using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator;

/// <summary>
/// Dispatch for a message whose type is known at compile time: resolve from the container, run the
/// pipeline or the publish strategy, hand back the handler's task. A source-generated mediator ends
/// in these methods. They are infrastructure and are not meant to be called from application code.
/// </summary>
/// <remarks>
/// The type arguments are the dispatch key, and nothing here looks at the runtime type of a message.
/// The caller guarantees that they name it: an instance of a subclass is a different message and
/// must not be passed as its base type.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class TypedDispatch
{
    /// <summary>
    /// Sends a request to its handler, through the pipeline behaviors registered for the request type.
    /// </summary>
    /// <typeparam name="TRequest">The runtime type of the request.</typeparam>
    /// <typeparam name="TResponse">The response type of the request's handler.</typeparam>
    /// <param name="services">The scope that the handler and the behaviors are resolved from.</param>
    /// <param name="state">What the container knows about the request type.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Reaches every behavior and the handler unchanged.</param>
    /// <returns>
    /// The handler's own task when the request type has no behaviors, otherwise the task of the
    /// outermost behavior. A failure never leaves this call. A null request, a request type without
    /// exactly one handler, and a handler or behavior that throws instead of returning a task all
    /// arrive through the returned task, which ends the way the task of an async method would:
    /// canceled for an <see cref="OperationCanceledException"/>, faulted for anything else.
    /// </returns>
    public static Task<TResponse> Send<TRequest, TResponse>(
        IServiceProvider services,
        RequestDispatchState<TRequest, TResponse> state,
        TRequest request,
        CancellationToken cancellationToken)
        where TRequest : IRequest<TResponse>
    {
        if (request is null)
        {
            return Failed<TResponse>(new ArgumentNullException(nameof(request)));
        }

        Task<TResponse>? task;
        try
        {
            var hasBehaviors = state.HasBehaviors(services);

            // Resolved on every Send: a scoped or transient handler instance is never kept.
            var handler = services.GetRequiredService<IRequestHandler<TRequest, TResponse>>();
            task = hasBehaviors
                ? SendThroughPipeline(services, handler, request, cancellationToken)
                : handler.Handle(request, cancellationToken);
        }
        catch (Exception exception)
        {
            return Failed<TResponse>(exception);
        }

        return task ?? Failed<TResponse>(NoTaskReturned<TRequest>());
    }

    /// <summary>
    /// Sends a request that the caller holds as <see cref="IRequest{TResponse}"/>, once the caller has
    /// matched its runtime type to <typeparamref name="TRequest"/>. This is the path behind
    /// <see cref="IMediator.Send{TResponse}"/>.
    /// </summary>
    /// <typeparam name="TRequest">The runtime type of the request.</typeparam>
    /// <typeparam name="THandlerResponse">The response type of the request's handler.</typeparam>
    /// <typeparam name="TResponse">
    /// The response type of the call site. <see cref="IRequest{TResponse}"/> is covariant, so it can be
    /// a base type of <typeparamref name="THandlerResponse"/>.
    /// </typeparam>
    /// <param name="services">The scope that the handler and the behaviors are resolved from.</param>
    /// <param name="state">What the container knows about the request type.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Reaches every behavior and the handler unchanged.</param>
    /// <returns>
    /// The task that <see cref="Send{TRequest, TResponse}"/> returns when the two response types are
    /// the same, otherwise a task that converts its result.
    /// </returns>
    public static Task<TResponse> SendAs<TRequest, THandlerResponse, TResponse>(
        IServiceProvider services,
        RequestDispatchState<TRequest, THandlerResponse> state,
        IRequest<TResponse> request,
        CancellationToken cancellationToken)
        where TRequest : IRequest<THandlerResponse>
    {
        // Before the cast: a value-type request cannot be unboxed from null.
        if (request is null)
        {
            return Failed<TResponse>(new ArgumentNullException(nameof(request)));
        }

        var task = Send(services, state, (TRequest)request, cancellationToken);

        // Task<T> is invariant. A call site that asks for a base type of the handler's response
        // gets a task of its own; every other call site gets the task as it is.
        return task as Task<TResponse> ?? Convert<THandlerResponse, TResponse>(task);
    }

    /// <summary>
    /// Publishes a notification to the handlers registered for its type, in registration order.
    /// </summary>
    /// <typeparam name="TNotification">The runtime type of the notification.</typeparam>
    /// <param name="services">The scope that the handlers are resolved from.</param>
    /// <param name="publisher">Decides how the handlers run.</param>
    /// <param name="notification">The notification.</param>
    /// <param name="cancellationToken">Reaches the publisher and, through it, the handlers.</param>
    /// <returns>A task that completes when the publisher is done. It is already complete when the type has no handlers.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="notification"/> is <see langword="null"/>.</exception>
    public static Task Publish<TNotification>(
        IServiceProvider services,
        INotificationPublisher publisher,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        if (notification is null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        // Resolved on every Publish, for the same reason as the handler of a request.
        var resolved = services.GetServices<INotificationHandler<TNotification>>();
        var handlers = resolved as INotificationHandler<TNotification>[] ?? resolved.ToArray();
        if (handlers.Length == 0)
        {
            return Task.CompletedTask;
        }

        // The two built-in publishers are sealed, so these tests are exact. Their strategies are
        // restated below to keep the handler loop free of executor objects. Any other publisher is called.
        if (publisher is ForeachAwaitNotificationPublisher)
        {
            return PublishSequential(handlers, notification, cancellationToken);
        }

        if (publisher is TaskWhenAllNotificationPublisher)
        {
            return PublishConcurrent(handlers, notification, cancellationToken);
        }

        return PublishThrough(publisher, handlers, notification, cancellationToken);
    }

    private static Task<TResponse> SendThroughPipeline<TRequest, TResponse>(
        IServiceProvider services,
        IRequestHandler<TRequest, TResponse> handler,
        TRequest request,
        CancellationToken cancellationToken)
        where TRequest : IRequest<TResponse>
    {
        var resolved = services.GetServices<IPipelineBehavior<TRequest, TResponse>>();
        var behaviors = resolved as IPipelineBehavior<TRequest, TResponse>[] ?? resolved.ToArray();
        switch (behaviors.Length)
        {
            // The state says that the type has behaviors, and this scope has none: a container
            // other than the default one can answer differently from scope to scope.
            case 0:
                return handler.Handle(request, cancellationToken);

            case 1:
                var single = new SingleBehaviorExecution<TRequest, TResponse>(request, cancellationToken, handler);
                return behaviors[0].Handle(request, single.Next, cancellationToken);

            // The first behavior is invoked directly, without a "next" hop of its own.
            default:
                return new PipelineExecution<TRequest, TResponse>(request, cancellationToken, handler, behaviors).InvokeBehavior(0);
        }
    }

    // An async method ends its task through this builder, so this is the task an async Send would
    // have returned for the same exception, and awaiting it rethrows the instance that was caught.
    // Send is an async method in the other dispatch modes, and its failures keep that form here.
    private static Task<TResponse> Failed<TResponse>(Exception exception)
    {
        var builder = AsyncTaskMethodBuilder<TResponse>.Create();
        builder.SetException(exception);

        return builder.Task;
    }

    private static InvalidOperationException NoTaskReturned<TRequest>()
    {
        return new InvalidOperationException(
            $"The handler or a pipeline behavior for request type '{typeof(TRequest).FullName}' returned null instead of a task.");
    }

    private static async Task<TTo> Convert<TFrom, TTo>(Task<TFrom> task)
    {
        object? response = await task.ConfigureAwait(false);

        return (TTo)response!;
    }

    private static Task PublishSequential<TNotification>(
        INotificationHandler<TNotification>[] handlers,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        for (var i = 0; i < handlers.Length; i++)
        {
            var task = handlers[i].Handle(notification, cancellationToken);
            if (task.Status != TaskStatus.RanToCompletion)
            {
                return PublishSequentialSlow(i, task, handlers, notification, cancellationToken);
            }
        }

        return Task.CompletedTask;
    }

    private static async Task PublishSequentialSlow<TNotification>(
        int startIndex,
        Task firstTask,
        INotificationHandler<TNotification>[] handlers,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        await firstTask.ConfigureAwait(false);
        for (var i = startIndex + 1; i < handlers.Length; i++)
        {
            await handlers[i].Handle(notification, cancellationToken).ConfigureAwait(false);
        }
    }

    private static Task PublishConcurrent<TNotification>(
        INotificationHandler<TNotification>[] handlers,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        if (handlers.Length == 1)
        {
            return Start(handlers[0], notification, cancellationToken);
        }

        var tasks = new Task[handlers.Length];
        for (var i = 0; i < handlers.Length; i++)
        {
            tasks[i] = Start(handlers[i], notification, cancellationToken);
        }

        return Task.WhenAll(tasks);
    }

    private static Task Start<TNotification>(
        INotificationHandler<TNotification> handler,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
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

    private static Task PublishThrough<TNotification>(
        INotificationPublisher publisher,
        INotificationHandler<TNotification>[] handlers,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        var executors = new NotificationHandlerExecutor[handlers.Length];
        for (var i = 0; i < handlers.Length; i++)
        {
            var handler = handlers[i];
            executors[i] = new NotificationHandlerExecutor(
                handler,
                (published, token) => handler.Handle((TNotification)published, token));
        }

        return publisher.Publish(executors, notification, cancellationToken);
    }

    // Per-Send state of a pipeline with two or more behaviors.
    //
    // Invariant: the "next" a behavior receives is bound to that behavior's position. Every call
    // runs the rest of the pipeline from there, so a behavior that calls it again (a retry) gets
    // the inner behaviors again. One cursor shared by all positions cannot give that: it only
    // moves forward, so a second call skips whatever lies in between.
    // Nothing here is mutable, which also keeps overlapping calls to "next" independent.
    private sealed class PipelineExecution<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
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
            private readonly PipelineExecution<TRequest, TResponse> _execution;
            private readonly int _index;

            public Position(PipelineExecution<TRequest, TResponse> execution, int index)
            {
                _execution = execution;
                _index = index;
            }

            public Task<TResponse> Invoke()
                => _execution.InvokeBehavior(_index);
        }
    }

    private sealed class SingleBehaviorExecution<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        private readonly TRequest _request;
        private readonly CancellationToken _cancellationToken;
        private readonly IRequestHandler<TRequest, TResponse> _handler;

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

        public RequestHandlerDelegate<TResponse> Next { get; }

        private Task<TResponse> InvokeHandler()
            => _handler.Handle(_request, _cancellationToken);
    }
}
