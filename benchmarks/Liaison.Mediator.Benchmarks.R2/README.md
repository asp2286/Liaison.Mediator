# R2: the runtime-type path of a generated mediator that knows many request types

A research project. It holds the benchmark for research question R2 in
[`docs/performance.md`](../../docs/performance.md), as far as the generated mediator is concerned.

A call through `IMediator` reaches a generated mediator without the static type of the request, so
the mediator has to find the request type at run time. The generator emits one type test per request
type, in the order of the type names. The question: from how many request types on is one lookup in
a frozen dictionary cheaper than those tests?

Nothing here ships, and nothing in `src/` refers to it. The project is removed once the question is
closed: the generator emits the second form where it wins, or the decision to keep the first form is
recorded.

Status: one run is recorded under [Measurements](#measurements). It answers the question for up to
64 request types, and the type tests stay. More request types than that have not been measured.

## Why a project of its own

- A generated mediator knows every message type declared in its project. With these 64 request types
  in the main benchmark project, the mediator of the main rows would know them as well. Its rows
  would then no longer compare like for like with the competitor's mediator there, which knows one
  request type and one notification type.
- The results of a research question do not belong in the published tables. This project writes
  them to `BenchmarkDotNet.Artifacts/R2`, where the summary tool of the main project does not look.

## What is here

| Path | Content |
| --- | --- |
| `Requests.cs` | The 64 request types, `Request00` to `Request63`, all answered with an `int`. One generic handler class for all of them: a handler answers with the position of its request type. A table of the types, for registration and for the self-check. |
| `TypeTestMediator.cs` | The generated mediator: a class marked `[GeneratedMediator]`, completed by the source generator. Its runtime-type path has 64 type tests. |
| `FrozenLookupMediator.cs` | The other form, written by hand because the generator does not emit it: one lookup of the request type in a `FrozenDictionary<Type, int>` and a `switch` on the index. Everything else follows the generated class: the same state object per request type and the same call into the library's dispatch core. |
| `Benchmarks/Send_ManyTypes.cs` | The benchmark. |

## Rows

- `Direct_Send`: no mediator, the handler is already in hand. The baseline. All handlers are
  instances of one generic class, so the direct call costs the same at every position, and the row
  always calls the first handler.
- `TypeTests_Send`: the generated mediator, called through `IMediator`.
- `FrozenLookup_Send`: the mediator written by hand, called through `IMediator`.

`Position` is the place of the request type that a row sends, counted from 0, among the 64 types in
the order of their names. The generated mediator has tested that many other types before it reaches
this one. The positions are 0, 7, 15, 31 and 63: the last type of a mediator that knows 1, 8, 16, 32
or 64 request types.

Handlers are scoped and both mediators are resolved from a scope, as in the main benchmark project.
A handler returns one completed task that it made once, so a handler call allocates nothing, and the
`Allocated` column of a mediator row is what dispatch added.

## Running

From the repository root:

```bash
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks.R2 --framework net10.0 -- --filter "*" --runtimes net10.0 net11.0
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks.R2 --framework net10.0 -- --filter "*" --runtimes nativeaot10.0
```

- The benchmark class carries no job attributes, so the runtimes come from the command line. The
  first command measures both JIT runtimes: 15 cases each.
- The second command measures the same rows compiled with Native AOT. It needs the native toolchain
  of the platform. It is optional for the decision, but the generated mediator exists for Native AOT,
  and there the JIT's profile plays no part.
- BenchmarkDotNet prints one table per run and writes it to
  `BenchmarkDotNet.Artifacts/R2/results/`. The file ending in `-report-github.md` is the one to paste.
  Both commands write the same file names, so copy the table of the first run before starting the
  second.

To check that every row runs, without measuring:

```bash
R2_VERIFY=1 dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks.R2 --framework net10.0 -- --filter "*" --job Dry --runtimes net10.0 net11.0
```

- `--job Dry` runs every case once. Its times mean nothing.
- With `R2_VERIFY=1` in the environment, every benchmark process first sends each of the 64 request
  types through both mediators and fails unless each one reaches its own handler. The process prints
  a line starting with `// R2 self-check` when the check passed. Leave the variable unset for a
  measurement run, so that nothing but the measured sends reaches the JIT's profile.
- BenchmarkDotNet exits with code 0 even when a case fails, so the exit code is not the result. The
  pass is good when the output has no `Benchmarks with issues` section.

## Reading the result

- Compare `TypeTests_Send` with `FrozenLookup_Send` at each position. The type tests are expected to
  cost more with every position, and the lookup about the same at every position. The run shows
  whether that holds and where the two rows meet.
- If the requests of an application are spread evenly over N request types, the generated mediator
  finds a type after N/2 tests on average. The position at which the rows meet is therefore reached,
  on average, by a mediator with about twice as many request types.
- The decision is one of three: keep the type tests for any number of types; emit the lookup from a
  certain number of request types on; or emit the lookup always.

## What the rows do not show

- **Mixed traffic.** A row sends one request type over and over, so the processor's branch
  prediction and the JIT's profile both see a single type. That is the best case for both forms.
  A real application sends many types in turn. The Native AOT run takes the JIT's profile out of
  the picture, but not the branch prediction.
- **Publish.** The runtime-type path for notifications has the same form, one type test per
  notification type. It is taken when a notification is published under a static type other than
  its own, for example as `INotification`. It is not measured here.
- **The size of the method.** A mediator with 8 request types is read off position 7 of a mediator
  with 64. Whatever a method with 64 tests or 64 cases costs by its size alone is in every row.
- **Older targets.** Frozen collections exist from .NET 8 on, and generated code is written so that
  older targets can compile it as well. What a project on an older target would get in place of the
  lookup is not measured here.

## Measurements

One run so far.

### December 2026: Ryzen 9 7940HS, Windows 11, both JIT runtimes

- Taken by the repository owner on a reference machine (see [`benchmarks/README.md`](../README.md)),
  with the first command under [Running](#running). Every row is one process launch.
- Sources: commit `8388bfe`, the first one that has this project.
- Not run: Native AOT, and the other two reference machines, which are the arm64 ones.
- These are microbenchmark numbers, not application-level numbers. The two forms are never more than
  9 ns per call apart.

#### How far the table can be trusted

- **Three of the 30 rows are unstable.** Their `StdDev` is 7 to 23 times the median of the table
  (0.08 ns); no other row is above twice the median. All three are on .NET 10: both mediator rows at
  position 0, which are the first two mediator rows that a run executes, and the lookup at
  position 15.
- One of them contradicts the form it measures. On .NET 10 the type tests read 46.3 ns at
  position 0, 11 ns more than at positions 7 and 15, although the mediator reaches position 0 with
  its first test and position 7 only with its eighth. .NET 11 does not show it: 35.9 ns at
  position 0. What disturbed these rows is not known. The readings below leave the three rows out,
  and a second run would show whether they repeat.
- **Rows that do the same work differ from position to position.** Each row is a process of its
  own. The direct call, which is the same call at every position, differs by 0.1 ns on .NET 11 and
  by 0.3 ns on .NET 10. The lookup does one dictionary lookup and one `switch` at every position,
  and its rows differ by 1.9 ns on .NET 11. The type tests on .NET 11 take 1.0 ns more at position 0
  than at position 7. So a difference of 1 to 2 ns between two mediator rows is not established by
  this run, whatever the `Error` column says.

#### What the run shows

- **No row allocates.** Dispatch through either mediator adds no allocation to a handler that
  completes synchronously.
- **The first 16 type tests cost nothing that the run can show.** At positions 0, 7 and 15 the type
  tests take 34.8 to 35.9 ns. From there on they cost: position 31 is 1.8 ns (.NET 10) and 2.9 ns
  (.NET 11) above that level, position 63 is 8.1 ns and 4.9 ns above it. Between positions 15 and 63
  that is 0.06 to 0.2 ns per test, uneven between the two runtimes.
- **The lookup takes 38.9 to 41.4 ns**, with no trend over the positions.
- **Up to position 31 the type tests are ahead** in all six pairs of stable rows, by 2.0 to 6.4 ns:
  5% to 16% of the lookup's time. At position 31 the lead is 2.3 and 2.0 ns, which is at the limit
  of what the run resolves.
- **At position 63 the lookup is ahead on .NET 10**, by 4.2 ns (10%). On .NET 11 the two forms are
  0.2 ns apart there, with overlapping intervals.
- **The rows meet between positions 31 and 63.** A straight line between those two positions puts
  the meeting point at about position 42 on .NET 10 and at about position 60 on .NET 11.
- **Over all 64 positions the type tests stay ahead.** With straight lines between the measured
  positions, their average is 1 to 3 ns below the lookup's on both runtimes. That is arithmetic on
  the table, not a measurement, and it is the case of requests spread evenly over the 64 types.
- For scale: the direct call takes 6.4 to 7.1 ns. The generated mediator adds 28 to 36 ns to it, the
  lookup form 32 to 35 ns.

#### What it answers

- **Emit the lookup always: no.** Every mediator has the first positions, and there the lookup costs
  3.6 to 6.4 ns more.
- **Emit the lookup from a certain number of request types on: no such number within 64.** A
  mediator with up to 32 request types is ahead with the type tests in every stable pair of rows.
  One with 64 has its last positions behind on .NET 10 and is still ahead on average.
- **More than 64 request types: not measured.** The type tests keep costing with every position, so
  the lookup can be expected to win somewhere past 64. The run does not say where. Read past the
  measured positions, its slopes would put that at the order of a hundred request types for evenly
  spread requests, which is a guess until it is measured.

The decision taken from this run is in [`docs/performance.md`](../../docs/performance.md), under R2.

#### BenchmarkDotNet table

As BenchmarkDotNet wrote it. The `Ratio` column of both runtimes is relative to `Direct_Send` on
.NET 10, so it does not compare a .NET 11 row with the direct call on .NET 11.

```

BenchmarkDotNet v0.16.0-preview.2, Windows 11 (10.0.26300.10253)
AMD Ryzen 9 7940HS w/ Radeon 780M Graphics 3.99GHz, 1 CPU, 16 logical and 8 physical cores
Memory: 61.79 GB Total, 41.94 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4


```
| Method            | Job       | Runtime   | Position | Mean      | Error     | StdDev    | Ratio | RatioSD | Allocated | Alloc Ratio |
|------------------ |---------- |---------- |--------- |----------:|----------:|----------:|------:|--------:|----------:|------------:|
| **Direct_Send**       | **.NET 10.0** | **.NET 10.0** | **0**        |  **7.125 ns** | **0.0255 ns** | **0.0226 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| TypeTests_Send    | .NET 10.0 | .NET 10.0 | 0        | 46.289 ns | 0.9248 ns | 1.8470 ns |  6.50 |    0.26 |         - |          NA |
| FrozenLookup_Send | .NET 10.0 | .NET 10.0 | 0        | 41.515 ns | 0.5902 ns | 0.5520 ns |  5.83 |    0.08 |         - |          NA |
| Direct_Send       | .NET 11.0 | .NET 11.0 | 0        |  6.482 ns | 0.0247 ns | 0.0231 ns |  0.91 |    0.00 |         - |          NA |
| TypeTests_Send    | .NET 11.0 | .NET 11.0 | 0        | 35.914 ns | 0.0941 ns | 0.0880 ns |  5.04 |    0.02 |         - |          NA |
| FrozenLookup_Send | .NET 11.0 | .NET 11.0 | 0        | 39.473 ns | 0.0645 ns | 0.0572 ns |  5.54 |    0.02 |         - |          NA |
|                   |           |           |          |           |           |           |       |         |           |             |
| **Direct_Send**       | **.NET 10.0** | **.NET 10.0** | **7**        |  **6.897 ns** | **0.0132 ns** | **0.0117 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| TypeTests_Send    | .NET 10.0 | .NET 10.0 | 7        | 35.126 ns | 0.1428 ns | 0.1335 ns |  5.09 |    0.02 |         - |          NA |
| FrozenLookup_Send | .NET 10.0 | .NET 10.0 | 7        | 40.021 ns | 0.1265 ns | 0.1183 ns |  5.80 |    0.02 |         - |          NA |
| Direct_Send       | .NET 11.0 | .NET 11.0 | 7        |  6.527 ns | 0.0166 ns | 0.0155 ns |  0.95 |    0.00 |         - |          NA |
| TypeTests_Send    | .NET 11.0 | .NET 11.0 | 7        | 34.921 ns | 0.0593 ns | 0.0526 ns |  5.06 |    0.01 |         - |          NA |
| FrozenLookup_Send | .NET 11.0 | .NET 11.0 | 7        | 41.361 ns | 0.0521 ns | 0.0435 ns |  6.00 |    0.01 |         - |          NA |
|                   |           |           |          |           |           |           |       |         |           |             |
| **Direct_Send**       | **.NET 10.0** | **.NET 10.0** | **15**       |  **6.882 ns** | **0.0180 ns** | **0.0169 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| TypeTests_Send    | .NET 10.0 | .NET 10.0 | 15       | 34.801 ns | 0.0581 ns | 0.0515 ns |  5.06 |    0.01 |         - |          NA |
| FrozenLookup_Send | .NET 10.0 | .NET 10.0 | 15       | 43.534 ns | 0.8524 ns | 1.4241 ns |  6.33 |    0.20 |         - |          NA |
| Direct_Send       | .NET 11.0 | .NET 11.0 | 15       |  6.463 ns | 0.0156 ns | 0.0139 ns |  0.94 |    0.00 |         - |          NA |
| TypeTests_Send    | .NET 11.0 | .NET 11.0 | 15       | 35.254 ns | 0.1634 ns | 0.1365 ns |  5.12 |    0.02 |         - |          NA |
| FrozenLookup_Send | .NET 11.0 | .NET 11.0 | 15       | 40.455 ns | 0.0930 ns | 0.0870 ns |  5.88 |    0.02 |         - |          NA |
|                   |           |           |          |           |           |           |       |         |           |             |
| **Direct_Send**       | **.NET 10.0** | **.NET 10.0** | **31**       |  **6.813 ns** | **0.0202 ns** | **0.0189 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| TypeTests_Send    | .NET 10.0 | .NET 10.0 | 31       | 36.771 ns | 0.1031 ns | 0.0965 ns |  5.40 |    0.02 |         - |          NA |
| FrozenLookup_Send | .NET 10.0 | .NET 10.0 | 31       | 39.029 ns | 0.1039 ns | 0.0921 ns |  5.73 |    0.02 |         - |          NA |
| Direct_Send       | .NET 11.0 | .NET 11.0 | 31       |  6.448 ns | 0.0253 ns | 0.0237 ns |  0.95 |    0.00 |         - |          NA |
| TypeTests_Send    | .NET 11.0 | .NET 11.0 | 31       | 38.296 ns | 0.1207 ns | 0.1129 ns |  5.62 |    0.02 |         - |          NA |
| FrozenLookup_Send | .NET 11.0 | .NET 11.0 | 31       | 40.314 ns | 0.1545 ns | 0.1446 ns |  5.92 |    0.03 |         - |          NA |
|                   |           |           |          |           |           |           |       |         |           |             |
| **Direct_Send**       | **.NET 10.0** | **.NET 10.0** | **63**       |  **6.893 ns** | **0.0188 ns** | **0.0176 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| TypeTests_Send    | .NET 10.0 | .NET 10.0 | 63       | 43.058 ns | 0.0816 ns | 0.0724 ns |  6.25 |    0.02 |         - |          NA |
| FrozenLookup_Send | .NET 10.0 | .NET 10.0 | 63       | 38.902 ns | 0.1093 ns | 0.1022 ns |  5.64 |    0.02 |         - |          NA |
| Direct_Send       | .NET 11.0 | .NET 11.0 | 63       |  6.423 ns | 0.0147 ns | 0.0138 ns |  0.93 |    0.00 |         - |          NA |
| TypeTests_Send    | .NET 11.0 | .NET 11.0 | 63       | 40.239 ns | 0.1143 ns | 0.1014 ns |  5.84 |    0.02 |         - |          NA |
| FrozenLookup_Send | .NET 11.0 | .NET 11.0 | 63       | 40.064 ns | 0.1217 ns | 0.1079 ns |  5.81 |    0.02 |         - |          NA |
