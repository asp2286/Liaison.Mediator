using System;
using System.Threading.Tasks;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// The ways a handler or a behavior can fail. Each takes a different route through
/// the dispatch code, and the caller has to see the same exception on all of them.
/// </summary>
public enum FailureKind
{
    /// <summary>Throws before it returns a task.</summary>
    ThrowsSynchronously,

    /// <summary>Returns a task that is already faulted.</summary>
    ReturnsFaultedTask,

    /// <summary>Returns a pending task, which faults once the <see cref="Suspension"/> ends.</summary>
    ThrowsAfterSuspension,
}

internal static class Failing
{
    public static Task With(FailureKind kind, Exception exception, Suspension suspension)
        => With<object?>(kind, exception, suspension);

    public static Task<T> With<T>(FailureKind kind, Exception exception, Suspension suspension)
    {
        switch (kind)
        {
            case FailureKind.ThrowsSynchronously:
                throw exception;

            case FailureKind.ReturnsFaultedTask:
                return Task.FromException<T>(exception);

            default:
                return ThrowOnceResumed<T>(exception, suspension);
        }
    }

    private static async Task<T> ThrowOnceResumed<T>(Exception exception, Suspension suspension)
    {
        await suspension.Resumed;

        throw exception;
    }
}

/// <summary>
/// Keeps handlers under test suspended until the dispatch call has returned. The dispatch code
/// branches on whether a handler's task is already complete, and a handler that merely yields
/// races with that check; a suspension makes the mediator see a pending task every time.
/// </summary>
internal sealed class Suspension
{
    private readonly TaskCompletionSource<bool> _resumed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What a handler awaits to stay suspended.</summary>
    public Task Resumed => _resumed.Task;

    public void Resume() => _resumed.TrySetResult(true);

    /// <summary>Starts the dispatch, resumes the handlers once the call has returned, and awaits the outcome.</summary>
    public async Task AfterReturnOf(Func<Task> dispatch)
    {
        var dispatched = dispatch();
        Resume();
        await dispatched;
    }
}
