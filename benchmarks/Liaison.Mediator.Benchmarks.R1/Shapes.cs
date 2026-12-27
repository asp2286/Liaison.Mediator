using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Liaison.Mediator.Benchmarks.R1.LibraryCore;
using Liaison.Mediator.Benchmarks.R1.Messages;
using Liaison.Mediator.Benchmarks.R1.Prototypes;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1;

/// <summary>
/// Registers one mediator per call: the library's two container modes, the two prototype shapes,
/// the generated mediator over the library's typed core, and the source-generated competitor.
/// Handlers and behaviors are registered by the caller.
/// </summary>
/// <remarks>
/// Liaison and the competitor both expose an <c>AddMediator</c> extension on
/// <see cref="IServiceCollection"/> in the same namespace, so each is called through its static class.
/// </remarks>
internal static class Shapes
{
    private static readonly MediatorDispatchTable s_libraryTable = new(
        [MediatorDispatch.ForRequest<OpenRequest, Pong>(), MediatorDispatch.ForRequest<Ping, Pong>()],
        [MediatorDispatch.ForNotification<PingNotification>()]);

    private static readonly TypedTableDefinition s_typedTable = new TypedTableDefinition()
        .Request<OpenRequest, Pong>()
        .Request<Ping, Pong>()
        .Notification<PingNotification>();

    /// <summary>
    /// False under Native AOT: container mode builds its wrappers with reflection.
    /// </summary>
    public static bool ContainerModeAvailable => RuntimeFeature.IsDynamicCodeSupported;

    /// <summary>
    /// The library today: <c>AddMediator()</c>, wrappers closed by reflection.
    /// </summary>
    [UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode",
        Justification = "Container mode is measured on JIT runtimes only. Every caller checks ContainerModeAvailable " +
            "first, and the Native AOT run selects rows by category, so this registration is never dispatched through " +
            "where dynamic code is unavailable.")]
    public static IServiceCollection AddContainerMode(IServiceCollection services)
        => MediatorServiceCollectionExtensions.AddMediator(services);

    /// <summary>
    /// The library's table mode as it is in <c>main</c>: <c>AddMediator(IMediatorDispatchTable)</c>.
    /// </summary>
    public static IServiceCollection AddLibraryTable(IServiceCollection services)
        => MediatorServiceCollectionExtensions.AddMediator(services, s_libraryTable);

    /// <summary>
    /// Prototype: the table shape with typed entries.
    /// </summary>
    public static IServiceCollection AddTypedTable(IServiceCollection services)
        => TypedTableRegistration.AddTypedTableMediator(services, s_typedTable);

    /// <summary>
    /// Prototype: the generated mediator.
    /// </summary>
    public static IServiceCollection AddGenerated(IServiceCollection services)
        => GeneratedMediatorRegistration.AddGeneratedMediator(services);

    /// <summary>
    /// Prototype: the generated mediator whose runtime-type path for requests is a lookup.
    /// </summary>
    public static IServiceCollection AddGeneratedLookup(IServiceCollection services)
        => GeneratedMediatorRegistration.AddGeneratedLookupMediator(services);

    /// <summary>
    /// The generated mediator of ADR-002 over the core in the library (<c>TypedDispatch</c>).
    /// </summary>
    public static IServiceCollection AddLibraryCore(IServiceCollection services)
        => LibraryCoreMediatorRegistration.AddLibraryCoreMediator(services);

    /// <summary>
    /// The same mediator with the cast of its runtime-type path written out instead of left to the library.
    /// </summary>
    public static IServiceCollection AddLibraryCoreInline(IServiceCollection services)
        => LibraryCoreMediatorRegistration.AddLibraryCoreInlineMediator(services);

    /// <summary>
    /// The same mediator with the cast written out and the conversion of the task left to one helper call.
    /// </summary>
    public static IServiceCollection AddLibraryCoreAs(IServiceCollection services)
        => LibraryCoreMediatorRegistration.AddLibraryCoreAsMediator(services);

    /// <summary>
    /// The source-generated competitor (martinothamar/Mediator), scoped, with its default sequential
    /// publisher. Its generator registers <c>PingHandler</c> and one <c>PingNotificationHandler</c> itself.
    /// </summary>
    public static IServiceCollection AddSourceGen(IServiceCollection services)
        => MediatorDependencyInjectionExtensions.AddMediator(
            services,
            static options => options.ServiceLifetime = ServiceLifetime.Scoped);
}

/// <summary>
/// A container and one long-lived scope in it. Steady-state rows dispatch inside that scope.
/// </summary>
internal sealed class ShapeHost : IDisposable
{
    public ShapeHost(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        configure(services);
        Provider = services.BuildServiceProvider();
        Scope = Provider.CreateScope();
    }

    public ServiceProvider Provider { get; }

    public IServiceScope Scope { get; }

    public IServiceProvider Services => Scope.ServiceProvider;

    public void Dispose()
    {
        Scope.Dispose();
        Provider.Dispose();
    }
}

/// <summary>
/// Benchmark categories. The Native AOT run selects <see cref="Aot"/>; the JIT run takes every row.
/// </summary>
internal static class Categories
{
    public const string Aot = "Aot";

    public const string JitOnly = "JitOnly";
}
