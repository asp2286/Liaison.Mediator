using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

// Research question R2 (docs/performance.md): the form of the runtime-type path of a generated mediator
// that knows many request types. See README.md for the rows and the commands.
//
// The benchmark class carries no job attributes, so the runtimes come from the command line.
// Results go to their own folder, so the summary tool of the main benchmark project does not pick them up.
var config = DefaultConfig.Instance.WithArtifactsPath(Path.Combine("BenchmarkDotNet.Artifacts", "R2"));

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
