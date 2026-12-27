using Microsoft.CodeAnalysis;
using Xunit;

namespace Liaison.Mediator.SourceGenerators.Tests;

/// <summary>
/// The generator runs on every keystroke in the IDE. An edit that leaves the set of message types
/// alone must not get as far as writing the mediator again.
/// </summary>
public class IncrementalTests
{
    private const string Project = """
        using Liaison.Mediator;

        namespace Sample
        {
            [GeneratedMediator]
            public partial class AppMediator
            {
            }

            public sealed class Ping : IRequest<string> { }

            public sealed class Pinged : INotification { }

            public sealed class Envelope<T> : INotification { }
        }
        """;

    [Fact]
    public void AnEditThatAddsNoMessageType_LeavesTheModelAndTheGeneratedSourceAlone()
    {
        var first = GeneratorRun.Of(Project);

        // A new type with a base list: the generator has to look at it, and finds nothing.
        var second = first.AgainWith("Unrelated.cs", """
            namespace Sample
            {
                public sealed class Unrelated : System.IDisposable
                {
                    public void Dispose() { }
                }
            }
            """);

        AssertNotRecomputed(second, TrackingNames.Mediators);
        AssertNotRecomputed(second, TrackingNames.Messages);
        AssertNotRecomputed(second, TrackingNames.Diagnostics);
        Assert.Contains(OutputReasons(second), reason => reason == IncrementalStepRunReason.Cached);
        Assert.Equal(first.SingleSource, second.SingleSource);
    }

    [Fact]
    public void AnEditThatAddsAMessageType_ReachesTheGeneratedSource()
    {
        var first = GeneratorRun.Of(Project);

        var second = first.AgainWith("More.cs", """
            namespace Sample
            {
                public sealed class Pong : Liaison.Mediator.IRequest<int> { }
            }
            """);

        Assert.Contains(
            second.Result.TrackedSteps[TrackingNames.Messages].SelectMany(step => step.Outputs),
            output => output.Reason == IncrementalStepRunReason.Modified);
        Assert.Equal(new[] { "public Task Publish(Pinged)", "public Task<int> Send(Pong)", "public Task<string> Send(Ping)" }, second.TypedOverloads());
        Assert.NotEqual(first.SingleSource, second.SingleSource);
    }

    private static void AssertNotRecomputed(GeneratorRun run, string step)
    {
        Assert.All(
            run.Result.TrackedSteps[step].SelectMany(tracked => tracked.Outputs),
            output => Assert.True(
                output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"The '{step}' stage produced a new value ({output.Reason})."));
    }

    private static IEnumerable<IncrementalStepRunReason> OutputReasons(GeneratorRun run)
        => run.Result.TrackedOutputSteps.SelectMany(pair => pair.Value).SelectMany(step => step.Outputs).Select(output => output.Reason);
}
