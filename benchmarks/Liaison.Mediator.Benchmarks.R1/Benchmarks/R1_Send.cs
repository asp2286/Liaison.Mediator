using BenchmarkDotNet.Attributes;
using Liaison.Mediator.Benchmarks.R1.LibraryCore;
using Liaison.Mediator.Benchmarks.R1.Messages;
using Liaison.Mediator.Benchmarks.R1.Prototypes;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.Benchmarks;

/// <summary>
/// Send inside one long-lived scope: scoped handler, no behaviors.
/// </summary>
public class R1_Send : R1Benchmark
{
    private readonly Ping _request = new(42);

    private ShapeHost? _plain;
    private ShapeHost? _container;
    private ShapeHost? _libraryTable;
    private ShapeHost? _typedTable;
    private ShapeHost? _generated;
    private ShapeHost? _generatedLookup;
    private ShapeHost? _libraryCore;
    private ShapeHost? _libraryCoreInline;
    private ShapeHost? _libraryCoreAs;
    private ShapeHost? _sourceGen;

    private Liaison.Mediator.IRequestHandler<Ping, Pong>? _handler;
    private IServiceProvider? _services;
    private Liaison.Mediator.IMediator? _containerMediator;
    private Liaison.Mediator.IMediator? _libraryTableMediator;
    private Liaison.Mediator.IMediator? _typedTableMediator;
    private GeneratedMediator? _generatedMediator;
    private Liaison.Mediator.IMediator? _generatedInterface;
    private Liaison.Mediator.IMediator? _generatedLookupInterface;
    private LibraryCoreMediator? _libraryCoreMediator;
    private Liaison.Mediator.IMediator? _libraryCoreInterface;
    private Liaison.Mediator.IMediator? _libraryCoreInlineInterface;
    private Liaison.Mediator.IMediator? _libraryCoreAsInterface;
    private global::Mediator.Mediator? _sourceGenMediator;
    private global::Mediator.IMediator? _sourceGenInterface;

    [GlobalSetup]
    public void Setup()
    {
        VerifyPrototypesIfRequested();

        _plain = new ShapeHost(AddPingHandler);
        _services = _plain.Services;
        _handler = _services.GetRequiredService<Liaison.Mediator.IRequestHandler<Ping, Pong>>();

        if (Shapes.ContainerModeAvailable)
        {
            _container = new ShapeHost(static services => Shapes.AddContainerMode(Handlers(services)));
            _containerMediator = _container.Services.GetRequiredService<Liaison.Mediator.IMediator>();
            Expect(_containerMediator.Send(_request).Result == new Pong(43), nameof(Container_Send));
        }

        _libraryTable = new ShapeHost(static services => Shapes.AddLibraryTable(Handlers(services)));
        _libraryTableMediator = _libraryTable.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        Expect(_libraryTableMediator.Send(_request).Result == new Pong(43), nameof(LibraryTable_Send));

        _typedTable = new ShapeHost(static services => Shapes.AddTypedTable(Handlers(services)));
        _typedTableMediator = _typedTable.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        Expect(_typedTableMediator.Send(_request).Result == new Pong(43), nameof(TypedTable_Send));

        _generated = new ShapeHost(static services => Shapes.AddGenerated(Handlers(services)));
        _generatedMediator = _generated.Services.GetRequiredService<GeneratedMediator>();
        _generatedInterface = _generated.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        Expect(_generatedMediator.Send(_request).Result == new Pong(43), nameof(Generated_Send));
        Expect(_generatedInterface.Send(_request).Result == new Pong(43), nameof(Generated_Send_Interface));

        _generatedLookup = new ShapeHost(static services => Shapes.AddGeneratedLookup(Handlers(services)));
        _generatedLookupInterface = _generatedLookup.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        Expect(_generatedLookupInterface.Send(_request).Result == new Pong(43), nameof(GeneratedLookup_Send_Interface));

        _libraryCore = new ShapeHost(static services => Shapes.AddLibraryCore(Handlers(services)));
        _libraryCoreMediator = _libraryCore.Services.GetRequiredService<LibraryCoreMediator>();
        _libraryCoreInterface = _libraryCore.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        Expect(_libraryCoreMediator.Send(_request).Result == new Pong(43), nameof(LibraryCore_Send));
        Expect(_libraryCoreInterface.Send(_request).Result == new Pong(43), nameof(LibraryCore_Send_Interface));

        _libraryCoreInline = new ShapeHost(static services => Shapes.AddLibraryCoreInline(Handlers(services)));
        _libraryCoreInlineInterface = _libraryCoreInline.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        Expect(_libraryCoreInlineInterface.Send(_request).Result == new Pong(43), nameof(LibraryCoreInline_Send_Interface));

        _libraryCoreAs = new ShapeHost(static services => Shapes.AddLibraryCoreAs(Handlers(services)));
        _libraryCoreAsInterface = _libraryCoreAs.Services.GetRequiredService<Liaison.Mediator.IMediator>();
        Expect(_libraryCoreAsInterface.Send(_request).Result == new Pong(43), nameof(LibraryCoreAs_Send_Interface));

        _sourceGen = new ShapeHost(static services => Shapes.AddSourceGen(services));
        _sourceGenMediator = _sourceGen.Services.GetRequiredService<global::Mediator.Mediator>();
        _sourceGenInterface = _sourceGen.Services.GetRequiredService<global::Mediator.IMediator>();
        Expect(_sourceGenMediator.Send(_request).AsTask().Result == new Pong(43), nameof(SourceGen_Send));
        Expect(_sourceGenInterface.Send(_request).AsTask().Result == new Pong(43), nameof(SourceGen_Send_Interface));
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _plain?.Dispose();
        _container?.Dispose();
        _libraryTable?.Dispose();
        _typedTable?.Dispose();
        _generated?.Dispose();
        _generatedLookup?.Dispose();
        _libraryCore?.Dispose();
        _libraryCoreInline?.Dispose();
        _libraryCoreAs?.Dispose();
        _sourceGen?.Dispose();
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Direct_Send()
    {
        var response = await _handler!.Handle(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Resolve_Send()
    {
        var handler = _services!.GetRequiredService<Liaison.Mediator.IRequestHandler<Ping, Pong>>();
        var response = await handler.Handle(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.JitOnly)]
    public async Task Container_Send()
    {
        var response = await _containerMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryTable_Send()
    {
        var response = await _libraryTableMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task TypedTable_Send()
    {
        var response = await _typedTableMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Generated_Send()
    {
        var response = await _generatedMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task Generated_Send_Interface()
    {
        var response = await _generatedInterface!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task GeneratedLookup_Send_Interface()
    {
        var response = await _generatedLookupInterface!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCore_Send()
    {
        var response = await _libraryCoreMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCore_Send_Interface()
    {
        var response = await _libraryCoreInterface!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCoreInline_Send_Interface()
    {
        var response = await _libraryCoreInlineInterface!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task LibraryCoreAs_Send_Interface()
    {
        var response = await _libraryCoreAsInterface!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task SourceGen_Send()
    {
        var response = await _sourceGenMediator!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    [Benchmark]
    [BenchmarkCategory(Categories.Aot)]
    public async Task SourceGen_Send_Interface()
    {
        var response = await _sourceGenInterface!.Send(_request, CancellationToken).ConfigureAwait(false);
        Consumer.Consume(response);
    }

    private static IServiceCollection Handlers(IServiceCollection services)
    {
        AddPingHandler(services);
        return services;
    }
}
