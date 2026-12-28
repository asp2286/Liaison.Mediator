using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.Infrastructure;

/// <summary>
/// Mediator registrations shared by the DI benchmarks, so every scenario configures a competitor the same way.
/// </summary>
/// <remarks>
/// Liaison and the generated competitor both expose an <c>AddMediator</c> extension on
/// <see cref="IServiceCollection"/> in the same namespace, so each is called through its static class.
/// </remarks>
internal static class Registration
{
    public static IServiceCollection AddLiaison(IServiceCollection services)
    {
        return MediatorServiceCollectionExtensions.AddMediator(services);
    }

    /// <summary>
    /// Liaison's generated mediator, scoped, with the sequential publisher.
    /// </summary>
    /// <remarks>
    /// Handlers and behaviors are registered by the benchmark, exactly as for <see cref="AddLiaison"/>.
    /// The registration adds the mediator under its own type, which has the typed overloads, and as
    /// <c>IMediator</c>.
    /// </remarks>
    public static IServiceCollection AddLiaisonGenerated(IServiceCollection services)
    {
        return LiaisonGeneratedMediator.AddTo(services);
    }

    /// <summary>
    /// MediatR with a scoped mediator and its sequential publisher, registered by hand:
    /// its own <c>AddMediatR</c> scans assemblies and would pick up every handler in this project.
    /// </summary>
    public static IServiceCollection AddMediatR(IServiceCollection services)
    {
        services.AddScoped<MediatR.INotificationPublisher, MediatR.NotificationPublishers.ForeachAwaitPublisher>();
        services.AddScoped<MediatR.IMediator>(static provider =>
            new MediatR.Mediator(provider, provider.GetRequiredService<MediatR.INotificationPublisher>()));
        return services;
    }

    /// <summary>
    /// The source-generated competitor (martinothamar/Mediator), scoped, with its default sequential publisher.
    /// </summary>
    /// <remarks>
    /// The generator emits one mediator per assembly and reads its options from this call. It registers
    /// <c>PingHandler</c> and one <c>PingNotificationHandler</c> itself. Scoped matches the lifetime the
    /// Liaison and MediatR DI benchmarks use. Its documentation recommends Singleton for best performance;
    /// that configuration needs a second assembly and is not measured yet (see docs/performance.md).
    /// The registration adds the mediator under its own type, <c>Mediator.Mediator</c>, which has the
    /// typed overloads, and as its <c>IMediator</c>.
    /// </remarks>
    public static IServiceCollection AddSourceGen(IServiceCollection services)
    {
        return MediatorDependencyInjectionExtensions.AddMediator(
            services,
            static options => options.ServiceLifetime = ServiceLifetime.Scoped);
    }
}
