using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R2.Benchmarks;

/// <summary>
/// Send through <c>IMediator</c> on a mediator that knows 64 request types: what it costs to find the
/// request type, by position of the type and by form of the search.
/// </summary>
/// <remarks>
/// <para>Rows:</para>
/// <list type="bullet">
/// <item><c>Direct</c>: no mediator, the handler is already in hand. The baseline. Every handler is an
/// instance of one generic class, so the direct call costs the same at every position and the row
/// always calls the first one.</item>
/// <item><c>TypeTests</c>: the generated mediator, which tests the request types one after another.</item>
/// <item><c>FrozenLookup</c>: the mediator written by hand, which looks the request type up in a
/// frozen dictionary and switches on the index.</item>
/// </list>
/// <para>Handlers are scoped, and both mediators are resolved from a scope. Each row sends one request
/// type over and over.</para>
/// </remarks>
[MemoryDiagnoser]
public class Send_ManyTypes
{
    private static readonly CancellationToken CancellationToken = CancellationToken.None;

    private readonly Consumer _consumer = new();
    private readonly Request00 _directRequest = new();

    private ServiceProvider? _typeTestsProvider;
    private ServiceProvider? _frozenLookupProvider;
    private IServiceScope? _typeTestsScope;
    private IServiceScope? _frozenLookupScope;
    private IRequestHandler<Request00, int>? _handler;
    private IMediator? _typeTests;
    private IMediator? _frozenLookup;
    private IRequest<int>? _request;

    /// <summary>
    /// The position of the request type that the row sends, counted from 0, among the 64 types in the
    /// order of their names. The generated mediator has tested that many other types before it finds it.
    /// </summary>
    [Params(0, 7, 15, 31, 63)]
    public int Position { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _typeTestsProvider = Build(static services => TypeTestMediator.AddTo(services));
        _typeTestsScope = _typeTestsProvider.CreateScope();
        _typeTests = _typeTestsScope.ServiceProvider.GetRequiredService<IMediator>();
        _handler = _typeTestsScope.ServiceProvider.GetRequiredService<IRequestHandler<Request00, int>>();

        _frozenLookupProvider = Build(static services => FrozenLookupMediator.AddTo(services));
        _frozenLookupScope = _frozenLookupProvider.CreateScope();
        _frozenLookup = _frozenLookupScope.ServiceProvider.GetRequiredService<IMediator>();

        _request = RequestSlot.All[Position].CreateRequest();

        // The generated mediator tests request types in the order of their names. The request at
        // position N therefore has to be RequestNN, or Position would not be the number of tests before it.
        if (_request.GetType().Name != $"Request{Position:00}")
        {
            throw new InvalidOperationException($"The request at position {Position} is a {_request.GetType().Name}.");
        }

        // Off for a measurement run, so that nothing but the measured sends reaches the JIT's profile.
        if (Environment.GetEnvironmentVariable("R2_VERIFY") == "1")
        {
            Verify(nameof(TypeTests_Send), _typeTests);
            Verify(nameof(FrozenLookup_Send), _frozenLookup);
            Console.WriteLine($"// R2 self-check: both mediators sent each of the {RequestSlot.All.Length} request types to its own handler.");
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _typeTestsScope?.Dispose();
        _typeTestsProvider?.Dispose();
        _frozenLookupScope?.Dispose();
        _frozenLookupProvider?.Dispose();
    }

    [Benchmark(Baseline = true)]
    public async Task Direct_Send()
    {
        var response = await _handler!.Handle(_directRequest, CancellationToken).ConfigureAwait(false);
        _consumer.Consume(response);
    }

    [Benchmark]
    public async Task TypeTests_Send()
    {
        var response = await _typeTests!.Send(_request!, CancellationToken).ConfigureAwait(false);
        _consumer.Consume(response);
    }

    [Benchmark]
    public async Task FrozenLookup_Send()
    {
        var response = await _frozenLookup!.Send(_request!, CancellationToken).ConfigureAwait(false);
        _consumer.Consume(response);
    }

    private static ServiceProvider Build(Action<IServiceCollection> addMediator)
    {
        var services = new ServiceCollection();
        for (var position = 0; position < RequestSlot.All.Length; position++)
        {
            RequestSlot.All[position].AddHandler(services, position);
        }

        addMediator(services);
        return services.BuildServiceProvider();
    }

    // Each handler answers with the position of its request type, so a request that reached the
    // handler of another type, or none, is told apart from one that reached its own.
    private static void Verify(string row, IMediator mediator)
    {
        for (var position = 0; position < RequestSlot.All.Length; position++)
        {
            var request = RequestSlot.All[position].CreateRequest();
            var response = mediator.Send(request, CancellationToken).GetAwaiter().GetResult();
            if (response != position)
            {
                throw new InvalidOperationException(
                    $"{row}: the request at position {position} was answered by the handler at position {response}.");
            }
        }
    }
}
