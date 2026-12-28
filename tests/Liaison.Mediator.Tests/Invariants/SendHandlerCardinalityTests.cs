using System.Threading.Tasks;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Invariant: Send has exactly one handler per request type. Zero or several handlers
/// is a configuration error on every dispatch path, never settled at run time.
/// </summary>
public class SendHandlerCardinalityTests
{
    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_WithNoHandler_IsAConfigurationErrorThatNamesTheRequestType(DispatchMode mode)
    {
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .DeclareRequest<Ping, string>());

        var error = await ConfigurationError.From(() => sut.Mediator.Send(new Ping()));

        Assert.Contains(typeof(Ping).FullName!, error.Message);
    }

    [Fact]
    public async Task Send_Container_WithNoHandler_IsReportedByTheMediator_NotByTheContainer()
    {
        await using var sut = MediatorUnderTest.Create(DispatchMode.Container, _ => { });

        var error = await ConfigurationError.From(() => sut.Mediator.Send(new Ping()));

        // The container's own error, for the handler service it cannot find, names the request
        // type as well. The wording is what tells the mediator's check from it.
        Assert.Contains("No handler registered for request type", error.Message);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_WithSeveralHandlers_IsAConfigurationError_AndInvokesNone(DispatchMode mode)
    {
        var calls = 0;
        Task<string> Handler()
        {
            calls++;

            return Task.FromResult("pong");
        }

        // The builder rejects the second registration; the container paths reject the first Send.
        var error = await ConfigurationError.From(async () =>
        {
            await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
                .Handle<Ping, string>((_, _) => Handler())
                .Handle<Ping, string>((_, _) => Handler()));

            await sut.Mediator.Send(new Ping());
        });

        Assert.Contains(typeof(Ping).FullName!, error.Message);
        Assert.Equal(0, calls);
    }

    internal sealed record Ping : IRequest<string>;
}
