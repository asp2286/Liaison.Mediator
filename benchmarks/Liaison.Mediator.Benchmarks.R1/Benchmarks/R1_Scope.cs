using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.R1.LibraryCore;
using Liaison.Mediator.Benchmarks.R1.Messages;
using Liaison.Mediator.Benchmarks.R1.Prototypes;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.Benchmarks;

/// <summary>
/// The shape of a web request: create a DI scope, resolve the mediator, send once, dispose the scope.
/// Everything is scoped. The baseline resolves the handler from a new scope and calls it.
/// </summary>
public class R1_Scope : R1Benchmark
{
    private readonly Ping _request = new(42);

    private ServiceProvider? _plain;
    private ServiceProvider? _container;
    private ServiceProvider? _libraryTable;
    private ServiceProvider? _typedTable;
    private ServiceProvider? _generated;
    private ServiceProvider? _libraryCore;
    private ServiceProvider? _sourceGen;

    [GlobalSetup]
    public void Setup()
    {
        VerifyPrototypesIfRequested();

        _plain = Build(AddPingHandler);
        if (Shapes.ContainerModeAvailable)
        {
            _container = Build(static services => Shapes.AddContainerMode(Handlers(services)));
        }

        _libraryTable = Build(static services => Shapes.AddLibraryTable(Handlers(services)));
        _typedTable = Build(static services => Shapes.AddTypedTable(Handlers(services)));
        _generated = Build(static services => Shapes.AddGenerated(Handlers(services)));
        _libraryCore = Build(static services => Shapes.AddLibraryCore(Handlers(services)));
        _sourceGen = Build(static services => Shapes.AddSourceGen(services));
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _plain?.Dispose();
        _container?.Dispose();
        _libraryTable?.Dispose();
        _typedTable?.Dispose();
        _generated?.Dispose();
        _libraryCore?.Dispose();
        _sourceGen?.Dispose();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Direct_ScopeSend()
    {
        using var scope = _plain!.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IRequestHandler<Ping, Pong>>();
        var response = await handler.Handle(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.JitOnly)]
    public async Task Container_ScopeSend()
    {
        using var scope = _container!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryTable_ScopeSend()
    {
        using var scope = _libraryTable!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task TypedTable_ScopeSend()
    {
        using var scope = _typedTable!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Generated_ScopeSend()
    {
        using var scope = _generated!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<GeneratedMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Generated_ScopeSend_Interface()
    {
        using var scope = _generated!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCore_ScopeSend()
    {
        using var scope = _libraryCore!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<LibraryCoreMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCore_ScopeSend_Interface()
    {
        using var scope = _libraryCore!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Liaison.Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task SourceGen_ScopeSend()
    {
        using var scope = _sourceGen!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<global::Mediator.Mediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task SourceGen_ScopeSend_Interface()
    {
        using var scope = _sourceGen!.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<global::Mediator.IMediator>();
        var response = await mediator.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    private static ServiceProvider Build(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        configure(services);
        return services.BuildServiceProvider();
    }

    private static IServiceCollection Handlers(IServiceCollection services)
    {
        AddPingHandler(services);
        return services;
    }
}
