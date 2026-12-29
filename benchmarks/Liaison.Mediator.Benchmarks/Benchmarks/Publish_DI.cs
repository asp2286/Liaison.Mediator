using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.Infrastructure;
using Liaison.Mediator.Benchmarks.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.Benchmarks;

/// <summary>
/// Publish through a mediator resolved from a DI scope: N scoped handlers, sequential publisher. Like for like.
/// </summary>
/// <remarks>
/// <para>
/// A generated mediator has two rows: called through its <c>IMediator</c>, and (<c>Typed</c>) through
/// the overload of its own class for the notification type. Compare interface with interface and typed
/// with typed.
/// </para>
/// <para>
/// Every mediator row returns what <c>Publish</c> returned, a <c>Task</c> or the <c>ValueTask</c> of the
/// source-generated competitor, and BenchmarkDotNet awaits it. None awaits the call in an <c>async</c>
/// method of its own: on some rows only, that is work which the other rows do not carry.
/// </para>
/// </remarks>
public class Publish_DI : BenchmarkBase
{
    private Liaison.Mediator.INotificationHandler<PingNotification>[]? _handlers;
    private Liaison.Mediator.IMediator? _liaisonMediator;
    private Liaison.Mediator.IMediator? _liaisonGenMediator;
    private LiaisonGeneratedMediator? _liaisonGenTypedMediator;
    private MediatR.IMediator? _mediatRMediator;
    private global::Mediator.IMediator? _sourceGenMediator;
    private global::Mediator.Mediator? _sourceGenTypedMediator;
    private ServiceProvider? _liaisonProvider;
    private ServiceProvider? _liaisonGenProvider;
    private ServiceProvider? _mediatRProvider;
    private ServiceProvider? _sourceGenProvider;
    private IServiceScope? _liaisonScope;
    private IServiceScope? _liaisonGenScope;
    private IServiceScope? _mediatRScope;
    private IServiceScope? _sourceGenScope;

    private readonly PingNotification _notification = new(7);

    [Params(1, 2, 5, 10)]
    public int HandlerCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var liaisonServices = new ServiceCollection();
        for (var i = 0; i < HandlerCount; i++)
        {
            liaisonServices.AddScoped<Liaison.Mediator.INotificationHandler<PingNotification>, PingNotificationHandler>();
        }

        Registration.AddLiaison(liaisonServices);

        _liaisonProvider = liaisonServices.BuildServiceProvider();
        _liaisonScope = _liaisonProvider.CreateScope();
        _liaisonMediator = _liaisonScope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        _handlers = _liaisonScope.ServiceProvider
            .GetServices<Liaison.Mediator.INotificationHandler<PingNotification>>()
            .ToArray();

        var liaisonGenServices = new ServiceCollection();
        for (var i = 0; i < HandlerCount; i++)
        {
            liaisonGenServices.AddScoped<Liaison.Mediator.INotificationHandler<PingNotification>, PingNotificationHandler>();
        }

        Registration.AddLiaisonGenerated(liaisonGenServices);

        _liaisonGenProvider = liaisonGenServices.BuildServiceProvider();
        _liaisonGenScope = _liaisonGenProvider.CreateScope();
        _liaisonGenMediator = _liaisonGenScope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        _liaisonGenTypedMediator = _liaisonGenScope.ServiceProvider.GetRequiredService<LiaisonGeneratedMediator>();

        _ = _liaisonGenScope.ServiceProvider.GetServices<Liaison.Mediator.INotificationHandler<PingNotification>>();

        var mediatRServices = new ServiceCollection();
        for (var i = 0; i < HandlerCount; i++)
        {
            mediatRServices.AddScoped<MediatR.INotificationHandler<PingNotification>, PingNotificationHandler>();
        }

        Registration.AddMediatR(mediatRServices);

        _mediatRProvider = mediatRServices.BuildServiceProvider();
        _mediatRScope = _mediatRProvider.CreateScope();
        _mediatRMediator = _mediatRScope.ServiceProvider.GetRequiredService<MediatR.IMediator>();

        _ = _mediatRScope.ServiceProvider.GetServices<MediatR.INotificationHandler<PingNotification>>();

        var sourceGenServices = new ServiceCollection();
        Registration.AddSourceGen(sourceGenServices);

        // The generator registers one PingNotificationHandler itself.
        for (var i = 1; i < HandlerCount; i++)
        {
            sourceGenServices.AddScoped<global::Mediator.INotificationHandler<PingNotification>, PingNotificationHandler>();
        }

        _sourceGenProvider = sourceGenServices.BuildServiceProvider();
        _sourceGenScope = _sourceGenProvider.CreateScope();
        _sourceGenMediator = _sourceGenScope.ServiceProvider.GetRequiredService<global::Mediator.IMediator>();
        _sourceGenTypedMediator = _sourceGenScope.ServiceProvider.GetRequiredService<global::Mediator.Mediator>();

        _ = _sourceGenScope.ServiceProvider.GetServices<global::Mediator.INotificationHandler<PingNotification>>();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _liaisonScope?.Dispose();
        _liaisonProvider?.Dispose();
        _liaisonGenScope?.Dispose();
        _liaisonGenProvider?.Dispose();
        _mediatRScope?.Dispose();
        _mediatRProvider?.Dispose();
        _sourceGenScope?.Dispose();
        _sourceGenProvider?.Dispose();
    }

    // The least that a sequential publish does: the handlers are called in order, and each task is looked
    // at before the next call. While they complete synchronously no async method runs here, as none
    // does in the benchmark method of a mediator row.
    [Benchmark(Baseline = true)]
    public Task Direct_Publish()
    {
        var handlers = _handlers!;
        for (var i = 0; i < handlers.Length; i++)
        {
            var task = handlers[i].Handle(_notification, CancellationToken);
            if (!task.IsCompletedSuccessfully)
            {
                return AwaitRemaining(task, handlers, i + 1);
            }
        }

        return Task.CompletedTask;
    }

    // Not reached in this harness, whose handlers complete synchronously. It keeps the baseline a
    // sequential publish for any handler, which is what every mediator row is.
    private async Task AwaitRemaining(
        Task pending,
        Liaison.Mediator.INotificationHandler<PingNotification>[] handlers,
        int next)
    {
        await pending.ConfigureAwait(false);

        for (var i = next; i < handlers.Length; i++)
        {
            await handlers[i].Handle(_notification, CancellationToken).ConfigureAwait(false);
        }
    }

    [Benchmark]
    public Task Liaison_Publish()
    {
        return _liaisonMediator!.Publish(_notification, CancellationToken);
    }

    [Benchmark]
    public Task LiaisonGen_Publish()
    {
        return _liaisonGenMediator!.Publish(_notification, CancellationToken);
    }

    [Benchmark]
    public Task LiaisonGenTyped_Publish()
    {
        return _liaisonGenTypedMediator!.Publish(_notification, CancellationToken);
    }

    [Benchmark]
    public Task MediatR_Publish()
    {
        return _mediatRMediator!.Publish(_notification, CancellationToken);
    }

    [Benchmark]
    public ValueTask SourceGen_Publish()
    {
        return _sourceGenMediator!.Publish(_notification, CancellationToken);
    }

    [Benchmark]
    public ValueTask SourceGenTyped_Publish()
    {
        return _sourceGenTypedMediator!.Publish(_notification, CancellationToken);
    }
}
