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
| `Liaison_` | Liaison.Mediator | project reference |
| `MediatR_` | MediatR | 12.5.0 (Apache-2.0) |
| `SourceGen_` | martinothamar/Mediator (source-generated) | 3.0.2 (MIT) |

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

`--runtime` selects which runtime's rows go into the summary (`net10.0` or `net11.0`); a summary file holds one runtime. The summary records the direct-call baseline and the source-generated competitor next to Liaison and MediatR.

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
