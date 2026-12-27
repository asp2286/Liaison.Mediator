using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// Invariant: registration is explicit by default. Only the <c>AddMediator</c> overload
/// that takes assemblies looks for handlers; the others use what the caller registered.
/// </summary>
public class ExplicitRegistrationTests
{
    [Theory]
    [MemberData(nameof(DispatchModes.Containers), MemberType = typeof(DispatchModes))]
    public void AddMediator_RegistersNoHandlersAndNoBehaviors(DispatchMode mode)
    {
        var services = AddMediator(new ServiceCollection(), mode);

        Assert.Contains(services, static descriptor => descriptor.ServiceType == typeof(IMediator));
        Assert.DoesNotContain(services, static descriptor => IsHandlerOrBehavior(descriptor.ServiceType));
    }

    [Theory]
    [MemberData(nameof(DispatchModes.Containers), MemberType = typeof(DispatchModes))]
    public async Task AddMediator_DoesNotFindHandlersTheCallerDidNotRegister(DispatchMode mode)
    {
        // The handlers at the end of this file are there for scanning to find;
        // the next test proves that the opt-in overload does find them.
        await using var provider = AddMediator(new ServiceCollection(), mode).BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        var error = await ConfigurationError.From(() => mediator.Send(new DiscoverableRequest()));
        Assert.Contains(typeof(DiscoverableRequest).FullName!, error.Message);

        var notification = new DiscoverableNotification();
        await mediator.Publish(notification);
        Assert.Equal(0, notification.TimesHandled);
    }

    [Fact]
    public async Task AddMediator_WithAssemblies_IsTheOptInThatFindsThem()
    {
        var services = new ServiceCollection();
        services.AddMediator(typeof(ExplicitRegistrationTests).Assembly);

        Assert.Contains(services, static descriptor => IsHandlerOrBehavior(descriptor.ServiceType));

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        Assert.Equal("found by scanning", await mediator.Send(new DiscoverableRequest()));

        var notification = new DiscoverableNotification();
        await mediator.Publish(notification);
        Assert.Equal(1, notification.TimesHandled);
    }

    private static bool IsHandlerOrBehavior(Type serviceType)
    {
        if (!serviceType.IsGenericType)
        {
            return false;
        }

        var definition = serviceType.GetGenericTypeDefinition();

        return definition == typeof(IRequestHandler<,>)
            || definition == typeof(INotificationHandler<>)
            || definition == typeof(IPipelineBehavior<,>);
    }

    private static IServiceCollection AddMediator(IServiceCollection services, DispatchMode mode)
    {
        if (mode == DispatchMode.TypedCore)
        {
            return TypedCoreMediator.AddTo(
                services,
                new KnownMessages().Request<DiscoverableRequest, string>().Notification<DiscoverableNotification>());
        }

        if (mode == DispatchMode.Generated)
        {
            return GeneratedTestMediator.AddTo(services);
        }

        if (mode != DispatchMode.Table)
        {
            return services.AddMediator();
        }

        return services.AddMediator(new MediatorDispatchTable(
            new[] { MediatorDispatch.ForRequest<DiscoverableRequest, string>() },
            new[] { MediatorDispatch.ForNotification<DiscoverableNotification>() }));
    }
}

// The handlers are file-local, not private nested: assembly scanning skips private nested types, and these
// have to be found. They take no dependencies, so the other scanning test in this assembly can register
// them without effect. The message types are internal: the generated mediator has to know them.
internal sealed class DiscoverableRequest : IRequest<string>
{
}

file sealed class DiscoverableRequestHandler : IRequestHandler<DiscoverableRequest, string>
{
    public Task<string> Handle(DiscoverableRequest request, CancellationToken cancellationToken)
        => Task.FromResult("found by scanning");
}

internal sealed class DiscoverableNotification : INotification
{
    public int TimesHandled { get; set; }
}

file sealed class DiscoverableNotificationHandler : INotificationHandler<DiscoverableNotification>
{
    public Task Handle(DiscoverableNotification notification, CancellationToken cancellationToken)
    {
        notification.TimesHandled++;

        return Task.CompletedTask;
    }
}
