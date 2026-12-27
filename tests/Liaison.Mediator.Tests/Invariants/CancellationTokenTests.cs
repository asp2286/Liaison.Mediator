using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Invariant: the caller's <see cref="CancellationToken"/> reaches every behavior and handler unchanged.
/// The mediator neither replaces the token nor observes it on the handlers' behalf.
/// </summary>
public class CancellationTokenTests
{
    // 0, 1, 2 and 3+ behaviors each take their own path through the container dispatch code.
    public static TheoryData<DispatchMode, int> BehaviorCounts => DispatchModes.AllWith(0, 1, 2, 3, 5);

    public static TheoryData<DispatchMode, int> HandlerCounts => DispatchModes.AllWith(1, 2, 5);

    // The concurrent publisher has a dedicated single-handler path.
    public static TheoryData<DispatchMode, int> ConcurrentHandlerCounts => DispatchModes.ContainersWith(1, 3);

    [Theory]
    [MemberData(nameof(BehaviorCounts))]
    public async Task Send_PassesTheCallersTokenToTheHandlerAndEveryBehavior(DispatchMode mode, int behaviorCount)
    {
        using var cancellation = new CancellationTokenSource();
        var seen = new List<CancellationToken>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < behaviorCount; i++)
            {
                registrations.Wrap<Ping, string>((_, next, token) =>
                {
                    seen.Add(token);

                    return next();
                });
            }

            registrations.Handle<Ping, string>((_, token) =>
            {
                seen.Add(token);

                return Task.FromResult("pong");
            });
        });

        await sut.Mediator.Send(new Ping(), cancellation.Token);

        Assert.Equal(behaviorCount + 1, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_AnAlreadyCancelledToken_StillReachesTheBehaviorAndTheHandler(DispatchMode mode)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var seen = new List<CancellationToken>();

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Wrap<Ping, string>((_, next, token) =>
            {
                seen.Add(token);

                return next();
            })
            .Handle<Ping, string>((_, token) =>
            {
                seen.Add(token);

                return Task.FromResult("pong");
            }));

        // Observing the token is up to behaviors and handlers; the mediator does not throw for them.
        Assert.Equal("pong", await sut.Mediator.Send(new Ping(), cancellation.Token));
        Assert.Equal(2, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(HandlerCounts))]
    public async Task Publish_PassesTheCallersTokenToEveryHandler(DispatchMode mode, int handlerCount)
    {
        using var cancellation = new CancellationTokenSource();
        var seen = new List<CancellationToken>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < handlerCount; i++)
            {
                registrations.On<Notified>((_, token) => Capture(seen, token));
            }
        });

        await sut.Mediator.Publish(new Notified(), cancellation.Token);

        Assert.Equal(handlerCount, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Publish_PassesTheCallersTokenToTheHandlersThatFollowASuspendedOne(DispatchMode mode)
    {
        using var cancellation = new CancellationTokenSource();
        var suspension = new Suspension();
        var seen = new List<CancellationToken>();

        // Once a handler returns a pending task, the container path continues in its asynchronous half.
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .On<Notified>(async (_, token) =>
            {
                seen.Add(token);
                await suspension.Resumed;
            })
            .On<Notified>((_, token) => Capture(seen, token))
            .On<Notified>((_, token) => Capture(seen, token)));

        await suspension.AfterReturnOf(() => sut.Mediator.Publish(new Notified(), cancellation.Token));

        Assert.Equal(3, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Publish_AnAlreadyCancelledToken_StillReachesEveryHandler(DispatchMode mode)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var seen = new List<CancellationToken>();

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .On<Notified>((_, token) => Capture(seen, token))
            .On<Notified>((_, token) => Capture(seen, token)));

        await sut.Mediator.Publish(new Notified(), cancellation.Token);

        Assert.Equal(2, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(ConcurrentHandlerCounts))]
    public async Task Publish_Concurrent_PassesTheCallersTokenToEveryHandler(DispatchMode mode, int handlerCount)
    {
        using var cancellation = new CancellationTokenSource();
        var seen = new List<CancellationToken>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            registrations.PublishWith(new TaskWhenAllNotificationPublisher());

            for (var i = 0; i < handlerCount; i++)
            {
                registrations.On<Notified>((_, token) => Capture(seen, token));
            }
        });

        await sut.Mediator.Publish(new Notified(), cancellation.Token);

        Assert.Equal(handlerCount, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.Containers), MemberType = typeof(DispatchModes))]
    public async Task Publish_CustomPublisher_ReceivesTheCallersToken(DispatchMode mode)
    {
        using var cancellation = new CancellationTokenSource();
        var publisher = new RelayPublisher(tokenForHandlers: null);
        var seen = new List<CancellationToken>();

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .PublishWith(publisher)
            .On<Notified>((_, token) => Capture(seen, token))
            .On<Notified>((_, token) => Capture(seen, token)));

        await sut.Mediator.Publish(new Notified(), cancellation.Token);

        Assert.Equal(cancellation.Token, publisher.ReceivedToken);
        Assert.Equal(2, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.Containers), MemberType = typeof(DispatchModes))]
    public async Task Publish_CustomPublisher_HandlersReceiveTheTokenThePublisherPasses(DispatchMode mode)
    {
        using var callerCancellation = new CancellationTokenSource();
        using var publisherCancellation = new CancellationTokenSource();
        var seen = new List<CancellationToken>();

        // A publisher owns the token it hands to the executors (a linked token with a timeout, for example).
        // The executors forward it as given; they do not hold on to the caller's token.
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .PublishWith(new RelayPublisher(publisherCancellation.Token))
            .On<Notified>((_, token) => Capture(seen, token))
            .On<Notified>((_, token) => Capture(seen, token)));

        await sut.Mediator.Publish(new Notified(), callerCancellation.Token);

        Assert.Equal(2, seen.Count);
        Assert.All(seen, token => Assert.Equal(publisherCancellation.Token, token));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BuiltInPublisher_PassesItsTokenToEveryExecutor(bool concurrent, bool lazyExecutors)
    {
        using var cancellation = new CancellationTokenSource();
        var seen = new List<CancellationToken>();
        var executors = new[]
        {
            new NotificationHandlerExecutor(new object(), (_, token) => Capture(seen, token)),
            new NotificationHandlerExecutor(new object(), (_, token) => Capture(seen, token)),
            new NotificationHandlerExecutor(new object(), (_, token) => Capture(seen, token)),
        };

        INotificationPublisher publisher = concurrent
            ? new TaskWhenAllNotificationPublisher()
            : new ForeachAwaitNotificationPublisher();

        // The concurrent publisher sizes its task array from a collection and falls back to a list otherwise.
        await publisher.Publish(
            lazyExecutors ? executors.Where(static _ => true) : executors,
            new Notified(),
            cancellation.Token);

        Assert.Equal(3, seen.Count);
        Assert.All(seen, token => Assert.Equal(cancellation.Token, token));
    }

    private static Task Capture(List<CancellationToken> seen, CancellationToken token)
    {
        seen.Add(token);

        return Task.CompletedTask;
    }

    internal sealed record Ping : IRequest<string>;

    internal sealed record Notified : INotification;

    private sealed class RelayPublisher : INotificationPublisher
    {
        private readonly CancellationToken? _tokenForHandlers;

        public RelayPublisher(CancellationToken? tokenForHandlers)
        {
            _tokenForHandlers = tokenForHandlers;
        }

        public CancellationToken ReceivedToken { get; private set; }

        public async Task Publish(
            IEnumerable<NotificationHandlerExecutor> handlerExecutors,
            INotification notification,
            CancellationToken cancellationToken)
        {
            ReceivedToken = cancellationToken;

            foreach (var executor in handlerExecutors)
            {
                await executor.HandlerCallback(notification, _tokenForHandlers ?? cancellationToken);
            }
        }
    }
}
