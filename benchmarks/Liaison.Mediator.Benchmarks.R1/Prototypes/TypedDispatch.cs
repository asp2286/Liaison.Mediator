using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.Prototypes;

/// <summary>
/// The dispatch both prototype shapes end in, once the message type is known at compile time:
/// resolve from the container, run the pipeline or the publish strategy, hand back the handler's task.
/// </summary>
/// <remarks>
/// <para>
/// Both shapes call this, so a difference between their rows is the cost of getting here (a typed
/// overload, a type test, a table lookup) and nothing else.
/// </para>
/// <para>
/// It uses public library types only. The pipeline runner and the publish strategies restate the
/// library's own container-mode code (<c>ServiceProviderMediator</c>) without the <c>object</c>-typed
/// wrapper around them, so allocations match container mode except where that wrapper was the cause.
/// </para>
/// </remarks>
internal static class TypedDispatch
{
    public static Task<TResponse> Send<TRequest, TResponse>(
        IServiceProvider services,
        RequestState<TRequest, TResponse> state,
        TRequest request,
        CancellationToken cancellationToken)
        where TRequest : IRequest<TResponse>
    {
        var hasBehaviors = state.HasBehaviors(services);

        // Resolved on every Send: the mediator never keeps a scoped or transient handler instance.
        var handler = services.GetRequiredService<IRequestHandler<TRequest, TResponse>>();
        if (!hasBehaviors)
        {
            return handler.Handle(request, cancellationToken);
        }

        return SendThroughPipeline(services, handler, request, cancellationToken);
    }

    public static Task Publish<TNotification>(
        IServiceProvider services,
        INotificationPublisher publisher,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        var resolved = services.GetServices<INotificationHandler<TNotification>>();
        var handlers = resolved as INotificationHandler<TNotification>[] ?? resolved.ToArray();
        if (handlers.Length == 0)
        {
            return Task.CompletedTask;
        }

        // The two built-in publishers are sealed, so these tests are exact, and their strategies are
        // restated here to keep the handler loop free of executor objects. Any other publisher is called.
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
            case 0:
                return handler.Handle(request, cancellationToken);
            case 1:
                var single = new SingleBehaviorExecution<TRequest, TResponse>(request, cancellationToken, handler);
                return behaviors[0].Handle(request, single.Next, cancellationToken);
            default:
                return new PipelineExecution<TRequest, TResponse>(request, cancellationToken, handler, behaviors).InvokeBehavior(0);
        }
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
}

/// <summary>
/// What one container knows about one request type, learned on the first Send of that type.
/// </summary>
/// <remarks>
/// Container mode in the library learns the same two facts again in every scope, because its wrappers
/// live in the scoped mediator. Here they are kept per container, which assumes that a scope cannot
/// add handler or behavior registrations of its own.
/// </remarks>
internal sealed class RequestState<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private const int Unchecked = 0;
    private const int WithoutBehaviors = 1;
    private const int WithBehaviors = 2;

    // One word, and every racing thread writes the same value: a reader can never see the handler
    // rule as enforced without the matching behavior flag.
    private int _state;

    public bool HasBehaviors(IServiceProvider services)
    {
        var state = _state;
        if (state == Unchecked)
        {
            state = Check(services);
        }

        return state == WithBehaviors;
    }

    private int Check(IServiceProvider services)
    {
        // Zero or several handlers is a configuration error, never resolved by picking one.
        var handlers = 0;
        foreach (var handler in services.GetServices<IRequestHandler<TRequest, TResponse>>())
        {
            handlers++;
        }

        if (handlers == 0)
        {
            throw new InvalidOperationException($"No handler registered for request type '{typeof(TRequest).FullName}'.");
        }

        if (handlers > 1)
        {
            throw new InvalidOperationException($"Multiple handlers registered for request type '{typeof(TRequest).FullName}'.");
        }

        var state = WithoutBehaviors;
        foreach (var behavior in services.GetServices<IPipelineBehavior<TRequest, TResponse>>())
        {
            state = WithBehaviors;
            break;
        }

        _state = state;
        return state;
    }
}

/// <summary>
/// Per-Send state of a pipeline with two or more behaviors. Same rule as the library's runner:
/// the "next" a behavior receives is bound to that behavior's position, so calling it again reruns
/// the rest of the pipeline from there.
/// </summary>
internal sealed class PipelineExecution<TRequest, TResponse>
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

internal sealed class SingleBehaviorExecution<TRequest, TResponse>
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

/// <summary>
/// Turns the handler's <see cref="Task{TResult}"/> into the one the caller asked for.
/// </summary>
internal static class Responses
{
    /// <summary>
    /// A covariant call site, such as <c>Send&lt;object&gt;(request)</c>, asks for a task type the handler
    /// did not return. <see cref="Task{TResult}"/> is invariant, so this path adapts and allocates.
    /// </summary>
    public static async Task<TTo> Adapt<TFrom, TTo>(Task<TFrom> task)
    {
        object? response = await task.ConfigureAwait(false);
        return (TTo)response!;
    }

    public static async Task<TTo> Adapt<TTo>(Task<object?> task)
    {
        var response = await task.ConfigureAwait(false);
        return (TTo)response!;
    }
}

/// <summary>
/// The error an AOT-clean dispatch path raises for a message type it was never told about.
/// It names the type and the remedy, and nothing falls back to reflection.
/// </summary>
internal static class MissingEntry
{
    public static InvalidOperationException ForRequest(Type requestType)
    {
        return new InvalidOperationException(
            $"Request type '{requestType.FullName}' is not known to this mediator. " +
            "Dispatch never falls back to reflection: declare the type where the generator can see it and rebuild.");
    }

    public static InvalidOperationException ForNotification(Type notificationType)
    {
        return new InvalidOperationException(
            $"Notification type '{notificationType.FullName}' is not known to this mediator. " +
            "Dispatch never falls back to reflection: declare the type where the generator can see it and rebuild.");
    }
}
