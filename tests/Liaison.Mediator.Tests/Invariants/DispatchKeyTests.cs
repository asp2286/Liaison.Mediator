using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Invariant: the dispatch key is the exact runtime type of the message, for Send and for Publish.
/// The static type at the call site, a base type or an interface never selects a handler.
/// </summary>
public class DispatchKeyTests
{
    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_SelectsTheHandlerOfTheRuntimeType(DispatchMode mode)
    {
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Handle<BaseRequest, string>((_, _) => Task.FromResult("base"))
            .Handle<DerivedRequest, string>((_, _) => Task.FromResult("derived")));

        BaseRequest declaredAsBase = new DerivedRequest();

        Assert.Equal("derived", await sut.Mediator.Send(declaredAsBase));
        Assert.Equal("base", await sut.Mediator.Send(new BaseRequest()));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Send_DoesNotFallBackToTheHandlerOfABaseTypeOrAnInterface(DispatchMode mode)
    {
        var calls = 0;
        Task<string> WrongHandler()
        {
            calls++;

            return Task.FromResult("wrong handler");
        }

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .Handle<BaseRequest, string>((_, _) => WrongHandler())
            .Handle<IAuditedRequest, string>((_, _) => WrongHandler()));

        var error = await ConfigurationError.From(() => sut.Mediator.Send(new DerivedRequest()));

        Assert.Contains(typeof(DerivedRequest).FullName!, error.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Send_Table_AnEntryForTheDerivedTypeDoesNotBorrowTheBaseTypeHandler()
    {
        var calls = 0;

        await using var sut = MediatorUnderTest.Create(DispatchMode.Table, registrations => registrations
            .Handle<BaseRequest, string>((_, _) =>
            {
                calls++;

                return Task.FromResult("base");
            })
            .DeclareRequest<DerivedRequest, string>());

        var error = await ConfigurationError.From(() => sut.Mediator.Send(new DerivedRequest()));

        Assert.Contains(typeof(DerivedRequest).FullName!, error.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Send_TypedCore_AKnownDerivedTypeDoesNotBorrowTheBaseTypeHandler()
    {
        var calls = 0;

        await using var sut = MediatorUnderTest.Create(DispatchMode.TypedCore, registrations => registrations
            .Handle<BaseRequest, string>((_, _) =>
            {
                calls++;

                return Task.FromResult("base");
            })
            .DeclareRequest<DerivedRequest, string>());

        var error = await ConfigurationError.From(() => sut.Mediator.Send(new DerivedRequest()));

        Assert.Contains(typeof(DerivedRequest).FullName!, error.Message);
        Assert.Equal(0, calls);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Publish_SelectsTheHandlersOfTheRuntimeType_WhateverTheStaticType(DispatchMode mode)
    {
        var invoked = new List<string>();
        Task Note(string handler)
        {
            invoked.Add(handler);

            return Task.CompletedTask;
        }

        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .On<BaseNotification>((_, _) => Note("base"))
            .On<DerivedNotification>((_, _) => Note("derived")));

        await sut.Mediator.Publish<BaseNotification>(new DerivedNotification());
        await sut.Mediator.Publish<IAuditedNotification>(new DerivedNotification());
        await sut.Mediator.Publish<INotification>(new DerivedNotification());
        await sut.Mediator.Publish(new BaseNotification());

        Assert.Equal(new[] { "derived", "derived", "derived", "base" }, invoked);
    }

    [Theory]
    [MemberData(nameof(DispatchModes.All), MemberType = typeof(DispatchModes))]
    public async Task Publish_DoesNotReachTheHandlersOfABaseTypeOrAnInterface(DispatchMode mode)
    {
        var calls = 0;
        Task WrongHandler()
        {
            calls++;

            return Task.CompletedTask;
        }

        // The derived type is known to the dispatch table and has no handlers of its own,
        // so on every path this is a publish with no handlers.
        await using var sut = MediatorUnderTest.Create(mode, registrations => registrations
            .On<BaseNotification>((_, _) => WrongHandler())
            .On<IAuditedNotification>((_, _) => WrongHandler())
            .On<INotification>((_, _) => WrongHandler())
            .DeclareNotification<DerivedNotification>());

        await sut.Mediator.Publish(new DerivedNotification());
        await sut.Mediator.Publish<BaseNotification>(new DerivedNotification());
        await sut.Mediator.Publish<IAuditedNotification>(new DerivedNotification());
        await sut.Mediator.Publish<INotification>(new DerivedNotification());

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Publish_Table_ARuntimeTypeWithoutAnEntryThrows_EvenWhenTheStaticTypeHasOne()
    {
        var calls = 0;

        await using var sut = MediatorUnderTest.Create(DispatchMode.Table, registrations => registrations
            .On<BaseNotification>((_, _) =>
            {
                calls++;

                return Task.CompletedTask;
            }));

        // Keyed by the static type, this notification would be handed to the base-type handler.
        // Treated as a publish with no handlers, it would be lost without a trace.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.Mediator.Publish<BaseNotification>(new DerivedNotification()));

        Assert.Contains(typeof(DerivedNotification).FullName!, error.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Send_Generated_ARuntimeTypeTheMediatorDoesNotKnowFails_EvenWhenItsBaseTypeIsKnown()
    {
        var calls = 0;

        await using var sut = MediatorUnderTest.Create(DispatchMode.Generated, registrations => registrations
            .Handle<BaseRequest, string>((_, _) =>
            {
                calls++;

                return Task.FromResult("base");
            }));

        BaseRequest declaredAsBase = new UnknownDerivedRequest();

        var error = await ConfigurationError.From(() => sut.Mediator.Send(declaredAsBase));

        Assert.Contains(typeof(UnknownDerivedRequest).FullName!, error.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Publish_Generated_ARuntimeTypeTheMediatorDoesNotKnowThrows_EvenWhenTheStaticTypeIsKnown()
    {
        var calls = 0;

        await using var sut = MediatorUnderTest.Create(DispatchMode.Generated, registrations => registrations
            .On<BaseNotification>((_, _) =>
            {
                calls++;

                return Task.CompletedTask;
            }));

        // Keyed by the static type, this notification would be handed to the base-type handler.
        // Treated as a publish with no handlers, it would be lost without a trace.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.Mediator.Publish<BaseNotification>(new UnknownDerivedNotification()));

        Assert.Contains(typeof(UnknownDerivedNotification).FullName!, error.Message);
        Assert.Equal(0, calls);
    }

    private interface IAuditedRequest : IRequest<string>
    {
    }

    internal class BaseRequest : IRequest<string>
    {
    }

    internal sealed class DerivedRequest : BaseRequest, IAuditedRequest
    {
    }

    private interface IAuditedNotification : INotification
    {
    }

    internal class BaseNotification : INotification
    {
    }

    internal sealed class DerivedNotification : BaseNotification, IAuditedNotification
    {
    }

    // Private, so the generated mediator cannot refer to them and does not know them.
    private sealed class UnknownDerivedRequest : BaseRequest
    {
    }

    private sealed class UnknownDerivedNotification : BaseNotification
    {
    }
}
