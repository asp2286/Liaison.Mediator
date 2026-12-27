using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Liaison.Mediator.Tests.Invariants;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Liaison.Mediator.Tests;

/// <summary>
/// <see cref="TypedDispatch"/>, called the way generated code calls it: with a scope, the state of
/// the request type, and the message.
/// </summary>
/// <remarks>
/// The dispatch invariants and <see cref="SendFailureSurfaceTests"/> run against the core as
/// <see cref="DispatchMode.TypedCore"/>. These tests cover what it promises beyond them, and the
/// parts that a mediator in front of it never lets through, such as a null request.
/// </remarks>
public class TypedDispatchTests
{
    public static TheoryData<int> WrongHandlerCounts => new() { 0, 2, 3 };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Send_WithoutBehaviors_ReturnsTheHandlersOwnTask(bool alreadyCompleted)
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handlerTask = alreadyCompleted ? Task.FromResult("pong") : pending.Task;

        await using var provider = Provider(services => services
            .AddSingleton<IRequestHandler<Ping, string>>(new Handler<Ping, string>(_ => handlerTask)));
        await using var scope = provider.CreateAsyncScope();

        var send = TypedDispatch.Send(scope.ServiceProvider, new RequestDispatchState<Ping, string>(), new Ping(), CancellationToken.None);

        Assert.Same(handlerTask, send);
    }

    [Fact]
    public async Task Send_EstablishesWhatItKnowsAboutTheTypeOnce_AndReusesItInEveryScopeOfTheContainer()
    {
        var handlersCreated = 0;
        var behaviorsCreated = 0;

        await using var provider = Provider(services => services
            .AddTransient<IRequestHandler<Ping, string>>(_ =>
            {
                handlersCreated++;

                return new Handler<Ping, string>(static _ => Task.FromResult("pong"));
            })
            .AddTransient<IPipelineBehavior<Ping, string>>(_ =>
            {
                behaviorsCreated++;

                return new PassThrough();
            }));
        var state = new RequestDispatchState<Ping, string>();

        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();

        // The first Send also resolves the handlers to count them and the behaviors to see whether
        // there are any. That is not a dispatch, and it does not happen again.
        Assert.Equal("pong", await TypedDispatch.Send(first.ServiceProvider, state, new Ping(), CancellationToken.None));
        var (handlersAfterFirst, behaviorsAfterFirst) = (handlersCreated, behaviorsCreated);

        Assert.Equal("pong", await TypedDispatch.Send(second.ServiceProvider, state, new Ping(), CancellationToken.None));
        Assert.Equal("pong", await TypedDispatch.Send(first.ServiceProvider, state, new Ping(), CancellationToken.None));
        Assert.Equal("pong", await TypedDispatch.Send(second.ServiceProvider, state, new Ping(), CancellationToken.None));

        Assert.Equal(handlersAfterFirst + 3, handlersCreated);
        Assert.Equal(behaviorsAfterFirst + 3, behaviorsCreated);
    }

    [Theory]
    [MemberData(nameof(WrongHandlerCounts))]
    public async Task Send_WithoutExactlyOneHandler_RaisesTheConfigurationErrorAsItIs_OnEverySend(int handlerCount)
    {
        var calls = 0;

        await using var provider = Provider(services =>
        {
            for (var i = 0; i < handlerCount; i++)
            {
                services.AddSingleton<IRequestHandler<Ping, string>>(new Handler<Ping, string>(_ =>
                {
                    calls++;

                    return Task.FromResult("pong");
                }));
            }
        });
        await using var scope = provider.CreateAsyncScope();
        var state = new RequestDispatchState<Ping, string>();

        // A failed first Send leaves nothing behind that would let a later one through.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var send = TaskReturnedBy(() => TypedDispatch.Send(scope.ServiceProvider, state, new Ping(), CancellationToken.None));
            var thrown = await Record.ExceptionAsync(() => send);

            // Not wrapped: the TargetInvocationException of container mode comes from its reflection.
            var error = Assert.IsType<InvalidOperationException>(thrown);
            Assert.Contains(typeof(Ping).FullName!, error.Message);
        }

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Send_FirstSendsOfATypeThatRace_AllReachTheHandler()
    {
        await using var provider = Provider(services => services
            .AddSingleton<IRequestHandler<Ping, string>>(new Handler<Ping, string>(static _ => Task.FromResult("pong")))
            .AddSingleton<IPipelineBehavior<Ping, string>>(new PassThrough()));
        var state = new RequestDispatchState<Ping, string>();
        var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var sends = Enumerable.Range(0, 64).Select(async _ =>
        {
            await start.Task.ConfigureAwait(false);
            await using var scope = provider.CreateAsyncScope();

            return await TypedDispatch.Send(scope.ServiceProvider, state, new Ping(), CancellationToken.None).ConfigureAwait(false);
        }).ToArray();

        start.SetResult(true);

        Assert.All(await Task.WhenAll(sends), static response => Assert.Equal("pong", response));
    }

    [Fact]
    public async Task Send_NullRequest_FailsThroughTheTask()
    {
        await using var provider = Provider(static _ => { });
        await using var scope = provider.CreateAsyncScope();

        var send = TaskReturnedBy(() => TypedDispatch.Send(scope.ServiceProvider, new RequestDispatchState<Ping, string>(), null!, CancellationToken.None));
        var thrown = await Record.ExceptionAsync(() => send);

        Assert.Equal("request", Assert.IsType<ArgumentNullException>(thrown).ParamName);
        Assert.Equal(TaskStatus.Faulted, send.Status);
    }

    [Fact]
    public async Task Send_HandlerThatReturnsNoTask_FailsWithAnErrorThatNamesTheRequestType()
    {
        await using var provider = Provider(services => services
            .AddSingleton<IRequestHandler<Ping, string>>(new Handler<Ping, string>(static _ => null!)));
        await using var scope = provider.CreateAsyncScope();

        var send = TaskReturnedBy(() => TypedDispatch.Send(scope.ServiceProvider, new RequestDispatchState<Ping, string>(), new Ping(), CancellationToken.None));
        var thrown = await Record.ExceptionAsync(() => send);

        Assert.Contains(typeof(Ping).FullName!, Assert.IsType<InvalidOperationException>(thrown).Message);
    }

    [Fact]
    public async Task Send_AValueTypeRequest_IsDispatchedLikeAnyOther()
    {
        await using var provider = Provider(services => services
            .AddSingleton<IRequestHandler<Measure, int>>(new Handler<Measure, int>(static request => Task.FromResult(request.Value + 1)))
            .AddSingleton<IPipelineBehavior<Measure, int>>(new Doubling()));
        await using var scope = provider.CreateAsyncScope();
        var state = new RequestDispatchState<Measure, int>();

        Assert.Equal(84, await TypedDispatch.Send(scope.ServiceProvider, state, new Measure(41), CancellationToken.None));
        Assert.Equal(84, await TypedDispatch.SendAs<Measure, int, int>(scope.ServiceProvider, state, new Measure(41), CancellationToken.None));
    }

    [Fact]
    public async Task SendAs_TheResponseTypeOfTheHandler_ReturnsTheHandlersOwnTask()
    {
        var handlerTask = Task.FromResult("pong");

        await using var provider = Provider(services => services
            .AddSingleton<IRequestHandler<Ping, string>>(new Handler<Ping, string>(_ => handlerTask)));
        await using var scope = provider.CreateAsyncScope();

        var send = TypedDispatch.SendAs<Ping, string, string>(
            scope.ServiceProvider,
            new RequestDispatchState<Ping, string>(),
            new Ping(),
            CancellationToken.None);

        Assert.Same(handlerTask, send);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendAs_ABaseTypeOfTheResponse_FailsTheWayTheHandlerDid(bool cancellation)
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Exception expected = cancellation ? new OperationCanceledException(cancelled.Token) : new Failure();

        await using var provider = Provider(services => services
            .AddSingleton<IRequestHandler<Ping, string>>(new Handler<Ping, string>(_ => throw expected)));
        await using var scope = provider.CreateAsyncScope();

        var send = TaskReturnedBy(() => TypedDispatch.SendAs<Ping, string, object>(
            scope.ServiceProvider,
            new RequestDispatchState<Ping, string>(),
            new Ping(),
            cancelled.Token));
        var thrown = await Record.ExceptionAsync(() => send);

        Assert.Same(expected, thrown);
        Assert.Equal(cancellation ? TaskStatus.Canceled : TaskStatus.Faulted, send.Status);
    }

    [Fact]
    public async Task SendAs_NullRequest_FailsThroughTheTask_AlsoForAValueTypeRequest()
    {
        await using var provider = Provider(static _ => { });
        await using var scope = provider.CreateAsyncScope();

        var sends = new Task[]
        {
            TaskReturnedBy(() => TypedDispatch.SendAs<Ping, string, string>(
                scope.ServiceProvider, new RequestDispatchState<Ping, string>(), null!, CancellationToken.None)),

            // A value-type request reaches this method boxed, and null cannot be unboxed.
            TaskReturnedBy(() => TypedDispatch.SendAs<Measure, int, int>(
                scope.ServiceProvider, new RequestDispatchState<Measure, int>(), null!, CancellationToken.None)),
        };

        foreach (var send in sends)
        {
            var thrown = await Record.ExceptionAsync(() => send);

            Assert.Equal("request", Assert.IsType<ArgumentNullException>(thrown).ParamName);
            Assert.Equal(TaskStatus.Faulted, send.Status);
        }
    }

    // IRequest<out TResponse> is covariant, so a request can be sent through a base type of its
    // response. Every dispatch path has to hand the handler's response to such a call site.
    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_ThroughABaseTypeOfTheResponse_ReturnsTheHandlersResponse(DispatchMode mode)
    {
        var response = new string('p', 4);

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Handle<Ping, string>((_, _) => Task.FromResult(response)));

        IRequest<object> request = new Ping();

        Assert.Same(response, await sut.Mediator.Send(request));
    }

    [Fact]
    public async Task Publish_NullNotification_ThrowsFromTheCall()
    {
        await using var provider = Provider(static _ => { });
        await using var scope = provider.CreateAsyncScope();

        Task? publish = null;
        var thrownByTheCall = Record.Exception(() =>
        {
            publish = TypedDispatch.Publish<Pinged>(scope.ServiceProvider, new ForeachAwaitNotificationPublisher(), null!, CancellationToken.None);
        });

        Assert.Equal("notification", Assert.IsType<ArgumentNullException>(thrownByTheCall).ParamName);
        Assert.Null(publish);
    }

    [Fact]
    public async Task Publish_WithNoHandlers_CompletesWithoutCallingThePublisher()
    {
        var publisher = new CapturingPublisher();

        await using var provider = Provider(static _ => { });
        await using var scope = provider.CreateAsyncScope();

        var publish = TypedDispatch.Publish(scope.ServiceProvider, publisher, new Pinged(), CancellationToken.None);

        Assert.Equal(TaskStatus.RanToCompletion, publish.Status);
        Assert.Equal(0, publisher.Calls);
    }

    [Fact]
    public async Task Publish_CustomPublisher_GetsTheHandlerInstancesInRegistrationOrder()
    {
        var publisher = new CapturingPublisher();
        var handlers = new[] { new PingedHandler(), new PingedHandler(), new PingedHandler() };

        await using var provider = Provider(services =>
        {
            foreach (var handler in handlers)
            {
                services.AddSingleton<INotificationHandler<Pinged>>(handler);
            }
        });
        await using var scope = provider.CreateAsyncScope();

        var notification = new Pinged();
        await TypedDispatch.Publish(scope.ServiceProvider, publisher, notification, CancellationToken.None);

        Assert.Equal(1, publisher.Calls);
        Assert.Equal(handlers, publisher.Executors.Select(static executor => executor.HandlerInstance));

        // Nothing has run yet: the publisher decides when each handler does.
        Assert.All(handlers, static handler => Assert.Null(handler.Handled));

        await publisher.Executors[1].HandlerCallback(notification, CancellationToken.None);

        Assert.Same(notification, handlers[1].Handled);
        Assert.Null(handlers[0].Handled);
        Assert.Null(handlers[2].Handled);
    }

    // Takes the task without awaiting it. A failure that left the call is caught here.
    private static Task<TResponse> TaskReturnedBy<TResponse>(Func<Task<TResponse>> send)
    {
        Task<TResponse>? task = null;
        var thrownByTheCall = Record.Exception(() => { task = send(); });

        Assert.Null(thrownByTheCall);
        Assert.NotNull(task);

        return task;
    }

    private static ServiceProvider Provider(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        register(services);

        return services.BuildServiceProvider(validateScopes: true);
    }

    internal sealed record Ping : IRequest<string>;

    private readonly record struct Measure(int Value) : IRequest<int>;

    private sealed record Pinged : INotification;

    private sealed class Failure : Exception
    {
    }

    private sealed class Handler<TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        private readonly Func<TRequest, Task<TResponse>> _handle;

        public Handler(Func<TRequest, Task<TResponse>> handle)
        {
            _handle = handle;
        }

        public Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken)
            => _handle(request);
    }

    private sealed class PassThrough : IPipelineBehavior<Ping, string>
    {
        public Task<string> Handle(Ping request, RequestHandlerDelegate<string> next, CancellationToken cancellationToken)
            => next();
    }

    private sealed class Doubling : IPipelineBehavior<Measure, int>
    {
        public async Task<int> Handle(Measure request, RequestHandlerDelegate<int> next, CancellationToken cancellationToken)
            => 2 * await next();
    }

    private sealed class PingedHandler : INotificationHandler<Pinged>
    {
        public Pinged? Handled { get; private set; }

        public Task Handle(Pinged notification, CancellationToken cancellationToken)
        {
            Handled = notification;

            return Task.CompletedTask;
        }
    }

    private sealed class CapturingPublisher : INotificationPublisher
    {
        public int Calls { get; private set; }

        public List<NotificationHandlerExecutor> Executors { get; } = new();

        public Task Publish(
            IEnumerable<NotificationHandlerExecutor> handlerExecutors,
            INotification notification,
            CancellationToken cancellationToken)
        {
            Calls++;
            Executors.AddRange(handlerExecutors);

            return Task.CompletedTask;
        }
    }
}
