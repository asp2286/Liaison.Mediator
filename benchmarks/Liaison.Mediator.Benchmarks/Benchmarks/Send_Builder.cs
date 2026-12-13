using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.Infrastructure;
using Liaison.Mediator.Benchmarks.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.Benchmarks;

/// <summary>
/// Builder mode (no DI) against the closest equivalent MediatR has: a mediator and a handler
/// held as singletons in a container. Not like for like; never report it next to the DI scenarios.
/// </summary>
public class Send_Builder : BenchmarkBase
{
    private readonly PingHandler _handler = new();
    private Liaison.Mediator.IMediator? _liaisonMediator;
    private MediatR.IMediator? _mediatRMediator;
    private ServiceProvider? _mediatRProvider;
    private readonly Ping _request = new(42);

    [GlobalSetup]
    public void Setup()
    {
        var liaisonBuilder = new Liaison.Mediator.MediatorBuilder()
            .RegisterRequestHandler<Ping, Pong>(_handler);
        _liaisonMediator = liaisonBuilder.Build();

        var services = new ServiceCollection();
        services.AddSingleton<MediatR.IRequestHandler<Ping, Pong>>(_handler);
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
    public async Task Direct_Send()
    {
        var response = await _handler.Handle(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task Liaison_Send()
    {
        var response = await _liaisonMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task MediatR_Send()
    {
        var response = await _mediatRMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }
}
