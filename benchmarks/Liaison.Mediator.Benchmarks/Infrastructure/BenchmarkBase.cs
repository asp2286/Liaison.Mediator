using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;

namespace Liaison.Mediator.Benchmarks.Infrastructure;

// One job per supported modern TFM of the library.
[MemoryDiagnoser]
[SimpleJob(RuntimeMoniker.Net10_0)]
[SimpleJob(RuntimeMoniker.Net11_0)]
public abstract class BenchmarkBase
{
    protected readonly Consumer Consumer = new();
    protected static readonly CancellationToken CancellationToken = CancellationToken.None;
}
