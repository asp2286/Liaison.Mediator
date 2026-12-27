using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Liaison.Mediator.Tests.Invariants;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Liaison.Mediator.Tests;

/// <summary>
/// A failure of Send reaches the caller through the returned task, on every dispatch path. The
/// <c>Send</c> call itself never throws, however early the failure happens, so a caller that keeps
/// the task and awaits it later meets the failure there and nowhere else.
/// </summary>
/// <remarks>
/// <para>
/// The failures here all happen before the mediator has a task to hand back: there is no request,
/// there is no usable handler, or a handler or behavior throws, or returns nothing, where it should
/// return a task. A failure that a handler reports through its own task already has a task to
/// travel in.
/// </para>
/// <para>
/// <see cref="ExceptionPropagationTests"/> pins which exception the caller gets. It awaits the call
/// directly, which accepts an exception from either route. These tests take the task first and
/// look at it afterwards.
/// </para>
/// </remarks>
public class SendFailureSurfaceTests
{
    // The container dispatch code has one path without behaviors, one for a single behavior, one
    // for the first five behaviors of a longer pipeline and one for the behaviors after those.
    private static readonly int[] PipelineLengths = { 0, 1, 2, 6 };

    // Every position of every pipeline length fails in turn. A position below the behavior count
    // is a behavior; the position equal to it is the handler.
    public static TheoryData<DispatchMode, int, int> FailingPositions
    {
        get
        {
            var data = new TheoryData<DispatchMode, int, int>();
            foreach (var mode in new[] { DispatchMode.Builder, DispatchMode.Container, DispatchMode.Table, DispatchMode.TypedCore, DispatchMode.Generated })
            {
                foreach (var behaviorCount in PipelineLengths)
                {
                    for (var failingPosition = 0; failingPosition <= behaviorCount; failingPosition++)
                    {
                        data.Add(mode, behaviorCount, failingPosition);
                    }
                }
            }

            return data;
        }
    }

    // The table path fails in one place for a type it has no entry for, and in another for an
    // entry without a handler. So does the typed-core path, for a type its mediator does not know
    // and for one it knows. The other paths have nothing to declare. The generated mediator knows
    // the request type of these tests from the build; GeneratedMediatorTests has a type it does not know.
    public static TheoryData<DispatchMode, bool> RequestsWithoutAHandler => new()
    {
        { DispatchMode.Builder, false },
        { DispatchMode.Container, false },
        { DispatchMode.Table, false },
        { DispatchMode.Table, true },
        { DispatchMode.TypedCore, false },
        { DispatchMode.TypedCore, true },
        { DispatchMode.Generated, false },
    };

    // The first Send of a request type also checks its handlers; later ones only resolve the handler.
    public static TheoryData<DispatchMode, bool> HandlerCreationFailures => DispatchModes.ContainersWith(false, true);

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_NullRequest_FailsThroughTheTask(DispatchMode mode)
    {
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Handle<Ping, string>((_, _) => Task.FromResult("pong")));

        var send = TaskReturnedBy(() => sut.Mediator.Send<string>(null!));
        var thrown = await Record.ExceptionAsync(() => send);

        var exception = Assert.IsType<ArgumentNullException>(thrown);
        Assert.Equal("request", exception.ParamName);
        Assert.Equal(TaskStatus.Faulted, send.Status);
    }

    [Theory]
    [MemberData(nameof(RequestsWithoutAHandler))]
    public async Task Send_WithNoHandler_FailsThroughTheTask(DispatchMode mode, bool declared)
    {
        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            if (declared)
            {
                registrations.DeclareRequest<Ping, string>();
            }
        });

        var send = TaskReturnedBy(() => sut.Mediator.Send(new Ping()));
        var error = await ConfigurationError.From(() => send);

        Assert.Contains(typeof(Ping).FullName!, error.Message);
        Assert.Equal(TaskStatus.Faulted, send.Status);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.Containers), MemberType = typeof(DispatchModes))]
    public async Task Send_WithSeveralHandlers_FailsThroughTheTask(DispatchMode mode)
    {
        // The builder rejects the second registration, so only the container paths get as far as Send.
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Handle<Ping, string>((_, _) => Task.FromResult("first"))
            .Handle<Ping, string>((_, _) => Task.FromResult("second")));

        var send = TaskReturnedBy(() => sut.Mediator.Send(new Ping()));
        var error = await ConfigurationError.From(() => send);

        Assert.Contains(typeof(Ping).FullName!, error.Message);
        Assert.Equal(TaskStatus.Faulted, send.Status);
    }

    [Theory]
    [MemberData(nameof(HandlerCreationFailures))]
    public async Task Send_HandlerTheContainerCannotCreate_FailsThroughTheTask(DispatchMode mode, bool afterASuccessfulSend)
    {
        var expected = new Failure();
        var broken = !afterASuccessfulSend;

        await using var provider = BuildProvider(mode, services => services
            .AddTransient<IRequestHandler<Ping, string>>(_ => broken ? throw expected : new PongHandler()));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        if (afterASuccessfulSend)
        {
            Assert.Equal("pong", await mediator.Send(new Ping()));
            broken = true;
        }

        var send = TaskReturnedBy(() => mediator.Send(new Ping()));
        var thrown = await Record.ExceptionAsync(() => send);

        // On its first Send of a request type the reflection-based container path wraps what the
        // container throws, as it wraps a configuration error; see ConfigurationError.
        Assert.Same(expected, thrown is TargetInvocationException wrapped ? wrapped.InnerException : thrown);
        Assert.Equal(TaskStatus.Faulted, send.Status);
    }

    [Theory]
    [MemberData(nameof(FailingPositions))]
    public async Task Send_HandlerOrBehaviorThatThrowsInsteadOfReturningATask_FaultsTheTask(
        DispatchMode mode,
        int behaviorCount,
        int failingPosition)
    {
        var expected = new Failure();

        await using var sut = PipelineThatFailsAt(mode, behaviorCount, failingPosition, () => throw expected);

        var send = TaskReturnedBy(() => sut.Mediator.Send(new Ping()));
        var thrown = await Record.ExceptionAsync(() => send);

        Assert.Same(expected, thrown);
        Assert.Equal(TaskStatus.Faulted, send.Status);
        Assert.Same(expected, Assert.Single(send.Exception!.InnerExceptions));
    }

    [Theory]
    [MemberData(nameof(FailingPositions))]
    public async Task Send_HandlerOrBehaviorThatThrowsACancellation_CancelsTheTask(
        DispatchMode mode,
        int behaviorCount,
        int failingPosition)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var expected = new OperationCanceledException(cancellation.Token);

        await using var sut = PipelineThatFailsAt(mode, behaviorCount, failingPosition, () => throw expected);

        var send = TaskReturnedBy(() => sut.Mediator.Send(new Ping(), cancellation.Token));
        var thrown = await Record.ExceptionAsync(() => send);

        // The task ends the way the task of an async method does: a cancellation exception cancels
        // it instead of faulting it, and awaiting it still rethrows the exception that was thrown.
        Assert.Same(expected, thrown);
        Assert.Equal(TaskStatus.Canceled, send.Status);
    }

    [Theory]
    [MemberData(nameof(FailingPositions))]
    public async Task Send_HandlerOrBehaviorThatReturnsNoTask_StillReturnsATaskAndItFails(
        DispatchMode mode,
        int behaviorCount,
        int failingPosition)
    {
        await using var sut = PipelineThatFailsAt(mode, behaviorCount, failingPosition, () => null!);

        var send = TaskReturnedBy(() => sut.Mediator.Send(new Ping()));
        var thrown = await Record.ExceptionAsync(() => send);

        // Which exception is not pinned: today it is the NullReferenceException of whichever
        // dispatch code touched the missing task first.
        Assert.NotNull(thrown);
        Assert.Equal(TaskStatus.Faulted, send.Status);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_RequestWithoutAResponse_FailsThroughTheTask(DispatchMode mode)
    {
        // Unit is a value type, and a value-type response gets its own copy of generic dispatch code.
        var expected = new Failure();

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Handle<Command, Unit>((_, _) => throw expected));

        var send = TaskReturnedBy(() => sut.Mediator.Send(new Command()));
        var thrown = await Record.ExceptionAsync(() => send);

        Assert.Same(expected, thrown);
        Assert.Equal(TaskStatus.Faulted, send.Status);
    }

    // Takes the task without awaiting it. A failure that left the Send call is caught here.
    private static Task<TResponse> TaskReturnedBy<TResponse>(Func<Task<TResponse>> send)
    {
        Task<TResponse>? task = null;
        var thrownByTheCall = Record.Exception(() => { task = send(); });

        Assert.Null(thrownByTheCall);
        Assert.NotNull(task);

        return task;
    }

    // One position fails and every other one only passes the call on. Nothing in the pipeline is
    // an async method: an async behavior would catch what an inner position throws and report it
    // through a task of its own, and the mediator would never see the throw.
    private static MediatorUnderTest PipelineThatFailsAt(
        DispatchMode mode,
        int behaviorCount,
        int failingPosition,
        Func<Task<string>> fail)
    {
        return MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < behaviorCount; i++)
            {
                var fails = i == failingPosition;
                registrations.Wrap<Ping, string>((_, next, _) => fails ? fail() : next());
            }

            var handlerFails = failingPosition == behaviorCount;
            registrations.Handle<Ping, string>((_, _) => handlerFails ? fail() : Task.FromResult("pong"));
        });
    }

    private static ServiceProvider BuildProvider(DispatchMode mode, Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        register(services);

        if (mode == DispatchMode.Table)
        {
            services.AddMediator(new MediatorDispatchTable(
                new[] { MediatorDispatch.ForRequest<Ping, string>() },
                Array.Empty<NotificationDispatchEntry>()));
        }
        else if (mode == DispatchMode.TypedCore)
        {
            TypedCoreMediator.AddTo(services, new KnownMessages().Request<Ping, string>());
        }
        else if (mode == DispatchMode.Generated)
        {
            GeneratedTestMediator.AddTo(services);
        }
        else
        {
            services.AddMediator();
        }

        return services.BuildServiceProvider(validateScopes: true);
    }

    internal sealed record Ping : IRequest<string>;

    internal sealed record Command : IRequest;

    private sealed class PongHandler : IRequestHandler<Ping, string>
    {
        public Task<string> Handle(Ping request, CancellationToken cancellationToken)
            => Task.FromResult("pong");
    }

    private sealed class Failure : Exception
    {
    }
}
