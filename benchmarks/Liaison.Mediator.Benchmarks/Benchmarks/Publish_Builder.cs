using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.Infrastructure;
using Liaison.Mediator.Benchmarks.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.Benchmarks;

/// <summary>
/// Builder mode (no DI) against the closest equivalent MediatR has: a mediator and handlers
/// held as singletons in a container, sequential publisher on both sides.
/// Not like for like; never report it next to the DI scenarios.
/// </summary>
public class Publish_Builder : BenchmarkBase
{
    private PingNotificationHandler[] _handlers = [];
    private Liaison.Mediator.IMediator? _liaisonMediator;
    private MediatR.IMediator? _mediatRMediator;
    private ServiceProvider? _mediatRProvider;
    private readonly PingNotification _notification = new(7);

    [Params(1, 2, 5, 10)]
    public int HandlerCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _handlers = new PingNotificationHandler[HandlerCount];
        var liaisonBuilder = new Liaison.Mediator.MediatorBuilder();
        var services = new ServiceCollection();
        for (var i = 0; i < HandlerCount; i++)
        {
            _handlers[i] = new PingNotificationHandler();
            liaisonBuilder.RegisterNotificationHandler<PingNotification>(_handlers[i]);
            services.AddSingleton<MediatR.INotificationHandler<PingNotification>>(_handlers[i]);
        }

        _liaisonMediator = liaisonBuilder.Build();

        services.AddSingleton<MediatR.INotificationPublisher, MediatR.NotificationPublishers.ForeachAwaitPublisher>();
        services.AddSingleton<MediatR.IMediator>(static provider =>
            new MediatR.Mediator(provider, provider.GetRequiredService<MediatR.INotificationPublisher>()));

        _mediatRProvider = services.BuildServiceProvider();
        _mediatRMediator = _mediatRProvider.GetRequiredService<MediatR.IMediator>();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _mediatRProvider?.Dispose();
    }

    [Benchmark(Baseline = true)]
    public async Task Direct_Publish()
    {
        var handlers = _handlers;
        for (var i = 0; i < handlers.Length; i++)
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
    public Task MediatR_Publish()
    {
        return _mediatRMediator!.Publish(_notification, CancellationToken);
    }
}
