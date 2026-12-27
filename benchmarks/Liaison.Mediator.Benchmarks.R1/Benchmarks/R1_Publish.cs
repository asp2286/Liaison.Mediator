using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.R1.LibraryCore;
using Liaison.Mediator.Benchmarks.R1.Messages;
using Liaison.Mediator.Benchmarks.R1.Prototypes;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.Benchmarks;

/// <summary>
/// Publish inside one long-lived scope: N scoped handlers, sequential publisher.
/// </summary>
public class R1_Publish : R1Benchmark
{
    private readonly PingNotification _notification = new(7);

    private ShapeHost? _plain;
    private ShapeHost? _container;
    private ShapeHost? _libraryTable;
    private ShapeHost? _typedTable;
    private ShapeHost? _generated;
    private ShapeHost? _libraryCore;
    private ShapeHost? _sourceGen;

    private Liaison.Mediator.INotificationHandler<PingNotification>[]? _handlers;
    private IServiceProvider? _services;
    private Liaison.Mediator.IMediator? _containerMediator;
    private Liaison.Mediator.IMediator? _libraryTableMediator;
    private Liaison.Mediator.IMediator? _typedTableMediator;
    private GeneratedMediator? _generatedMediator;
    private Liaison.Mediator.IMediator? _generatedInterface;
    private LibraryCoreMediator? _libraryCoreMediator;
    private Liaison.Mediator.IMediator? _libraryCoreInterface;
    private global::Mediator.Mediator? _sourceGenMediator;
    private global::Mediator.IMediator? _sourceGenInterface;

    [Params(1, 5)]
    public int HandlerCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        VerifyPrototypesIfRequested();

        _plain = new ShapeHost(services => Handlers(services));
        _services = _plain.Services;
        _handlers = _services.GetServices<Liaison.Mediator.INotificationHandler<PingNotification>>().ToArray();
        Expect(_handlers.Length == HandlerCount, nameof(Direct_Publish));

        if (Shapes.ContainerModeAvailable)
        {
            _container = new ShapeHost(services => Shapes.AddContainerMode(Handlers(services)));
            _containerMediator = _container.Services.GetRequiredService<Liaison.Mediator.IMediator>();
            _containerMediator.Publish(_notification).Wait();
        }

        _libraryTable = new ShapeHost(services => Shapes.AddLibraryTable(Handlers(services)));
        _libraryTableMediator = _libraryTable.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        _libraryTableMediator.Publish(_notification).Wait();

        _typedTable = new ShapeHost(services => Shapes.AddTypedTable(Handlers(services)));
        _typedTableMediator = _typedTable.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        _typedTableMediator.Publish(_notification).Wait();

        _generated = new ShapeHost(services => Shapes.AddGenerated(Handlers(services)));
        _generatedMediator = _generated.Services.GetRequiredService<GeneratedMediator>();
        _generatedInterface = _generated.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        _generatedMediator.Publish(_notification).Wait();
        _generatedInterface.Publish(_notification).Wait();

        _libraryCore = new ShapeHost(services => Shapes.AddLibraryCore(Handlers(services)));
        _libraryCoreMediator = _libraryCore.Services.GetRequiredService<LibraryCoreMediator>();
        _libraryCoreInterface = _libraryCore.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        _libraryCoreMediator.Publish(_notification).Wait();
        _libraryCoreInterface.Publish(_notification).Wait();

        _sourceGen = new ShapeHost(services =>
        {
            Shapes.AddSourceGen(services);

            // The generator registers one PingNotificationHandler itself.
            for (var i = 1; i < HandlerCount; i++)
            {
                services.AddScoped<global::Mediator.INotificationHandler<PingNotification>, PingNotificationHandler>();
            }
        });
        _sourceGenMediator = _sourceGen.Services.GetRequiredService<global::Mediator.Mediator>();
        _sourceGenInterface = _sourceGen.Services.GetRequiredService<global::Mediator.IMediator>();
        var sourceGenHandlers = _sourceGen.Services.GetServices<global::Mediator.INotificationHandler<PingNotification>>();
        Expect(sourceGenHandlers.Count() == HandlerCount, nameof(SourceGen_Publish));
        _sourceGenMediator.Publish(_notification).AsTask().Wait();
        _sourceGenInterface.Publish(_notification).AsTask().Wait();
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
    public async Task Direct_Publish()
    {
        var handlers = _handlers!;
        for (var i = 0; i < handlers.Length; i++)
        {
            await handlers[i].Handle(_notification, CancellationToken).ConfigureAwait(false);
        }
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Resolve_Publish()
    {
        var handlers = (Liaison.Mediator.INotificationHandler<PingNotification>[])_services!
            .GetServices<Liaison.Mediator.INotificationHandler<PingNotification>>();
        for (var i = 0; i < handlers.Length; i++)
        {
            await handlers[i].Handle(_notification, CancellationToken).ConfigureAwait(false);
        }
    }

    [Benchmark]
    [BenchmarkCategory(Categories.JitOnly)]
    public async Task Container_Publish()
    {
        await _containerMediator!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryTable_Publish()
    {
        await _libraryTableMediator!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task TypedTable_Publish()
    {
        await _typedTableMediator!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Generated_Publish()
    {
        await _generatedMediator!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Generated_Publish_Interface()
    {
        await _generatedInterface!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCore_Publish()
    {
        await _libraryCoreMediator!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCore_Publish_Interface()
    {
        await _libraryCoreInterface!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task SourceGen_Publish()
    {
        await _sourceGenMediator!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task SourceGen_Publish_Interface()
    {
        await _sourceGenInterface!.Publish(_notification, CancellationToken).ConfigureAwait(false);
    }

    private IServiceCollection Handlers(IServiceCollection services)
    {
        for (var i = 0; i < HandlerCount; i++)
        {
            services.AddScoped<Liaison.Mediator.INotificationHandler<PingNotification>, PingNotificationHandler>();
        }

        return services;
    }
}
