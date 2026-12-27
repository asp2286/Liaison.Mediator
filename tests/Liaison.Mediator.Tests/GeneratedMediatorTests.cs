using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Liaison.Mediator;
using Liaison.Mediator.Tests;
using Liaison.Mediator.Tests.Invariants;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

// The only construction of Envelope<T> that the generated mediator of this project knows.
[assembly: GeneratedMediatorInclude(typeof(GeneratedMediatorTests.Envelope<int>))]

namespace Liaison.Mediator.Tests;

/// <summary>
/// What a source-generated mediator does beyond the invariants, which it meets as
/// <see cref="DispatchMode.Generated"/>: the typed overloads, the message types it does not know,
/// and its registration. The mediator is <see cref="GeneratedTestMediator"/>, written by the
/// generator during the build of this project.
/// </summary>
/// <remarks>
/// The invariant tests reach the mediator as <see cref="IMediator"/>. These tests hold it as its own
/// class, so a call with a message type it knows binds to a typed overload.
/// </remarks>
public class GeneratedMediatorTests
{
    private const BindingFlags Overloads = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [Fact]
    public void TheMediator_HasATypedOverload_ForEveryMessageTypeItCanReferTo()
    {
        Assert.NotNull(TypedOverload("Send", typeof(Ping)));
        Assert.NotNull(TypedOverload("Send", typeof(OpenRequest)));
        Assert.NotNull(TypedOverload("Send", typeof(Measure)));
        Assert.NotNull(TypedOverload("Publish", typeof(Pinged)));
        Assert.NotNull(TypedOverload("Publish", typeof(Ticked)));
        Assert.NotNull(TypedOverload("Publish", typeof(Envelope<int>)));

        Assert.Null(TypedOverload("Send", typeof(UnknownRequest)));
        Assert.Null(TypedOverload("Publish", typeof(UnknownNotification)));
        Assert.Null(TypedOverload("Publish", typeof(Envelope<string>)));
    }

    [Fact]
    public async Task Send_HandsBackTheTaskOfTheHandler()
    {
        var handlerTask = Task.FromResult("pong");

        await using var provider = Build(services => services.AddSingleton(Handle<Ping, string>((_, _) => handlerTask)));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        // Nothing of the mediator's own stands between the caller and the handler: no wrapper task,
        // no state machine.
        Assert.Same(handlerTask, mediator.Send(new Ping()));
        Assert.Same(handlerTask, ((IMediator)mediator).Send(new Ping()));
    }

    [Fact]
    public async Task Send_OfATypeThatIsNotSealed_DispatchesByTheRuntimeType()
    {
        await using var provider = Build(services => services
            .AddSingleton(Handle<OpenRequest, string>((_, _) => Task.FromResult("open")))
            .AddSingleton(Handle<KnownDerivedRequest, string>((_, _) => Task.FromResult("derived"))));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        OpenRequest declaredAsBase = new KnownDerivedRequest();

        Assert.Equal("open", await mediator.Send(new OpenRequest()));
        Assert.Equal("derived", await mediator.Send(declaredAsBase));
        Assert.Equal("derived", await mediator.Send(new KnownDerivedRequest()));
    }

    [Fact]
    public async Task Send_OfAnInstanceWhoseTypeTheMediatorDoesNotKnow_FailsThroughTheTask()
    {
        var calls = 0;

        await using var provider = Build(services => services
            .AddSingleton(Handle<OpenRequest, string>((_, _) =>
            {
                calls++;

                return Task.FromResult("open");
            })));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        // The typed overload of the base type is the one the compiler picks for this call.
        OpenRequest declaredAsBase = new UnknownDerivedRequest();
        var send = TaskReturnedBy(() => mediator.Send(declaredAsBase));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => send);

        AssertNamesTheTypeAndTheRemedy(error, typeof(UnknownDerivedRequest));
        Assert.Equal(TaskStatus.Faulted, send.Status);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Send_ThroughIMediator_OfATypeTheMediatorDoesNotKnow_FailsThroughTheTask()
    {
        var calls = 0;

        // The container has a handler for the type. The mediator still does not know it, and it does
        // not go looking: there is no reflection to fall back to.
        await using var provider = Build(services => services
            .AddSingleton(Handle<UnknownRequest, string>((_, _) =>
            {
                calls++;

                return Task.FromResult("found by reflection");
            })));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        var send = TaskReturnedBy(() => mediator.Send(new UnknownRequest()));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => send);

        AssertNamesTheTypeAndTheRemedy(error, typeof(UnknownRequest));
        Assert.Equal(TaskStatus.Faulted, send.Status);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Send_OfNull_FailsThroughTheTask_OnEveryTypedOverload()
    {
        await using var provider = Build(services => services
            .AddSingleton(Handle<Ping, string>((_, _) => Task.FromResult("pong")))
            .AddSingleton(Handle<OpenRequest, string>((_, _) => Task.FromResult("open"))));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        foreach (var send in new[]
        {
            TaskReturnedBy(() => mediator.Send((Ping)null!)),
            TaskReturnedBy(() => mediator.Send((OpenRequest)null!)),
        })
        {
            var error = await Assert.ThrowsAsync<ArgumentNullException>(() => send);

            Assert.Equal("request", error.ParamName);
            Assert.Equal(TaskStatus.Faulted, send.Status);
        }
    }

    [Fact]
    public async Task Send_OfAValueType_AndOfARequestWithoutAResponse_ReachTheirHandlers()
    {
        await using var provider = Build(services => services
            .AddSingleton(Handle<Measure, int>((request, _) => Task.FromResult(request.Value * 2)))
            .AddSingleton(Handle<Command, Unit>((_, _) => Task.FromResult(Unit.Value))));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        Assert.Equal(42, await mediator.Send(new Measure(21)));
        Assert.Equal(Unit.Value, await mediator.Send(new Command()));
    }

    [Fact]
    public async Task Publish_ReachesTheHandlersOfTheType_InRegistrationOrder()
    {
        var invoked = new List<string>();

        await using var provider = Build(services => services
            .AddSingleton(On<Pinged>((_, _) => Note(invoked, "first")))
            .AddSingleton(On<Pinged>((_, _) => Note(invoked, "second")))
            .AddSingleton(On<Ticked>((notification, _) => Note(invoked, "tick " + notification.Value))));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        await mediator.Publish(new Pinged());
        await mediator.Publish(new Ticked(7));

        Assert.Equal(new[] { "first", "second", "tick 7" }, invoked);
    }

    [Fact]
    public async Task Publish_OfATypeThatIsNotSealed_DispatchesByTheRuntimeType()
    {
        var invoked = new List<string>();

        await using var provider = Build(services => services
            .AddSingleton(On<OpenNotification>((_, _) => Note(invoked, "open")))
            .AddSingleton(On<KnownDerivedNotification>((_, _) => Note(invoked, "derived"))));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        OpenNotification declaredAsBase = new KnownDerivedNotification();

        await mediator.Publish(new OpenNotification());
        await mediator.Publish(declaredAsBase);
        await mediator.Publish(new KnownDerivedNotification());

        Assert.Equal(new[] { "open", "derived", "derived" }, invoked);
    }

    [Fact]
    public async Task Publish_OfAKnownTypeWithoutHandlers_Completes()
    {
        await using var provider = Build(_ => { });
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        await mediator.Publish(new Pinged());
        await mediator.Publish(new Ticked(1));
        await mediator.Publish(new OpenNotification());
    }

    [Fact]
    public async Task Publish_OfATypeTheMediatorDoesNotKnow_Throws_WhateverTheStaticType()
    {
        var calls = 0;
        Task WrongHandler()
        {
            calls++;

            return Task.CompletedTask;
        }

        await using var provider = Build(services => services
            .AddSingleton(On<OpenNotification>((_, _) => WrongHandler()))
            .AddSingleton(On<UnknownNotification>((_, _) => WrongHandler()))
            .AddSingleton(On<UnknownDerivedNotification>((_, _) => WrongHandler())));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        // The first call binds to the typed overload of the base type; the others to Publish<TNotification>.
        OpenNotification declaredAsBase = new UnknownDerivedNotification();
        var attempts = new (Func<Task> Publish, Type Unknown)[]
        {
            (() => mediator.Publish(declaredAsBase), typeof(UnknownDerivedNotification)),
            (() => mediator.Publish(new UnknownDerivedNotification()), typeof(UnknownDerivedNotification)),
            (() => mediator.Publish(new UnknownNotification()), typeof(UnknownNotification)),
            (() => mediator.Publish<INotification>(new UnknownNotification()), typeof(UnknownNotification)),
        };

        foreach (var (publish, unknown) in attempts)
        {
            // A notification the mediator knows nothing about is a missing entry, not a publish
            // with no handlers: completing here would lose it without a trace.
            var error = await Assert.ThrowsAsync<InvalidOperationException>(publish);

            AssertNamesTheTypeAndTheRemedy(error, unknown);
        }

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Publish_OfNull_IsRejected_BeforeAnythingIsResolved()
    {
        var publishersCreated = 0;

        await using var provider = Build(services => services
            .AddScoped<INotificationPublisher>(_ =>
            {
                publishersCreated++;

                return new ForeachAwaitNotificationPublisher();
            }));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        foreach (var publish in new Func<Task>[]
        {
            () => mediator.Publish((Pinged)null!),
            () => mediator.Publish((OpenNotification)null!),
            () => mediator.Publish<INotification>(null!),
        })
        {
            var error = await Assert.ThrowsAsync<ArgumentNullException>(publish);

            Assert.Equal("notification", error.ParamName);
        }

        // The answer to a null notification does not depend on what the container holds.
        Assert.Equal(0, publishersCreated);
    }

    [Fact]
    public async Task AConstructionOfAGenericType_IsDispatchedOnlyWhenTheProjectIncludesIt()
    {
        var received = new List<int>();

        await using var provider = Build(services => services
            .AddSingleton(On<Envelope<int>>((envelope, _) =>
            {
                received.Add(envelope.Value);

                return Task.CompletedTask;
            }))
            .AddSingleton(On<Envelope<string>>((_, _) => Task.CompletedTask)));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        await mediator.Publish(new Envelope<int>(5));
        await ((IMediator)mediator).Publish<INotification>(new Envelope<int>(8));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => mediator.Publish(new Envelope<string>("not included")));

        Assert.Equal(new[] { 5, 8 }, received);
        AssertNamesTheTypeAndTheRemedy(error, typeof(Envelope<string>));
    }

    [Fact]
    public async Task TheTypedOverloads_PassTheTokenOfTheCallerUnchanged()
    {
        var seen = new List<CancellationToken>();

        await using var provider = Build(services => services
            .AddSingleton(Handle<Ping, string>((_, token) =>
            {
                seen.Add(token);

                return Task.FromResult("pong");
            }))
            .AddSingleton(Handle<OpenRequest, string>((_, token) =>
            {
                seen.Add(token);

                return Task.FromResult("open");
            }))
            .AddSingleton(On<Pinged>((_, token) =>
            {
                seen.Add(token);

                return Task.CompletedTask;
            }))
            .AddSingleton(On<OpenNotification>((_, token) =>
            {
                seen.Add(token);

                return Task.CompletedTask;
            })));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();
        using var cancellation = new CancellationTokenSource();

        await mediator.Send(new Ping(), cancellation.Token);
        await mediator.Send(new OpenRequest(), cancellation.Token);
        await mediator.Publish(new Pinged(), cancellation.Token);
        await mediator.Publish(new OpenNotification(), cancellation.Token);

        Assert.Equal(4, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Fact]
    public async Task TheTypedOverloads_LetAnExceptionThroughUnchanged()
    {
        var sendFailure = new InvalidTimeZoneException("from the request handler");
        var publishFailure = new InvalidTimeZoneException("from the notification handler");

        await using var provider = Build(services => services
            .AddSingleton(Handle<Ping, string>((_, _) => Task.FromException<string>(sendFailure)))
            .AddSingleton(On<Pinged>((_, _) => Task.FromException(publishFailure))));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        Assert.Same(sendFailure, await Record.ExceptionAsync(() => mediator.Send(new Ping())));
        Assert.Same(publishFailure, await Record.ExceptionAsync(() => mediator.Publish(new Pinged())));
    }

    [Fact]
    public async Task TheTypedOverloads_ResolveTheHandlerOnEveryCall()
    {
        var created = 0;

        await using var provider = Build(services => services
            .AddTransient(_ =>
            {
                created++;

                return Handle<Ping, string>((_, _) => Task.FromResult("pong"));
            }));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();

        await mediator.Send(new Ping());
        var afterTheFirstSend = created;
        await mediator.Send(new Ping());
        await mediator.Send(new Ping());

        // The first Send of a request type in a container also counts its handlers, which resolves them once more.
        Assert.Equal(afterTheFirstSend + 2, created);
    }

    [Fact]
    public async Task WhatTheMediatorLearnsAboutARequestType_IsKeptPerContainer_NotPerScope()
    {
        var created = 0;

        await using var provider = Build(services => services
            .AddTransient(_ =>
            {
                created++;

                return Handle<Ping, string>((_, _) => Task.FromResult("pong"));
            }));

        using (var firstScope = provider.CreateScope())
        {
            await firstScope.ServiceProvider.GetRequiredService<GeneratedTestMediator>().Send(new Ping());
        }

        var afterTheFirstScope = created;

        using (var secondScope = provider.CreateScope())
        {
            await secondScope.ServiceProvider.GetRequiredService<GeneratedTestMediator>().Send(new Ping());
        }

        // The handlers of the type are counted once, on its first Send in the container. A scope
        // that comes later resolves the one handler it invokes and nothing else.
        Assert.Equal(afterTheFirstScope + 1, created);
    }

    [Fact]
    public async Task ThePublisher_IsResolvedOnTheFirstPublishOfAScope()
    {
        var created = 0;

        await using var provider = Build(services => services
            .AddSingleton(Handle<Ping, string>((_, _) => Task.FromResult("pong")))
            .AddSingleton(On<Pinged>((_, _) => Task.CompletedTask))
            .AddScoped<INotificationPublisher>(_ =>
            {
                created++;

                return new ForeachAwaitNotificationPublisher();
            }));

        using (var sendingScope = provider.CreateScope())
        {
            var mediator = sendingScope.ServiceProvider.GetRequiredService<GeneratedTestMediator>();
            await mediator.Send(new Ping());

            // A scope that only sends pays for no publisher.
            Assert.Equal(0, created);

            await mediator.Publish(new Pinged());
            await mediator.Publish(new Pinged());

            Assert.Equal(1, created);
        }

        using (var anotherScope = provider.CreateScope())
        {
            await anotherScope.ServiceProvider.GetRequiredService<IMediator>().Publish(new Pinged());

            // Asked from its own scope, so a scoped publisher is a different instance there.
            Assert.Equal(2, created);
        }
    }

    [Fact]
    public async Task AddTo_RegistersTheMediatorPerScope_UnderItsOwnTypeAndAsIMediator()
    {
        var services = new ServiceCollection();

        Assert.Same(services, GeneratedTestMediator.AddTo(services));

        Assert.Equal(ServiceLifetime.Scoped, services.Single(descriptor => descriptor.ServiceType == typeof(GeneratedTestMediator)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, services.Single(descriptor => descriptor.ServiceType == typeof(IMediator)).Lifetime);

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var scopeA = provider.CreateScope();
        using var scopeB = provider.CreateScope();

        Assert.IsType<GeneratedTestMediator>(scopeA.ServiceProvider.GetRequiredService<IMediator>());
        Assert.Same(scopeA.ServiceProvider.GetRequiredService<IMediator>(), scopeA.ServiceProvider.GetRequiredService<IMediator>());
        Assert.Same(scopeA.ServiceProvider.GetRequiredService<GeneratedTestMediator>(), scopeA.ServiceProvider.GetRequiredService<GeneratedTestMediator>());
        Assert.NotSame(scopeA.ServiceProvider.GetRequiredService<IMediator>(), scopeB.ServiceProvider.GetRequiredService<IMediator>());
    }

    [Fact]
    public void AddTo_AddsTheSequentialPublisher_OnlyWhenNoPublisherIsRegistered()
    {
        var withDefault = GeneratedTestMediator.AddTo(new ServiceCollection());

        var custom = new TaskWhenAllNotificationPublisher();
        var withCustom = GeneratedTestMediator.AddTo(new ServiceCollection().AddSingleton<INotificationPublisher>(custom));

        using var defaultProvider = withDefault.BuildServiceProvider();
        using var customProvider = withCustom.BuildServiceProvider();

        Assert.Equal(ServiceLifetime.Singleton, withDefault.Single(descriptor => descriptor.ServiceType == typeof(INotificationPublisher)).Lifetime);
        Assert.IsType<ForeachAwaitNotificationPublisher>(defaultProvider.GetRequiredService<INotificationPublisher>());
        Assert.Same(custom, Assert.Single(customProvider.GetServices<INotificationPublisher>()));
    }

    [Fact]
    public async Task AddTo_LeavesAnIMediatorThatIsAlreadyRegistered_AndStillOffersItsOwnType()
    {
        var services = new ServiceCollection();
        services.AddMediator();
        GeneratedTestMediator.AddTo(services);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();

        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IMediator));
        Assert.IsNotType<GeneratedTestMediator>(scope.ServiceProvider.GetRequiredService<IMediator>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<GeneratedTestMediator>());
    }

    [Fact]
    public void AddTo_CalledAgain_AddsNothing()
    {
        var services = GeneratedTestMediator.AddTo(new ServiceCollection());
        var count = services.Count;

        GeneratedTestMediator.AddTo(services);

        Assert.Equal(count, services.Count);
    }

    [Fact]
    public void AddTo_WithoutAServiceCollection_Throws()
    {
        var error = Assert.Throws<ArgumentNullException>(() => GeneratedTestMediator.AddTo(null!));

        Assert.Equal("services", error.ParamName);
    }

    private static ServiceProvider Build(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        register(services);
        GeneratedTestMediator.AddTo(services);

        return services.BuildServiceProvider(validateScopes: true);
    }

    private static MethodInfo? TypedOverload(string name, Type messageType)
        => typeof(GeneratedTestMediator).GetMethod(name, Overloads, binder: null, new[] { messageType, typeof(CancellationToken) }, modifiers: null);

    private static IRequestHandler<TRequest, TResponse> Handle<TRequest, TResponse>(Func<TRequest, CancellationToken, Task<TResponse>> handle)
        where TRequest : IRequest<TResponse>
        => new RequestHandler<TRequest, TResponse>(handle);

    private static INotificationHandler<TNotification> On<TNotification>(Func<TNotification, CancellationToken, Task> handle)
        where TNotification : INotification
        => new NotificationHandler<TNotification>(handle);

    private static Task Note(List<string> invoked, string handler)
    {
        invoked.Add(handler);

        return Task.CompletedTask;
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

    // A missing entry names the type and what to do about it.
    private static void AssertNamesTheTypeAndTheRemedy(InvalidOperationException error, Type unknown)
    {
        Assert.Contains("'" + unknown.FullName + "'", error.Message);
        Assert.Contains(typeof(GeneratedTestMediator).FullName!, error.Message);
        Assert.Contains("GeneratedMediatorInclude", error.Message);
    }

    internal sealed record Ping : IRequest<string>;

    internal class OpenRequest : IRequest<string>
    {
    }

    internal sealed class KnownDerivedRequest : OpenRequest
    {
    }

    internal readonly record struct Measure(int Value) : IRequest<int>;

    internal sealed record Command : IRequest;

    internal sealed record Pinged : INotification;

    internal class OpenNotification : INotification
    {
    }

    internal sealed class KnownDerivedNotification : OpenNotification
    {
    }

    internal readonly record struct Ticked(int Value) : INotification;

    internal sealed record Envelope<T>(T Value) : INotification;

    // Private, so the generated mediator cannot refer to them and does not know them.
    private sealed class UnknownDerivedRequest : OpenRequest
    {
    }

    private sealed record UnknownRequest : IRequest<string>;

    private sealed class UnknownDerivedNotification : OpenNotification
    {
    }

    private sealed record UnknownNotification : INotification;

    private sealed class RequestHandler<TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        private readonly Func<TRequest, CancellationToken, Task<TResponse>> _handle;

        public RequestHandler(Func<TRequest, CancellationToken, Task<TResponse>> handle)
        {
            _handle = handle;
        }

        public Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken)
            => _handle(request, cancellationToken);
    }

    private sealed class NotificationHandler<TNotification> : INotificationHandler<TNotification>
        where TNotification : INotification
    {
        private readonly Func<TNotification, CancellationToken, Task> _handle;

        public NotificationHandler(Func<TNotification, CancellationToken, Task> handle)
        {
            _handle = handle;
        }

        public Task Handle(TNotification notification, CancellationToken cancellationToken)
            => _handle(notification, cancellationToken);
    }
}
