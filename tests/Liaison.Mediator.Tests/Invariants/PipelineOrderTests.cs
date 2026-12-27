using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Pins what the code does today: behaviors wrap the handler in registration order, the first
/// registered outermost, on every dispatch path.
/// </summary>
/// <remarks>
/// Unlike the other classes in this folder, this is not an accepted invariant: whether the order
/// is a contract is still undecided. Until it is decided, this test only keeps a change to the
/// dispatch code from altering the order unnoticed.
/// </remarks>
public class PipelineOrderTests
{
    // 1, 2 and 3+ behaviors each take their own path through the container dispatch code.
    public static TheoryData<DispatchMode, int> BehaviorCounts => DispatchModes.AllWith(1, 2, 3, 5);

    [Theory]
    [MemberData(nameof(BehaviorCounts))]
    public async Task Send_RunsBehaviorsInRegistrationOrder_FirstRegisteredOutermost(DispatchMode mode, int behaviorCount)
    {
        var log = new List<string>();

        await using var sut = MediatorUnderTest.Create(mode, registrations =>
        {
            for (var i = 0; i < behaviorCount; i++)
            {
                var index = i;
                registrations.Wrap<Ping, string>(async (_, next, _) =>
                {
                    log.Add($"enter {index}");
                    var response = await next();
                    log.Add($"exit {index}");

                    return response;
                });
            }

            registrations.Handle<Ping, string>((_, _) =>
            {
                log.Add("handler");

                return Task.FromResult("pong");
            });
        });

        Assert.Equal("pong", await sut.Mediator.Send(new Ping()));

        var expected = new List<string>();
        for (var i = 0; i < behaviorCount; i++)
        {
            expected.Add($"enter {i}");
        }

        expected.Add("handler");
        for (var i = behaviorCount - 1; i >= 0; i--)
        {
            expected.Add($"exit {i}");
        }

        Assert.Equal(expected, log);
    }

    internal sealed record Ping : IRequest<string>;
}
