using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Invariant: handler and behavior exceptions propagate unchanged. The caller gets the very
/// exception object that was thrown: not swallowed, not replaced, not wrapped.
/// </summary>
/// <remarks>
/// Publish with the default publisher is covered by the fail-fast tests in <see cref="PublishOrderTests"/>.
/// </remarks>
public class ExceptionPropagationTests
{
    private const int BehaviorCount = 3;

    public static TheoryData<DispatchMode, FailureKind> Failures => DispatchModes.AllWith(
        FailureKind.ThrowsSynchronously,
        FailureKind.ReturnsFaultedTask,
        FailureKind.ThrowsAfterSuspension);

    // 1, 2 and 3+ behaviors each take their own path through the container dispatch code.
    public static TheoryData<DispatchMode, int> BehaviorCounts => DispatchModes.AllWith(1, 2, 3, 5);

    // The concurrent publisher has a dedicated single-handler path.
    public static TheoryData<DispatchMode, int> ConcurrentHandlerCounts => DispatchModes.ContainersWith(1, 3);

    public static TheoryData<DispatchMode, int, bool> BehaviorFailures
    {
        get
        {
            var data = new TheoryData<DispatchMode, int, bool>();
            foreach (var mode in new[] { DispatchMode.Builder, DispatchMode.Container, DispatchMode.Table, DispatchMode.TypedCore, DispatchMode.Generated })
            {
                for (var failingBehavior = 0; failingBehavior < BehaviorCount; failingBehavior++)
                {
                    data.Add(mode, failingBehavior, false);
                    data.Add(mode, failingBehavior, true);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Send_HandlerException_ReachesTheCallerUnchanged(DispatchMode mode, FailureKind failure)
    {
        var expected = new HandlerFailure();
        var suspension = new Suspension();

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Handle<Ping, string>((_, _) => Failing.With<string>(failure, expected, suspension)));

        var thrown = await Record.ExceptionAsync(
            () => suspension.AfterReturnOf(() => sut.Mediator.Send(new Ping())));

        Assert.Same(expected, thrown);
    }

    [Theory]
    [MemberData(nameof(BehaviorCounts))]
    public async Task Send_HandlerException_PassesThroughEveryBehaviorUnchanged(DispatchMode mode, int behaviorCount)
    {
        var expected = new HandlerFailure();
        var observed = new List<Exception>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < behaviorCount; i++)
            {
                registrations.Wrap<Ping, string>(async (_, next, _) =>
                {
                    try
                    {
                        return await next();
                    }
                    catch (Exception exception)
                    {
                        observed.Add(exception);

                        throw;
                    }
                });
            }

            registrations.Handle<Ping, string>((_, _) => throw expected);
        });

        var thrown = await Record.ExceptionAsync(() => sut.Mediator.Send(new Ping()));

        Assert.Same(expected, thrown);
        Assert.Equal(behaviorCount, observed.Count);
        Assert.All(observed, exception => Assert.Same(expected, exception));
    }

    [Theory]
    [MemberData(nameof(BehaviorFailures))]
    public async Task Send_BehaviorException_ReachesTheCallerUnchanged(DispatchMode mode, int failingBehavior, bool afterNext)
    {
        var expected = new BehaviorFailure();
        var handlerCalls = 0;

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < BehaviorCount; i++)
            {
                var fails = i == failingBehavior;
                registrations.Wrap<Ping, string>(async (_, next, _) =>
                {
                    if (fails && !afterNext)
                    {
                        throw expected;
                    }

                    var response = await next();
                    if (fails)
                    {
                        throw expected;
                    }

                    return response;
                });
            }

            registrations.Handle<Ping, string>((_, _) =>
            {
                handlerCalls++;

                return Task.FromResult("pong");
            });
        });

        var thrown = await Record.ExceptionAsync(() => sut.Mediator.Send(new Ping()));

        Assert.Same(expected, thrown);
        Assert.Equal(afterNext ? 1 : 0, handlerCalls);
    }

    [Theory]
    [MemberData(nameof(ConcurrentHandlerCounts))]
    public async Task Publish_Concurrent_AggregatesTheOriginalExceptions(DispatchMode mode, int handlerCount)
    {
        var kinds = new[] { FailureKind.ThrowsSynchronously, FailureKind.ReturnsFaultedTask, FailureKind.ThrowsAfterSuspension };
        var suspension = new Suspension();
        var failures = new List<Exception>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            registrations.PublishWith(new TaskWhenAllNotificationPublisher());

            for (var i = 0; i < handlerCount; i++)
            {
                var kind = kinds[i % kinds.Length];
                var failure = new HandlerFailure();
                failures.Add(failure);
                registrations.On<Notified>((_, _) => Failing.With(kind, failure, suspension));
            }
        });

        var publish = sut.Mediator.Publish(new Notified());
        suspension.Resume();
        var thrown = await Record.ExceptionAsync(() => publish);

        Assert.Contains(thrown, failures);
        Assert.NotNull(publish.Exception);
        Assert.Equal(handlerCount, publish.Exception.InnerExceptions.Count);
        Assert.All(failures, failure => Assert.Contains(failure, publish.Exception.InnerExceptions));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.Containers), MemberType = typeof(DispatchModes))]
    public async Task Publish_CustomPublisher_HandlerExceptionReachesTheCallerUnchanged(DispatchMode mode)
    {
        var expected = new HandlerFailure();

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .PublishWith(new AwaitingPublisher())
            .On<Notified>((_, _) => Task.CompletedTask)
            .On<Notified>((_, _) => throw expected));

        var thrown = await Record.ExceptionAsync(() => sut.Mediator.Publish(new Notified()));

        Assert.Same(expected, thrown);
    }

    internal sealed record Ping : IRequest<string>;

    internal sealed record Notified : INotification;

    private sealed class HandlerFailure : Exception
    {
    }

    private sealed class BehaviorFailure : Exception
    {
    }

    private sealed class AwaitingPublisher : INotificationPublisher
    {
        public async Task Publish(
            IEnumerable<NotificationHandlerExecutor> handlerExecutors,
            INotification notification,
            CancellationToken cancellationToken)
        {
            foreach (var executor in handlerExecutors)
            {
                await executor.HandlerCallback(notification, cancellationToken);
            }
        }
    }
}
