using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Invariant: the mediator never caches resolved handler or behavior instances. Every dispatch
/// resolves them from the scope the mediator belongs to, so the container's lifetimes hold.
/// </summary>
public class HandlerLifetimeTests
{
    public static TheoryData<DispatchMode, ServiceLifetime> Lifetimes => DispatchModes.ContainersWith(
        ServiceLifetime.Transient,
        ServiceLifetime.Scoped,
        ServiceLifetime.Singleton);

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Send_ResolvesTheHandlerAccordingToItsLifetime(DispatchMode mode, ServiceLifetime lifetime)
    {
        await using var provider = BuildProvider(mode, services => services
            .Add(new ServiceDescriptor(typeof(IRequestHandler<Ping, string>), typeof(PingHandler), lifetime)));

        await AssertInstancesFollowLifetime<IRequestHandler<Ping, string>>(
            provider,
            lifetime,
            mediator => mediator.Send(new Ping()));
    }

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Send_ResolvesTheBehaviorAccordingToItsLifetime(DispatchMode mode, ServiceLifetime lifetime)
    {
        await using var provider = BuildProvider(mode, services => services
            .AddSingleton<IRequestHandler<Ping, string>, SilentPingHandler>()
            .Add(new ServiceDescriptor(typeof(IPipelineBehavior<Ping, string>), typeof(PingBehavior), lifetime)));

        await AssertInstancesFollowLifetime<IPipelineBehavior<Ping, string>>(
            provider,
            lifetime,
            mediator => mediator.Send(new Ping()));
    }

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Publish_ResolvesTheHandlerAccordingToItsLifetime(DispatchMode mode, ServiceLifetime lifetime)
    {
        await using var provider = BuildProvider(mode, services => services
            .Add(new ServiceDescriptor(typeof(INotificationHandler<Pinged>), typeof(PingedHandler), lifetime)));

        await AssertInstancesFollowLifetime<INotificationHandler<Pinged>>(
            provider,
            lifetime,
            mediator => mediator.Publish(new Pinged()));
    }

    private static ServiceProvider BuildProvider(DispatchMode mode, Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddSingleton<InstanceLog>();
        register(services);

        if (mode == DispatchMode.Table)
        {
            services.AddMediator(new MediatorDispatchTable(
                new[] { MediatorDispatch.ForRequest<Ping, string>() },
                new[] { MediatorDispatch.ForNotification<Pinged>() }));
        }
        else if (mode == DispatchMode.TypedCore)
        {
            TypedCoreMediator.AddTo(services, new KnownMessages().Request<Ping, string>().Notification<Pinged>());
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

    private static async Task AssertInstancesFollowLifetime<TService>(
        ServiceProvider provider,
        ServiceLifetime lifetime,
        Func<IMediator, Task> dispatch)
        where TService : class
    {
        var handled = provider.GetRequiredService<InstanceLog>().Handled;

        await using var scopeA = provider.CreateAsyncScope();
        await using var scopeB = provider.CreateAsyncScope();
        var mediatorA = scopeA.ServiceProvider.GetRequiredService<IMediator>();
        var mediatorB = scopeB.ServiceProvider.GetRequiredService<IMediator>();

        // Interleaved: an instance kept by one mediator, or shared between the two, shows up as a repeat.
        await dispatch(mediatorA);
        await dispatch(mediatorB);
        await dispatch(mediatorA);
        await dispatch(mediatorB);

        Assert.Equal(4, handled.Count);
        var (firstInA, firstInB, secondInA, secondInB) = (handled[0], handled[1], handled[2], handled[3]);

        switch (lifetime)
        {
            case ServiceLifetime.Transient:
                Assert.Equal(4, handled.Distinct(ReferenceEqualityComparer.Instance).Count());
                break;

            case ServiceLifetime.Scoped:
                Assert.Same(scopeA.ServiceProvider.GetRequiredService<TService>(), firstInA);
                Assert.Same(firstInA, secondInA);
                Assert.Same(scopeB.ServiceProvider.GetRequiredService<TService>(), firstInB);
                Assert.Same(firstInB, secondInB);
                Assert.NotSame(firstInA, firstInB);
                break;

            default:
                var singleton = provider.GetRequiredService<TService>();
                Assert.All(handled, instance => Assert.Same(singleton, instance));
                break;
        }
    }

    internal sealed record Ping : IRequest<string>;

    internal sealed record Pinged : INotification;

    // Instances are recorded when they handle a message, not when they are constructed:
    // the container dispatch path also resolves handlers to count them, and that is not a dispatch.
    private sealed class InstanceLog
    {
        public List<object> Handled { get; } = new();
    }

    private sealed class PingHandler : IRequestHandler<Ping, string>
    {
        private readonly InstanceLog _log;

        public PingHandler(InstanceLog log)
        {
            _log = log;
        }

        public Task<string> Handle(Ping request, CancellationToken cancellationToken)
        {
            _log.Handled.Add(this);

            return Task.FromResult("pong");
        }
    }

    private sealed class SilentPingHandler : IRequestHandler<Ping, string>
    {
        public Task<string> Handle(Ping request, CancellationToken cancellationToken)
            => Task.FromResult("pong");
    }

    private sealed class PingBehavior : IPipelineBehavior<Ping, string>
    {
        private readonly InstanceLog _log;

        public PingBehavior(InstanceLog log)
        {
            _log = log;
        }

        public Task<string> Handle(Ping request, RequestHandlerDelegate<string> next, CancellationToken cancellationToken)
        {
            _log.Handled.Add(this);

            return next();
        }
    }

    private sealed class PingedHandler : INotificationHandler<Pinged>
    {
        private readonly InstanceLog _log;

        public PingedHandler(InstanceLog log)
        {
            _log = log;
        }

        public Task Handle(Pinged notification, CancellationToken cancellationToken)
        {
            _log.Handled.Add(this);

            return Task.CompletedTask;
        }
    }
}
