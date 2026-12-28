using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Invariant: Publish runs handlers in registration order, and the default publisher is sequential
/// and fail-fast. A publish with no handlers completes successfully.
/// </summary>
/// <remarks>
/// The default publisher's logic exists twice: inlined in the container dispatch path, and in
/// <see cref="ForeachAwaitNotificationPublisher"/> itself, which runs when a custom publisher
/// delegates to it. Both copies are pinned here.
/// </remarks>
public class PublishOrderTests
{
    public static TheoryData<DispatchMode, int> HandlerCounts => DispatchModes.AllWith(1, 2, 5);

    public static TheoryData<DispatchMode, FailureKind> Failures => DispatchModes.AllWith(
        FailureKind.ThrowsSynchronously,
        FailureKind.ReturnsFaultedTask,
        FailureKind.ThrowsAfterSuspension);

    [Theory]
    [MemberData(nameof(HandlerCounts))]
    public async Task Publish_RunsHandlersInRegistrationOrder(DispatchMode mode, int handlerCount)
    {
        var order = new List<int>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < handlerCount; i++)
            {
                var index = i;
                registrations.On<Notified>((_, _) =>
                {
                    order.Add(index);

                    return Task.CompletedTask;
                });
            }
        });

        await sut.Mediator.Publish(new Notified());

        Assert.Equal(Enumerable.Range(0, handlerCount), order);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Publish_Default_StartsAHandlerOnlyAfterThePreviousOneCompleted(DispatchMode mode)
    {
        var log = new List<string>();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .On<Notified>((_, _) => Log(log, "first"))
            .On<Notified>((_, _) => LogAndWait(log, "second", gate.Task))
            .On<Notified>((_, _) => Log(log, "third")));

        var publish = sut.Mediator.Publish(new Notified());

        Assert.Equal(new[] { "first", "second started" }, log);
        Assert.False(publish.IsCompleted);

        gate.SetResult(true);
        await publish;

        Assert.Equal(new[] { "first", "second started", "second completed", "third" }, log);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Publish_Default_StopsAtTheFirstFailure_AndSurfacesItUnchanged(DispatchMode mode, FailureKind failure)
    {
        var expected = new HandlerFailure();
        var suspension = new Suspension();
        var log = new List<string>();

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .On<Notified>((_, _) => Log(log, "first"))
            .On<Notified>((_, _) =>
            {
                log.Add("second");

                return Failing.With(failure, expected, suspension);
            })
            .On<Notified>((_, _) => Log(log, "third")));

        var thrown = await Record.ExceptionAsync(
            () => suspension.AfterReturnOf(() => sut.Mediator.Publish(new Notified())));

        Assert.Same(expected, thrown);
        Assert.Equal(new[] { "first", "second" }, log);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Publish_WithNoHandlers_CompletesSuccessfully(DispatchMode mode)
    {
        // The typed-core mediator is told about the type, and the generated one knows it from the build.
        // A type that such a mediator does not know is the missing-entry error, which is a different
        // case and throws (pinned in DispatchKeyTests and GeneratedMediatorTests).
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .DeclareNotification<Notified>());

        var publish = sut.Mediator.Publish(new Notified());
        await publish;

        Assert.Equal(TaskStatus.RanToCompletion, publish.Status);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.Containers), MemberType = typeof(DispatchModes))]
    public async Task Publish_CustomPublisher_ReceivesOneExecutorPerHandler_InRegistrationOrder(DispatchMode mode)
    {
        var publisher = new CapturingPublisher();
        var order = new List<int>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            registrations.PublishWith(publisher);

            for (var i = 0; i < 3; i++)
            {
                var index = i;
                registrations.On<Notified>((_, _) =>
                {
                    order.Add(index);

                    return Task.CompletedTask;
                });
            }
        });

        var notification = new Notified();
        await sut.Mediator.Publish(notification);

        Assert.Same(notification, publisher.Notification);
        Assert.Equal(3, publisher.Executors.Count);
        Assert.Empty(order);

        foreach (var executor in publisher.Executors)
        {
            await executor.HandlerCallback(notification, CancellationToken.None);
        }

        Assert.Equal(new[] { 0, 1, 2 }, order);
    }

    [Fact]
    public async Task ForeachAwaitPublisher_StartsAnExecutorOnlyAfterThePreviousOneCompleted()
    {
        var log = new List<string>();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executors = new[]
        {
            Executor(() => Log(log, "first")),
            Executor(() => LogAndWait(log, "second", gate.Task)),
            Executor(() => Log(log, "third")),
        };

        var publish = new ForeachAwaitNotificationPublisher().Publish(executors, new Notified(), CancellationToken.None);

        Assert.Equal(new[] { "first", "second started" }, log);
        Assert.False(publish.IsCompleted);

        gate.SetResult(true);
        await publish;

        Assert.Equal(new[] { "first", "second started", "second completed", "third" }, log);
    }

    [Theory]
    [InlineData(FailureKind.ThrowsSynchronously)]
    [InlineData(FailureKind.ReturnsFaultedTask)]
    [InlineData(FailureKind.ThrowsAfterSuspension)]
    public async Task ForeachAwaitPublisher_StopsAtTheFirstFailure_AndSurfacesItUnchanged(FailureKind failure)
    {
        var expected = new HandlerFailure();
        var suspension = new Suspension();
        var log = new List<string>();
        var executors = new[]
        {
            Executor(() => Log(log, "first")),
            Executor(() =>
            {
                log.Add("second");

                return Failing.With(failure, expected, suspension);
            }),
            Executor(() => Log(log, "third")),
        };

        var thrown = await Record.ExceptionAsync(() => suspension.AfterReturnOf(
            () => new ForeachAwaitNotificationPublisher().Publish(executors, new Notified(), CancellationToken.None)));

        Assert.Same(expected, thrown);
        Assert.Equal(new[] { "first", "second" }, log);
    }

    private static Task Log(List<string> log, string entry)
    {
        log.Add(entry);

        return Task.CompletedTask;
    }

    private static async Task LogAndWait(List<string> log, string name, Task gate)
    {
        log.Add(name + " started");
        await gate;
        log.Add(name + " completed");
    }

    private static NotificationHandlerExecutor Executor(Func<Task> handle)
        => new(new object(), (_, _) => handle());

    internal sealed record Notified : INotification;

    private sealed class HandlerFailure : Exception
    {
    }

    private sealed class CapturingPublisher : INotificationPublisher
    {
        public INotification? Notification { get; private set; }

        public List<NotificationHandlerExecutor> Executors { get; } = new();

        public Task Publish(
            IEnumerable<NotificationHandlerExecutor> handlerExecutors,
            INotification notification,
            CancellationToken cancellationToken)
        {
            Notification = notification;
            Executors.AddRange(handlerExecutors);

            return Task.CompletedTask;
        }
    }
}
