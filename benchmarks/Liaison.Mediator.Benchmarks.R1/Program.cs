using BenchmarkDotNet.Running;
using Liaison.Mediator.Benchmarks.R1;

// R1 spike (docs/performance.md): both candidate shapes of the source generator, prototyped by hand
// and measured against the library's container modes and the source-generated competitor.
//
//   --verify   run the prototype self-checks in this process and exit (0 = all passed)
//   otherwise  BenchmarkDotNet arguments. The benchmark classes carry no job attributes, so the
//              runtimes come from the command line, for example:
//                --filter "*" --runtimes net10.0 net11.0
//                --filter "*" --runtimes nativeaot10.0 --anyCategories Aot
//
// With R1_VERIFY=1 in the environment, every benchmark process runs the self-checks before it
// measures anything, which is how they run under Native AOT.

if (args.Length == 1 && args[0] == "--verify")
{
    return PrototypeChecks.Run(Console.Out);
}

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
return 0;
