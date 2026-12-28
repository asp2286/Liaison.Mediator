using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.Infrastructure;
using Liaison.Mediator.Benchmarks.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.Benchmarks;

/// <summary>
/// Send through a mediator resolved from a DI scope: scoped handler and N scoped pass-through behaviors.
/// The direct baseline calls the handler alone, so the ratio is the full cost of mediator plus pipeline.
/// </summary>
/// <remarks>
/// A generated mediator has two rows: called through its <c>IMediator</c>, and (<c>Typed</c>) through
/// the overload of its own class for the request type. Compare interface with interface and typed with typed.
/// </remarks>
public class Send_DI_Pipeline : BenchmarkBase
{
    private Liaison.Mediator.IRequestHandler<Ping, Pong>? _handler;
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
    private readonly Ping _request = new(42);

    [Params(1, 2, 5, 10)]
    public int BehaviorCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var liaisonServices = new ServiceCollection();
        liaisonServices.AddScoped<Liaison.Mediator.IRequestHandler<Ping, Pong>, PingHandler>();
        for (var i = 0; i < BehaviorCount; i++)
        {
            liaisonServices.AddScoped<Liaison.Mediator.IPipelineBehavior<Ping, Pong>, PingPipeline>();
        }

        Registration.AddLiaison(liaisonServices);

        _liaisonProvider = liaisonServices.BuildServiceProvider();
        _liaisonScope = _liaisonProvider.CreateScope();
        _liaisonMediator = _liaisonScope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        _handler = _liaisonScope.ServiceProvider.GetRequiredService<Liaison.Mediator.IRequestHandler<Ping, Pong>>();

        var liaisonGenServices = new ServiceCollection();
        liaisonGenServices.AddScoped<Liaison.Mediator.IRequestHandler<Ping, Pong>, PingHandler>();
        for (var i = 0; i < BehaviorCount; i++)
        {
            liaisonGenServices.AddScoped<Liaison.Mediator.IPipelineBehavior<Ping, Pong>, PingPipeline>();
        }

        Registration.AddLiaisonGenerated(liaisonGenServices);

        _liaisonGenProvider = liaisonGenServices.BuildServiceProvider();
        _liaisonGenScope = _liaisonGenProvider.CreateScope();
        _liaisonGenMediator = _liaisonGenScope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        _liaisonGenTypedMediator = _liaisonGenScope.ServiceProvider.GetRequiredService<LiaisonGeneratedMediator>();

        var mediatRServices = new ServiceCollection();
        mediatRServices.AddScoped<MediatR.IRequestHandler<Ping, Pong>, PingHandler>();
        for (var i = 0; i < BehaviorCount; i++)
        {
            mediatRServices.AddScoped<MediatR.IPipelineBehavior<Ping, Pong>, PingPipeline>();
        }

        Registration.AddMediatR(mediatRServices);

        _mediatRProvider = mediatRServices.BuildServiceProvider();
        _mediatRScope = _mediatRProvider.CreateScope();
        _mediatRMediator = _mediatRScope.ServiceProvider.GetRequiredService<MediatR.IMediator>();

        var sourceGenServices = new ServiceCollection();
        for (var i = 0; i < BehaviorCount; i++)
        {
            sourceGenServices.AddScoped<global::Mediator.IPipelineBehavior<Ping, Pong>, PingPipeline>();
        }

        Registration.AddSourceGen(sourceGenServices);

        _sourceGenProvider = sourceGenServices.BuildServiceProvider();
        _sourceGenScope = _sourceGenProvider.CreateScope();
        _sourceGenMediator = _sourceGenScope.ServiceProvider.GetRequiredService<global::Mediator.IMediator>();
        _sourceGenTypedMediator = _sourceGenScope.ServiceProvider.GetRequiredService<global::Mediator.Mediator>();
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

    [Benchmark(Baseline = true)]
    public async Task Direct_Send()
    {
        var response = await _handler!.Handle(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task Liaison_Send()
    {
        var response = await _liaisonMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task LiaisonGen_Send()
    {
        var response = await _liaisonGenMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task LiaisonGenTyped_Send()
    {
        var response = await _liaisonGenTypedMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task MediatR_Send()
    {
        var response = await _mediatRMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task SourceGen_Send()
    {
        var response = await _sourceGenMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    public async Task SourceGenTyped_Send()
    {
        var response = await _sourceGenTypedMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }
}
