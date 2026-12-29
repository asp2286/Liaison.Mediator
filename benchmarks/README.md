# Benchmarks

The benchmark suite lives in `benchmarks/Liaison.Mediator.Benchmarks` and uses BenchmarkDotNet. Commit only `benchmarks/results/**` and the root `README.md` (not `BenchmarkDotNet.Artifacts`).

## Run benchmarks

From the repository root:

```bash
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks --framework net10.0 -- --filter "*"
```

One run measures both supported runtimes (`net10.0` and `net11.0`); the .NET 10 and .NET 11 SDKs/runtimes must be installed. BenchmarkDotNet writes results to `BenchmarkDotNet.Artifacts/results` by default.

## What is measured

Every benchmark class has a `Direct_*` baseline: the handler called with no mediator. The `Ratio` column is relative to it.

| Method prefix | Subject | Version |
| --- | --- | --- |
| `Direct_` | Handler called directly | n/a |
| `Liaison_` | Liaison.Mediator: container mode (`AddMediator()`), or builder mode in the builder classes | project reference |
| `LiaisonGen_` | Liaison.Mediator: generated mediator, called through `IMediator` | project reference |
| `LiaisonGenTyped_` | The same mediator, called through the overload of its own class for the message type | project reference |
| `MediatR_` | MediatR | 12.5.0 (Apache-2.0) |
| `SourceGen_` | martinothamar/Mediator (source-generated), called through its `IMediator` | 3.0.2 (MIT) |
| `SourceGenTyped_` | The same mediator, called through the overload of its own class for the message type | 3.0.2 (MIT) |

The four DI classes have all seven rows; the builder classes have the first, the second and `MediatR_`. A generated mediator can be called in two ways, and the rows keep them apart. Compare `LiaisonGenTyped_` with `SourceGenTyped_`, and `LiaisonGen_` with `SourceGen_` and with the two mediators that are only ever called through their interface, `Liaison_` and `MediatR_`. Both generated mediators know the message types of this project: one request type and one notification type.

| Class | Scenario | Like for like |
| --- | --- | --- |
| `Send_DI` | Send, scoped handler, no behaviors | Yes: all mediators resolved from a DI scope |
| `Send_DI_Pipeline` | Send with 1, 2, 5, 10 scoped behaviors | Yes |
| `Publish_DI` | Publish to 1, 2, 5, 10 scoped handlers, sequential publisher | Yes |
| `Scope_Send` | New DI scope, resolve the mediator, send once, dispose | Yes |
| `Send_Builder`, `Publish_Builder` | Liaison builder mode (no DI) against MediatR with singletons in a container | No: closest equivalent only |

Within a class, every row has the same shape, the baseline included. In the Send classes and `Scope_Send`, a row is an `async` method that awaits the call and consumes the response. In the Publish classes, a row returns what `Publish` returned, a `Task` or the `ValueTask` of the source-generated competitor, and BenchmarkDotNet awaits it. Their `Direct_Publish` baseline is a sequential publish with nothing around it: it calls the handlers in order, looks at each task before the next call, and returns a completed task. It turns to an `async` method only from a handler that did not complete synchronously, and the handlers of this harness always do.

So the two kinds of class give two kinds of ratio. In a Send class the `async` method of the row is in the baseline as well as in the mediator's row, which brings the ratio closer to 1. In a Publish class neither has one. Compare ratios within one kind of class only.

The builder classes were named `Send_SingleHandler` and `Publish_MultiHandler` in result files produced before the rename. The README updater puts both names in a separate "Builder mode" section.

The source-generated competitor runs with `ServiceLifetime.Scoped`, matched to the other DI benchmarks. Its recommended configuration (Singleton) is not measured yet.

The benchmark project uses a BenchmarkDotNet preview (0.16.0-preview.2), the first version that can target .NET 11.

## Check that every row runs, without measuring

```bash
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks --framework net10.0 -- --filter "*" \
  --strategy ColdStart --launchCount 1 --iterationCount 1 --invocationCount 1 --unrollFactor 1
```

These options turn both jobs into one cold invocation per case. The times of such a pass mean nothing. Do not use `--job Dry` for this: the benchmark classes declare their jobs, so it adds a third job, and the two declared ones still measure in full. BenchmarkDotNet exits with code 0 even when a case fails, so the exit code is not the result: the pass is good when the output has no `Benchmarks with issues` section.

## Research projects

`benchmarks/Liaison.Mediator.Benchmarks.R2` is a BenchmarkDotNet project of its own for research question R2 in `docs/performance.md`: a generated mediator that knows 64 request types. It has its own README, commands and results folder. Its numbers do not go into the summaries or into the root `README.md`.

## Generate summaries

Run the summary generator (example: Windows/Ryzen baseline):

```bash
dotnet run --project benchmarks/tools/Benchmarks.SummaryGen -- \
  --resultsDir "BenchmarkDotNet.Artifacts/results" \
  --outDir "benchmarks/results/ryzen-win11" \
  --machine "Ryzen 9 7940HS" \
  --os "Windows 11 Pro" \
  --arch "x64" \
  --runtime "net10.0"
```

`--runtime` selects which runtime's rows go into the summary (`net10.0` or `net11.0`); a summary file holds one runtime. The summary records every row of a scenario: the direct-call baseline, Liaison in container or builder mode, Liaison's generated mediator, MediatR and the source-generated competitor. Its speedup and allocation reduction compare the `Liaison_` row with the `MediatR_` row.

A summary holds one run: the latest. BenchmarkDotNet leaves a log next to the results folder for every run, named after the local time at which the run started (`BenchmarkRun-yyyyMMdd-HHmmss.log`, or the class name in place of `BenchmarkRun` for a run of one class). The tool reads the start of the latest run from the name of the log that was written last, takes the reports written since then, and prints the log, the reports it took and the reports it left out, with times in the time zone of the machine:

```text
Latest run: BenchmarkRun-20260310-140000.log, started 2026-03-10 14:00:00 +00:00.
Reports of this run: 6
  2026-03-10 14:21:00 +00:00  Liaison.Mediator.Benchmarks.Benchmarks.Publish_Builder-report.csv
  ...
Reports left out, written before the run started: 0
Summary written to 'benchmarks/results/ryzen-win11'.
```

- A full run has six reports. A run of one class, made after a full run, gives a summary of that class alone: the other five reports are listed as left out.
- The check pass above is a run too. Give it a folder of its own with `--artifacts <path>`; otherwise it replaces the reports of the measured run, and the summary is taken from it.
- Generate the summary on the machine that ran the benchmarks, without changing its time zone in between: the time in the name of the log has no zone.
- The tool refuses to write a summary when it finds no log next to the results folder, when the latest run wrote no report, or when the name of the log puts the start of the run after the log was last written.

This writes:

- `benchmarks/results/<machine>/latest.summary.json`
- `benchmarks/results/<machine>/latest.summary.md`

## Update root README.md

The root `README.md` benchmarks block is auto-generated from the committed JSON summaries.

```bash
dotnet run --project benchmarks/tools/Benchmarks.ReadmeUpdater -- \
  --readme "README.md" \
  --ryzen "benchmarks/results/ryzen-win11/latest.summary.json" \
  --apple "benchmarks/results/apple-m3-macos/latest.summary.json" \
  --rpi "benchmarks/results/rpi5-linux/latest.summary.json"
```

Each machine is rendered from its own summary alone, under a line that names the machine, its runtime and the date of its run. The summaries of two machines can come from different runs, so no table mixes them. The first machine (`--ryzen`) is unfolded and the others are folded under their lines. If `--apple` or `--rpi` points to a missing file, that machine is left out.

A machine has a pair of tables, mean time in nanoseconds and allocated bytes, for each way of calling a mediator: the calls through an `IMediator` interface (Liaison, MediatR, Liaison's generated mediator, martinothamar/Mediator), and the typed calls of the two generated mediators. The two ways are kept apart because a typed call compares only with the other typed call, and because one table with every row is wider than a README page on GitHub. Every table starts with the direct call. A column for which the summary has no measurement at all is left out, as with a summary written before the row existed, and so is a pair of tables that would hold no mediator; a single missing measurement shows as `N/A`. The builder classes get the same tables under a "Builder mode" heading of their own.

A test in `tests/Benchmarks.ReadmeUpdater.Tests` fails when the root `README.md` is not what this command writes from the committed summaries. Commit a summary and the regenerated `README.md` together.

## Commit policy

Commit only:

- `benchmarks/results/**`
- `README.md`

Do not commit `BenchmarkDotNet.Artifacts/**`.

## Per-machine examples

### Win11 Pro / Ryzen 9 7940HS (baseline)

```bash
dotnet run --project benchmarks/tools/Benchmarks.SummaryGen -- \
  --resultsDir "BenchmarkDotNet.Artifacts/results" \
  --outDir "benchmarks/results/ryzen-win11" \
  --machine "Ryzen 9 7940HS" \
  --os "Windows 11 Pro" \
  --arch "x64" \
  --runtime "net10.0"
```

### macOS / Apple M3

```bash
dotnet run --project benchmarks/tools/Benchmarks.SummaryGen -- \
  --resultsDir "BenchmarkDotNet.Artifacts/results" \
  --outDir "benchmarks/results/apple-m3-macos" \
  --machine "Apple M3" \
  --os "macOS" \
  --arch "arm64" \
  --runtime "net10.0"
```

### Linux / Raspberry Pi 5

```bash
dotnet run --project benchmarks/tools/Benchmarks.SummaryGen -- \
  --resultsDir "BenchmarkDotNet.Artifacts/results" \
  --outDir "benchmarks/results/rpi5-linux" \
  --machine "Raspberry Pi 5" \
  --os "Linux" \
  --arch "arm64" \
  --runtime "net10.0"
```

## Suggested machine folders

- `benchmarks/results/ryzen-win11` (Win11 Pro / Ryzen 9 7940HS)
- `benchmarks/results/apple-m3-macos` (macOS / Apple M3)
- `benchmarks/results/rpi5-linux` (Linux / Raspberry Pi 5)
