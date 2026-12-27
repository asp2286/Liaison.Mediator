using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using Liaison.Mediator.Benchmarks.R1.Messages;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1.Benchmarks;

/// <summary>
/// Shared by the R1 benchmark classes. No job attributes: the runtimes come from the command line.
/// </summary>
/// <remarks>
/// <para>Row names say how the call reaches the handler:</para>
/// <list type="bullet">
/// <item><c>Direct</c>: no mediator, the handler is already in hand. The baseline.</item>
/// <item><c>Resolve</c>: no mediator, the handler is resolved from the scope on every call. No mode may keep
/// a scoped or transient handler instance, so this is the floor for all of them.</item>
/// <item><c>Container</c>: the library today, <c>AddMediator()</c>. JIT only.</item>
/// <item><c>LibraryTable</c>: the library's table mode as it is in <c>main</c>.</item>
/// <item><c>TypedTable</c>: prototype of the table shape with typed entries.</item>
/// <item><c>Generated</c>: prototype of the generated mediator, called through its typed overload.</item>
/// <item><c>Generated…Interface</c>: the same mediator called through <c>IMediator</c>.</item>
/// <item><c>LibraryCore</c>: the generated mediator of ADR-002 over the core in the library, called through
/// its typed overload. Against <c>Generated</c> it shows what the assembly boundary and the catch at the
/// entry of Send cost.</item>
/// <item><c>LibraryCore…Interface</c>: the same mediator called through <c>IMediator</c>.</item>
/// <item><c>LibraryCoreInline…Interface</c>: the same call with the cast of the runtime-type path written
/// out in the mediator instead of left to the library's <c>SendAs</c>.</item>
/// <item><c>LibraryCoreAs…Interface</c>: the same call with the cast written out and the conversion of the
/// task left to one helper call.</item>
/// <item><c>SourceGen</c>: martinothamar/Mediator, through its typed overload or (<c>Interface</c>) its
/// <c>IMediator</c>.</item>
/// </list>
/// </remarks>
[MemoryDiagnoser]
public abstract class R1Benchmark
{
    protected static readonly CancellationToken CancellationToken = CancellationToken.None;

    protected readonly Consumer Consumer = new();

    /// <summary>
    /// With R1_VERIFY=1 the benchmark process proves the prototypes before it measures them.
    /// It is off for measurement runs so the checks' other handler types do not reach the profile.
    /// </summary>
    protected static void VerifyPrototypesIfRequested()
    {
        if (Environment.GetEnvironmentVariable("R1_VERIFY") == "1")
        {
            Console.WriteLine("// R1 self-checks: " + PrototypeChecks.RunOrThrow());
        }
    }

    protected static void AddPingHandler(IServiceCollection services)
        => services.AddScoped<Liaison.Mediator.IRequestHandler<Ping, Pong>, PingHandler>();

    protected static void Expect(bool condition, string row)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"{row} did not produce the expected result.");
        }
    }
}
