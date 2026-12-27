using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Liaison.Mediator.Tests.Invariants;
using Xunit;

namespace Liaison.Mediator.Tests;

/// <summary>
/// A behavior's <c>next</c> is bound to that behavior's position in the pipeline: every call runs
/// the rest of the pipeline from there, on every dispatch path. A retry behavior relies on it.
/// </summary>
public class RepeatedNextTests
{
    // The container dispatch code has one path for a single behavior, one for the first five
    // behaviors of a longer pipeline and one for the behaviors after those. Five is the longest
    // pipeline that stays off the last path, six the shortest that takes it.
    private static readonly int[] Lengths = { 1, 2, 3, 5, 6, 8 };

    public static TheoryData<DispatchMode, int> BehaviorCounts => DispatchModes.AllWith(Lengths);

    public static TheoryData<DispatchMode, int> BehaviorCountsWithAnInnerBehavior => DispatchModes.AllWith(2, 3, 5, 6, 8);

    // The behavior that calls next twice is tried at every position of every pipeline length.
    public static TheoryData<DispatchMode, int, int> RepeatingPositions
    {
        get
        {
            var data = new TheoryData<DispatchMode, int, int>();
            foreach (var mode in new[] { DispatchMode.Builder, DispatchMode.Container, DispatchMode.Table, DispatchMode.TypedCore, DispatchMode.Generated })
            {
                foreach (var behaviorCount in Lengths)
                {
                    for (var repeating = 0; repeating < behaviorCount; repeating++)
                    {
                        data.Add(mode, behaviorCount, repeating);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RepeatingPositions))]
    public async Task Send_EveryCallToNext_RunsTheRestOfThePipelineFromThatBehavior(
        DispatchMode mode,
        int behaviorCount,
        int repeatingBehavior)
    {
        var log = new List<string>();
        var tokens = new List<CancellationToken>();
        var attempts = 0;
        using var cancellation = new CancellationTokenSource();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < behaviorCount; i++)
            {
                var index = i;
                registrations.Wrap<Ping, string>(async (_, next, token) =>
                {
                    log.Add($"enter {index}");
                    tokens.Add(token);
                    if (index == repeatingBehavior)
                    {
                        await next();
                    }

                    var response = await next();
                    log.Add($"exit {index}");

                    return response;
                });
            }

            registrations.Handle<Ping, string>((_, token) =>
            {
                log.Add("handler");
                tokens.Add(token);

                return Task.FromResult($"attempt {++attempts}");
            });
        });

        Assert.Equal("attempt 2", await sut.Mediator.Send(new Ping(), cancellation.Token));

        var expected = new List<string>();
        for (var i = 0; i <= repeatingBehavior; i++)
        {
            expected.Add($"enter {i}");
        }

        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = repeatingBehavior + 1; i < behaviorCount; i++)
            {
                expected.Add($"enter {i}");
            }

            expected.Add("handler");
            for (var i = behaviorCount - 1; i > repeatingBehavior; i--)
            {
                expected.Add($"exit {i}");
            }
        }

        for (var i = repeatingBehavior; i >= 0; i--)
        {
            expected.Add($"exit {i}");
        }

        Assert.Equal(expected, log);
        Assert.All(tokens, token => Assert.Equal(cancellation.Token, token));
    }

    [Theory]
    [MemberData(nameof(BehaviorCounts))]
    public async Task Send_ARetryAfterAFailure_RunsTheInnerBehaviorsAgain(DispatchMode mode, int behaviorCount)
    {
        var log = new List<string>();
        var attempts = 0;
        var failure = new InvalidOperationException("the first attempt fails");

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            registrations.Wrap<Ping, string>(async (_, next, _) =>
            {
                try
                {
                    return await next();
                }
                catch (InvalidOperationException exception) when (ReferenceEquals(exception, failure))
                {
                    log.Add("retry");

                    return await next();
                }
            });

            for (var i = 1; i < behaviorCount; i++)
            {
                var index = i;
                registrations.Wrap<Ping, string>((_, next, _) =>
                {
                    log.Add($"enter {index}");

                    return next();
                });
            }

            registrations.Handle<Ping, string>((_, _) =>
            {
                log.Add("handler");

                return ++attempts == 1 ? Task.FromException<string>(failure) : Task.FromResult("pong");
            });
        });

        Assert.Equal("pong", await sut.Mediator.Send(new Ping()));

        var expected = new List<string>();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt == 1)
            {
                expected.Add("retry");
            }

            for (var i = 1; i < behaviorCount; i++)
            {
                expected.Add($"enter {i}");
            }

            expected.Add("handler");
        }

        Assert.Equal(expected, log);
    }

    [Theory]
    [MemberData(nameof(BehaviorCountsWithAnInnerBehavior))]
    public async Task Send_ASecondCallToNext_DoesNotBypassABehaviorThatShortCircuitedTheFirstTime(
        DispatchMode mode,
        int behaviorCount)
    {
        var log = new List<string>();
        var guardCalls = 0;

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            registrations.Wrap<Ping, string>(async (_, next, _) =>
            {
                log.Add($"first: {await next()}");

                return await next();
            });

            // Answers without calling next the first time, and lets the request through after that.
            registrations.Wrap<Ping, string>((_, next, _) =>
            {
                log.Add("guard");

                return ++guardCalls == 1 ? Task.FromResult("rejected") : next();
            });

            for (var i = 2; i < behaviorCount; i++)
            {
                var index = i;
                registrations.Wrap<Ping, string>((_, next, _) =>
                {
                    log.Add($"enter {index}");

                    return next();
                });
            }

            registrations.Handle<Ping, string>((_, _) =>
            {
                log.Add("handler");

                return Task.FromResult("pong");
            });
        });

        Assert.Equal("pong", await sut.Mediator.Send(new Ping()));

        var expected = new List<string> { "guard", "first: rejected", "guard" };
        for (var i = 2; i < behaviorCount; i++)
        {
            expected.Add($"enter {i}");
        }

        expected.Add("handler");

        Assert.Equal(expected, log);
    }

    [Theory]
    [MemberData(nameof(BehaviorCountsWithAnInnerBehavior))]
    public async Task Send_OverlappingCallsToNext_EachRunTheRestOfThePipeline(DispatchMode mode, int behaviorCount)
    {
        var entered = new int[behaviorCount];
        var handled = 0;
        var suspension = new Suspension();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            registrations.Wrap<Ping, string>(async (_, next, _) =>
            {
                // The handler stays suspended until Send has returned, so the second call starts
                // while the first is still in flight.
                var first = next();
                var second = next();
                await Task.WhenAll(first, second);

                return await second;
            });

            for (var i = 1; i < behaviorCount; i++)
            {
                var index = i;
                registrations.Wrap<Ping, string>((_, next, _) =>
                {
                    entered[index]++;

                    return next();
                });
            }

            registrations.Handle<Ping, string>(async (_, _) =>
            {
                handled++;
                await suspension.Resumed;

                return "pong";
            });
        });

        var send = sut.Mediator.Send(new Ping());
        suspension.Resume();

        Assert.Equal("pong", await send);
        Assert.Equal(2, handled);
        for (var i = 1; i < behaviorCount; i++)
        {
            Assert.Equal(2, entered[i]);
        }
    }

    internal sealed record Ping : IRequest<string>;
}
