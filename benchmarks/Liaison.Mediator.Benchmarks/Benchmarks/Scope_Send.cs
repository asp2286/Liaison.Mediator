using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.Infrastructure;
using Liaison.Mediator.Benchmarks.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.Benchmarks;

/// <summary>
/// The shape of a web request: create a DI scope, resolve the mediator, send once, dispose the scope.
/// Everything is scoped. The direct baseline resolves the handler from a new scope and calls it.
/// </summary>
public class Scope_Send : BenchmarkBase
{
    private ServiceProvider? _liaisonProvider;
    private ServiceProvider? _mediatRProvider;
    private ServiceProvider? _sourceGenProvider;
    private readonly Ping _request = new(42);

    [GlobalSetup]
    public void Setup()
    {
        var liaisonServices = new ServiceCollection();
        liaisonServices.AddScoped<Liaison.Mediator.IRequestHandler<Ping, Pong>, PingHandler>();
        Registration.AddLiaison(liaisonServices);
        _liaisonProvider = liaisonServices.BuildServiceProvider();

        var mediatRServices = new ServiceCollection();
        mediatRServices.AddScoped<MediatR.IRequestHandler<Ping, Pong>, PingHandler>();
        Registration.AddMediatR(mediatRServices);
        _mediatRProvider = mediatRServices.BuildServiceProvider();

        var sourceGenServices = new ServiceCollection();
        Registration.AddSourceGen(sourceGenServices);
        _sourceGenProvider = sourceGenServices.BuildServiceProvider();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _liaisonProvider?.Dispose();
        _mediatRProvider?.Dispose();
        _sourceGenProvider?.Dispose();
    }

    [Benchmark(Baseline = true)]
    public async Task Direct_ScopeSend()
    {
        using var scope = _liaisonProvider!.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IRequestHandler<Ping, Pong>>();
        var response = await handler.Handle(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task Liaison_ScopeSend()
    {
        using var scope = _liaisonProvider!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task MediatR_ScopeSend()
    {
        using var scope = _mediatRProvider!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<MediatR.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task SourceGen_ScopeSend()
    {
        using var scope = _sourceGenProvider!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<global::Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }
}
