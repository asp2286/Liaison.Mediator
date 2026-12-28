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

Check the `Source files` line of `latest.summary.md`: a full run has six. The tool leaves out, without a message, every report written more than 10 minutes before the newest one. `Send_DI_Pipeline` runs last, so the other five classes are missing from the summary unless its 56 cases finished within 10 minutes (a known gap in `docs/performance.md`).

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

If `--apple` or `--rpi` points to a missing file, those table columns show `N/A`.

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
