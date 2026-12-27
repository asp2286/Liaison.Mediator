# R1 spike: both generator shapes, prototyped and measured

A temporary project. It runs the experiment that research question R1 in
[`docs/performance.md`](../../docs/performance.md) asks for: prototype both candidate shapes of the
source generator, and measure Send, Publish and per-scope cost against the library's current
container dispatch and against a source-generated competitor, on JIT and on Native AOT.

Nothing here ships, and nothing in `src/` refers to it. This file records what was built and what
was measured. The conclusions and the decision belong to ADR-002.

ADR-002 then moved the dispatch core into the library. The measurement of that layout is a record
of its own: [`LibraryCore/README.md`](LibraryCore/README.md). The tables in this file predate it
and do not have its rows.

## What is here

| Path | Content |
|---|---|
| `Prototypes/TypedDispatch.cs` | The typed dispatch core that both shapes end in: resolve from the container, run the pipeline or the publish strategy, return the handler's task. It uses public library types only. |
| `Prototypes/GeneratedMediator.cs` | Shape "generated mediator", written by hand the way generator output would look: an `IMediator` implementation with one typed overload per message type and a runtime-type path behind the `IMediator` entry points. The runtime-type path for requests exists in two forms: one type test per request type, and a frozen-dictionary lookup. |
| `Prototypes/TypedTableMediator.cs` | Shape "dispatch table", built as well as that shape allows: entries typed by response, state kept per container. |
| `Prototypes/LookupFiller.cs` | 62 filler keys, so that the type lookups hash like those of an application with about 64 message types. |
| `LibraryCore/` | The generated mediator again, over the library's own core (`TypedDispatch`), and the record of its measurement. Added after ADR-002. |
| `PrototypeChecks.cs` | Self-checks: the dispatch invariants, run against the library's container and table modes (the control) and against every prototype. |
| `Shapes.cs` | One registration per measured variant, the competitor included. |
| `Benchmarks/` | Send, Send through behaviors, Publish, and the per-scope scenario. |

## Running

```
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks.R1 --framework net10.0 -- --verify
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks.R1 --framework net10.0 -- --filter "*" --runtimes net10.0 net11.0
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks.R1 --framework net10.0 -- --filter "*" --anyCategories Aot --runtimes nativeaot10.0 nativeaot11.0
```

- `--verify` runs the self-checks in the current process. The exit code is the number of failed checks.
- The benchmark classes carry no job attributes, so the runtimes come from the command line.
- The Native AOT run needs the platform's native toolchain and takes the rows in category `Aot`.
  The library's container mode needs dynamic code, so it has no Native AOT row.
- With `R1_VERIFY=1` in the environment, every benchmark process runs the self-checks before it
  measures. That is how they run under Native AOT. Leave it unset for a measurement run.

## Rows

- `Direct`: no mediator, the handler is already in hand. The baseline.
- `Resolve`: no mediator, the handler is resolved from the scope on every call. No mode may keep a
  scoped or transient handler instance, so this is the floor for all of them.
- `Container`: the library today, `AddMediator()`. JIT only.
- `LibraryTable`: the library's table mode as it is in `main`, `AddMediator(IMediatorDispatchTable)`.
- `TypedTable`: the table prototype, called through `IMediator`.
- `Generated`: the generated-mediator prototype, called through its typed overload.
- `Generated…Interface`: the same mediator called through `IMediator`, with one type test per request type.
- `GeneratedLookup…Interface`: the same, with the frozen-dictionary lookup instead of the type tests.
- `SourceGen`: martinothamar/Mediator through its typed overload. `SourceGen…Interface`: through its `IMediator`.
- `LibraryCore…`: the generated mediator over the library's core. Described in `LibraryCore/README.md`.

Handlers and behaviors are scoped in every row. The Liaison handler returns `Task<Pong>`, so the direct call
allocates 96 B, and 96 B in a mediator row means that the mediator added nothing. The competitor's
handler returns `ValueTask<Pong>`, so its rows are not comparable byte for byte.

## Where the shapes behave differently

The first three rows are pinned by the self-checks. The fourth follows from `RequestState` in
`Prototypes/TypedDispatch.cs`.

| Behavior | Library, container mode | Library, table mode | Prototypes |
|---|---|---|---|
| A failure before `Send` has a task to return: a handler or behavior that throws synchronously, a request without a handler, an unknown request type, a null request | Arrives through the returned task, because `Send` is an async method | Arrives through the returned task | Leaves the `Send` call |
| A configuration error (no handler, several handlers) | Wrapped in `TargetInvocationException` | Raised as it is | Raised as it is |
| Publish of a notification type the mediator was never told about | Completes: the container has no handlers for it | Missing-entry error | Missing-entry error |
| "Exactly one handler" and "has behaviors" are established | Once per scope | Once per scope | Once per container, which assumes that a scope cannot add registrations of its own |

The prototypes also resolve the notification publisher on the first Publish in a scope. The library
resolves it when the scoped mediator is created.

## Measurements

- Date: 2026-12-21. One session on one machine: a shared cloud VM (Intel Xeon 2.10 GHz, 4 cores,
  Ubuntu 24.04). The library was `main` at commit 95a2314.
- The VM is noisy. Its speed drifted between passes by up to about half, so compare rows within a
  pass, and read a difference as real only when it keeps its sign in every pass. Allocated bytes are exact.
- Runtimes: .NET 10.0.16 and .NET 11.0.1, RyuJIT and Native AOT. BenchmarkDotNet 0.16.0-preview.2.
- Competitor: martinothamar/Mediator 3.0.2 (MIT), registered with `ServiceLifetime.Scoped` to match
  ours. The Singleton lifetime that its documentation recommends is not measured here.
- These are microbenchmark numbers, not application-level numbers.

### Passes

Every pass used `--warmupCount 6 --iterationCount 15 --iterationTime 250` on top of the arguments below.
The passes ran in the order of the table.

| Pass | Arguments | Rows |
|---|---|---|
| jit-1 | `--filter "*" --runtimes net10.0 net11.0` | All |
| aot-1 | `--filter "*" --anyCategories Aot --runtimes nativeaot10.0 nativeaot11.0` | All rows in category `Aot` |
| jit-2 | Same as jit-1 | All |
| jit-3 | `--filter "*R1_Send.*" --runtimes net10.0 net11.0 --launchCount 3` | Send, three process launches per row |
| aot-2 | `--filter "*R1_Send.*" "*R1_Scope.*" --anyCategories Aot --runtimes nativeaot10.0 nativeaot11.0` | Send and per scope |

The self-check for where a failure of `Send` surfaces was added to `PrototypeChecks.cs` between jit-3
and aot-2. No measured code path changed.

Self-checks at the end of the session: 137 of 137 on .NET 10 and on .NET 11; 111 of 111 under Native
AOT 10 and 11, where the library's container mode is skipped.

## Combined view

Mean, in ns. Several numbers in a cell are the passes, in the order given in the heading. The
BenchmarkDotNet tables with error, ratio and allocation ratio follow below.

### Send, no behaviors (mean ns; passes: jit-1 / jit-2 / jit-3, aot-1 / aot-2)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Send | 33.7 / 38.4 / 39.9 | 30.3 / 35.7 / 32.3 | 34.6 / 40.5 | 35.4 / 31.0 | 96 / 96 / 96 / 96 |
| Resolve_Send | 70.4 / 92.0 / 77.5 | 59.2 / 83.9 / 59.5 | 91.2 / 131.8 | 97.0 / 115.8 | 96 / 96 / 96 / 96 |
| Container_Send | 148.9 / 194.7 / 141.9 | 123.8 / 198.4 / 162.4 | — | — | 240 / 240 / — / — |
| LibraryTable_Send | 138.5 / 189.7 / 146.6 | 137.6 / 145.6 / 144.3 | 197.8 / 219.5 | 188.5 / 224.2 | 240 / 240 / 240 / 240 |
| TypedTable_Send | 88.1 / 128.0 / 85.3 | 101.5 / 77.8 / 82.6 | 139.1 / 147.4 | 128.8 / 113.2 | 96 / 96 / 96 / 96 |
| Generated_Send_Interface | 91.5 / 98.3 / 84.0 | 74.5 / 115.8 / 88.0 | 118.2 / 153.3 | 116.7 / 112.1 | 96 / 96 / 96 / 96 |
| GeneratedLookup_Send_Interface | 86.2 / 108.7 / 88.9 | 81.6 / 128.6 / 79.2 | 133.3 / 137.3 | 137.6 / 120.6 | 96 / 96 / 96 / 96 |
| Generated_Send | 74.3 / 90.0 / 78.1 | 65.7 / 78.6 / 69.4 | 97.3 / 118.8 | 105.0 / 105.8 | 96 / 96 / 96 / 96 |
| SourceGen_Send_Interface | 109.8 / 104.8 / 106.0 | 100.5 / 114.0 / 83.5 | 150.5 / 161.8 | 154.8 / 135.9 | 88 / 80 / 72 / 72 |
| SourceGen_Send | 95.4 / 109.7 / 96.5 | 82.1 / 90.6 / 77.2 | 128.6 / 140.3 | 138.7 / 142.8 | 88 / 80 / 72 / 72 |

### Per scope: create scope, resolve, one Send, dispose (mean ns)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_ScopeSend | 186.9 / 234.1 | 170.4 / 224.6 | 237.1 / 358.2 | 227.7 / 355.3 | 432 / 432 / 432 / 432 |
| Container_ScopeSend | 1865.8 / 2126.3 | 1679.9 / 2062.2 | — | — | 2848 / 2792 / — / — |
| LibraryTable_ScopeSend | 793.9 / 1227.0 | 767.6 / 972.6 | 1139.7 / 1573.9 | 1097.1 / 1539.3 | 1928 / 1928 / 1928 / 1928 |
| TypedTable_ScopeSend | 281.3 / 374.1 | 245.9 / 369.5 | 386.7 / 692.2 | 385.2 / 463.8 | 472 / 472 / 472 / 472 |
| Generated_ScopeSend_Interface | 275.9 / 346.6 | 253.4 / 339.7 | 382.2 / 495.5 | 376.2 / 465.4 | 472 / 472 / 472 / 472 |
| Generated_ScopeSend | 254.9 / 332.6 | 233.9 / 354.5 | 356.4 / 544.1 | 338.4 / 422.3 | 472 / 472 / 472 / 472 |
| SourceGen_ScopeSend_Interface | 259.9 / 429.1 | 252.5 / 350.2 | 464.9 / 665.5 | 441.5 / 568.5 | 464 / 456 / 480 / 480 |
| SourceGen_ScopeSend | 257.0 / 408.4 | 239.0 / 294.2 | 463.5 / 757.6 | 449.3 / 439.9 | 464 / 456 / 480 / 480 |

### Send through 1 behavior (mean ns)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Send | 31.2 / 38.9 | 35.7 / 31.7 | 32.1 | 33.9 | 96 / 96 / 96 / 96 |
| Container_Send | 236.3 / 317.6 | 283.2 / 311.9 | — | — | 352 / 344 / — / — |
| LibraryTable_Send | 220.7 / 303.9 | 181.9 / 248.9 | 287.1 | 427.7 | 352 / 344 / 336 / 336 |
| TypedTable_Send | 186.6 / 212.8 | 209.4 / 178.9 | 219.1 | 249.6 | 208 / 200 / 192 / 192 |
| Generated_Send_Interface | 172.2 / 193.8 | 172.8 / 192.4 | 212.5 | 228.9 | 208 / 200 / 192 / 192 |
| Generated_Send | 146.5 / 191.9 | 160.6 / 197.1 | 191.2 | 198.3 | 208 / 200 / 192 / 192 |
| SourceGen_Send_Interface | 165.3 / 167.9 | 194.8 / 170.9 | 210.8 | 206.7 | 184 / 168 / 152 / 152 |
| SourceGen_Send | 147.0 / 158.7 | 161.1 / 175.0 | 197.4 | 195.5 | 184 / 168 / 152 / 152 |

### Send through 5 behaviors (mean ns)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Send | 36.0 / 38.2 | 37.3 / 36.3 | 31.3 | 29.3 | 96 / 96 / 96 / 96 |
| Container_Send | 370.9 / 380.1 | 395.3 / 374.0 | — | — | 608 / 568 / — / — |
| LibraryTable_Send | 355.1 / 354.8 | 391.9 / 412.1 | 372.7 | 357.5 | 608 / 568 / 528 / 528 |
| TypedTable_Send | 231.1 / 386.2 | 312.8 / 247.9 | 299.9 | 273.6 | 464 / 424 / 384 / 384 |
| Generated_Send_Interface | 282.2 / 281.7 | 212.8 / 250.5 | 317.7 | 284.3 | 464 / 424 / 384 / 384 |
| Generated_Send | 273.0 / 269.5 | 212.2 / 223.3 | 288.7 | 258.6 | 464 / 424 / 384 / 384 |
| SourceGen_Send_Interface | 283.7 / 368.5 | 277.5 / 319.4 | 322.3 | 309.2 | 568 / 520 / 472 / 472 |
| SourceGen_Send | 306.9 / 313.8 | 222.3 / 276.9 | 301.5 | 328.2 | 568 / 520 / 472 / 472 |

### Publish, 1 handler (mean ns)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Publish | 13.8 / 15.1 | 10.9 / 11.7 | 14.8 | 13.7 | 0 / 0 / 0 / 0 |
| Resolve_Publish | 49.9 / 55.7 | 46.0 / 43.9 | 80.6 | 77.1 | 0 / 0 / 0 / 0 |
| Container_Publish | 66.5 / 93.3 | 68.8 / 91.9 | — | — | 0 / 0 / — / — |
| LibraryTable_Publish | 68.0 / 69.6 | 63.5 / 66.0 | 106.4 | 103.0 | 0 / 0 / 0 / 0 |
| TypedTable_Publish | 62.9 / 64.1 | 56.8 / 60.8 | 105.0 | 96.6 | 0 / 0 / 0 / 0 |
| Generated_Publish_Interface | 70.4 / 64.2 | 64.1 / 69.3 | 95.8 | 93.7 | 0 / 0 / 0 / 0 |
| Generated_Publish | 50.2 / 52.5 | 45.9 / 52.1 | 83.7 | 85.6 | 0 / 0 / 0 / 0 |
| SourceGen_Publish_Interface | 52.4 / 61.3 | 46.7 / 50.9 | 100.6 | 106.6 | 0 / 0 / 0 / 0 |
| SourceGen_Publish | 45.7 / 53.4 | 43.3 / 55.0 | 90.5 | 103.4 | 0 / 0 / 0 / 0 |

### Publish, 5 handlers (mean ns)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Publish | 19.8 / 26.3 | 19.7 / 23.7 | 28.4 | 26.4 | 0 / 0 / 0 / 0 |
| Resolve_Publish | 54.5 / 78.9 | 53.1 / 79.0 | 88.3 | 87.3 | 0 / 0 / 0 / 0 |
| Container_Publish | 66.7 / 96.7 | 69.1 / 89.8 | — | — | 0 / 0 / — / — |
| LibraryTable_Publish | 66.8 / 65.2 | 76.0 / 100.0 | 129.7 | 127.4 | 0 / 0 / 0 / 0 |
| TypedTable_Publish | 67.3 / 81.1 | 63.4 / 87.1 | 122.2 | 114.2 | 0 / 0 / 0 / 0 |
| Generated_Publish_Interface | 67.8 / 95.0 | 86.7 / 84.4 | 114.4 | 100.6 | 0 / 0 / 0 / 0 |
| Generated_Publish | 49.0 / 63.8 | 50.2 / 47.8 | 101.6 | 97.2 | 0 / 0 / 0 / 0 |
| SourceGen_Publish_Interface | 70.9 / 79.9 | 65.6 / 107.6 | 124.8 | 121.9 | 0 / 0 / 0 / 0 |
| SourceGen_Publish | 59.9 / 65.0 | 65.6 / 86.2 | 116.2 | 120.0 | 0 / 0 / 0 / 0 |

### Differences between rows

First row minus second, in ns, taken inside each pass and runtime. A difference is worth reading
as real only when every measurement has the same sign.

| Difference | Measurements | Positive | Negative | Min | Median | Max |
|---|---:|---:|---:|---:|---:|---:|
| Generated via IMediator − typed overload (Send) | 10 | 10 | 0 | +6 | +14 | +37 |
| Generated via IMediator − typed overload (Publish, 1) | 6 | 6 | 0 | +8 | +15 | +20 |
| Generated via IMediator − typed overload (Publish, 5) | 6 | 6 | 0 | +3 | +25 | +37 |
| TypedTable − Generated via IMediator (Send) | 10 | 6 | 4 | -38 | +1 | +30 |
| TypedTable − Generated via IMediator (Publish, 1) | 6 | 2 | 4 | -9 | -4 | +9 |
| TypedTable − Generated via IMediator (per scope) | 8 | 6 | 2 | -8 | +7 | +197 |
| GeneratedLookup − Generated, both via IMediator (Send) | 10 | 7 | 3 | -16 | +8 | +21 |
| LibraryTable − TypedTable (Send) | 10 | 10 | 0 | +36 | +62 | +111 |
| Container − TypedTable (Send) | 6 | 6 | 0 | +22 | +64 | +121 |
| Container − Generated via IMediator (per scope) | 4 | 4 | 0 | +1426 | +1656 | +1780 |
| LibraryTable − TypedTable (per scope) | 8 | 8 | 0 | +513 | +732 | +1076 |
| Generated typed − Resolve (Send) | 10 | 6 | 4 | -13 | +2 | +10 |
| Generated typed − Resolve (Publish, 1) | 6 | 4 | 2 | -3 | +2 | +8 |
| Resolve − Direct (Send) | 10 | 10 | 0 | +27 | +51 | +91 |
| Generated typed − SourceGen typed (Send) | 10 | 0 | 10 | -37 | -20 | -8 |
| Generated via IMediator − SourceGen via IMediator (Send) | 10 | 2 | 8 | -38 | -20 | +5 |
| Generated typed − SourceGen typed (per scope) | 8 | 1 | 7 | -214 | -47 | +60 |
| Generated via IMediator − SourceGen via IMediator (per scope) | 8 | 2 | 6 | -170 | -74 | +16 |
| Generated typed − SourceGen typed (Publish, 1) | 6 | 2 | 4 | -18 | -2 | +5 |
| Generated via IMediator − SourceGen via IMediator (Publish, 1) | 6 | 4 | 2 | -13 | +10 | +18 |
| Generated − SourceGen, typed (1 behavior) | 6 | 3 | 3 | -6 | +1 | +33 |
| Generated − SourceGen, typed (5 behaviors) | 6 | 0 | 6 | -70 | -39 | -10 |

The same differences, measurement by measurement:

- Generated via IMediator − typed overload (Send): jit-1 net10.0: +17.2; jit-1 net11.0: +8.8; jit-2 net10.0: +8.3; jit-2 net11.0: +37.2; jit-3 net10.0: +5.9; jit-3 net11.0: +18.6; aot-1 AOT 10.0: +20.9; aot-1 AOT 11.0: +11.7; aot-2 AOT 10.0: +34.6; aot-2 AOT 11.0: +6.3
- Generated via IMediator − typed overload (Publish, 1): jit-1 net10.0: +20.1; jit-1 net11.0: +18.2; jit-2 net10.0: +11.6; jit-2 net11.0: +17.2; aot-1 AOT 10.0: +12.1; aot-1 AOT 11.0: +8.1
- Generated via IMediator − typed overload (Publish, 5): jit-1 net10.0: +18.8; jit-1 net11.0: +36.5; jit-2 net10.0: +31.2; jit-2 net11.0: +36.6; aot-1 AOT 10.0: +12.8; aot-1 AOT 11.0: +3.4
- TypedTable − Generated via IMediator (Send): jit-1 net10.0: -3.4; jit-1 net11.0: +27.0; jit-2 net10.0: +29.7; jit-2 net11.0: -38.0; jit-3 net10.0: +1.3; jit-3 net11.0: -5.4; aot-1 AOT 10.0: +20.9; aot-1 AOT 11.0: +12.2; aot-2 AOT 10.0: -5.9; aot-2 AOT 11.0: +1.1
- TypedTable − Generated via IMediator (Publish, 1): jit-1 net10.0: -7.5; jit-1 net11.0: -7.3; jit-2 net10.0: -0.0; jit-2 net11.0: -8.6; aot-1 AOT 10.0: +9.2; aot-1 AOT 11.0: +2.9
- TypedTable − Generated via IMediator (per scope): jit-1 net10.0: +5.4; jit-1 net11.0: -7.5; jit-2 net10.0: +27.5; jit-2 net11.0: +29.8; aot-1 AOT 10.0: +4.5; aot-1 AOT 11.0: +9.0; aot-2 AOT 10.0: +196.7; aot-2 AOT 11.0: -1.6
- GeneratedLookup − Generated, both via IMediator (Send): jit-1 net10.0: -5.3; jit-1 net11.0: +7.1; jit-2 net10.0: +10.4; jit-2 net11.0: +12.8; jit-3 net10.0: +5.0; jit-3 net11.0: -8.8; aot-1 AOT 10.0: +15.0; aot-1 AOT 11.0: +20.9; aot-2 AOT 10.0: -16.0; aot-2 AOT 11.0: +8.5
- LibraryTable − TypedTable (Send): jit-1 net10.0: +50.4; jit-1 net11.0: +36.1; jit-2 net10.0: +61.7; jit-2 net11.0: +67.8; jit-3 net10.0: +61.3; jit-3 net11.0: +61.7; aot-1 AOT 10.0: +58.7; aot-1 AOT 11.0: +59.7; aot-2 AOT 10.0: +72.1; aot-2 AOT 11.0: +111.0
- Container − TypedTable (Send): jit-1 net10.0: +60.8; jit-1 net11.0: +22.4; jit-2 net10.0: +66.7; jit-2 net11.0: +120.6; jit-3 net10.0: +56.6; jit-3 net11.0: +79.8
- Container − Generated via IMediator (per scope): jit-1 net10.0: +1589.9; jit-1 net11.0: +1426.5; jit-2 net10.0: +1779.7; jit-2 net11.0: +1722.5
- LibraryTable − TypedTable (per scope): jit-1 net10.0: +512.6; jit-1 net11.0: +521.7; jit-2 net10.0: +852.9; jit-2 net11.0: +603.1; aot-1 AOT 10.0: +753.0; aot-1 AOT 11.0: +711.9; aot-2 AOT 10.0: +881.7; aot-2 AOT 11.0: +1075.5
- Generated typed − Resolve (Send): jit-1 net10.0: +3.9; jit-1 net11.0: +6.5; jit-2 net10.0: -2.0; jit-2 net11.0: -5.3; jit-3 net10.0: +0.6; jit-3 net11.0: +9.9; aot-1 AOT 10.0: +6.1; aot-1 AOT 11.0: +8.0; aot-2 AOT 10.0: -13.0; aot-2 AOT 11.0: -10.0
- Generated typed − Resolve (Publish, 1): jit-1 net10.0: +0.3; jit-1 net11.0: -0.0; jit-2 net10.0: -3.1; jit-2 net11.0: +8.2; aot-1 AOT 10.0: +3.1; aot-1 AOT 11.0: +8.5
- Resolve − Direct (Send): jit-1 net10.0: +36.7; jit-1 net11.0: +28.8; jit-2 net10.0: +53.6; jit-2 net11.0: +48.2; jit-3 net10.0: +37.6; jit-3 net11.0: +27.2; aot-1 AOT 10.0: +56.5; aot-1 AOT 11.0: +61.6; aot-2 AOT 10.0: +91.3; aot-2 AOT 11.0: +84.8
- Generated typed − SourceGen typed (Send): jit-1 net10.0: -21.0; jit-1 net11.0: -16.4; jit-2 net10.0: -19.7; jit-2 net11.0: -12.0; jit-3 net10.0: -18.4; jit-3 net11.0: -7.8; aot-1 AOT 10.0: -31.3; aot-1 AOT 11.0: -33.7; aot-2 AOT 10.0: -21.6; aot-2 AOT 11.0: -37.1
- Generated via IMediator − SourceGen via IMediator (Send): jit-1 net10.0: -18.3; jit-1 net11.0: -26.0; jit-2 net10.0: -6.5; jit-2 net11.0: +1.8; jit-3 net10.0: -22.0; jit-3 net11.0: +4.5; aot-1 AOT 10.0: -32.3; aot-1 AOT 11.0: -38.2; aot-2 AOT 10.0: -8.5; aot-2 AOT 11.0: -23.8
- Generated typed − SourceGen typed (per scope): jit-1 net10.0: -2.1; jit-1 net11.0: -5.1; jit-2 net10.0: -75.8; jit-2 net11.0: +60.3; aot-1 AOT 10.0: -107.1; aot-1 AOT 11.0: -110.9; aot-2 AOT 10.0: -213.5; aot-2 AOT 11.0: -17.6
- Generated via IMediator − SourceGen via IMediator (per scope): jit-1 net10.0: +16.0; jit-1 net11.0: +0.9; jit-2 net10.0: -82.5; jit-2 net11.0: -10.5; aot-1 AOT 10.0: -82.7; aot-1 AOT 11.0: -65.3; aot-2 AOT 10.0: -170.0; aot-2 AOT 11.0: -103.1
- Generated typed − SourceGen typed (Publish, 1): jit-1 net10.0: +4.5; jit-1 net11.0: +2.6; jit-2 net10.0: -0.9; jit-2 net11.0: -2.9; aot-1 AOT 10.0: -6.9; aot-1 AOT 11.0: -17.8
- Generated via IMediator − SourceGen via IMediator (Publish, 1): jit-1 net10.0: +18.0; jit-1 net11.0: +17.4; jit-2 net10.0: +2.9; jit-2 net11.0: +18.4; aot-1 AOT 10.0: -4.8; aot-1 AOT 11.0: -12.9
- Generated − SourceGen, typed (1 behavior): jit-1 net10.0: -0.5; jit-1 net11.0: -0.5; jit-2 net10.0: +33.2; jit-2 net11.0: +22.1; aot-1 AOT 10.0: -6.2; aot-1 AOT 11.0: +2.8
- Generated − SourceGen, typed (5 behaviors): jit-1 net10.0: -33.9; jit-1 net11.0: -10.2; jit-2 net10.0: -44.3; jit-2 net11.0: -53.6; aot-1 AOT 10.0: -12.8; aot-1 AOT 11.0: -69.6

## BenchmarkDotNet tables, pass by pass

### jit-1: R1_Publish

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 13.54 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                      | Job       | Runtime   | HandlerCount | Mean     | Error     | StdDev    | Ratio | RatioSD | Allocated | Alloc Ratio |
|---------------------------- |---------- |---------- |------------- |---------:|----------:|----------:|------:|--------:|----------:|------------:|
| **Direct_Publish**              | **.NET 10.0** | **.NET 10.0** | **1**            | **13.78 ns** |  **0.844 ns** |  **0.705 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish             | .NET 10.0 | .NET 10.0 | 1            | 49.93 ns |  3.809 ns |  3.376 ns |  3.63 |    0.29 |         - |          NA |
| LibraryTable_Publish        | .NET 10.0 | .NET 10.0 | 1            | 68.04 ns |  9.813 ns |  9.179 ns |  4.95 |    0.69 |         - |          NA |
| TypedTable_Publish          | .NET 10.0 | .NET 10.0 | 1            | 62.87 ns |  3.685 ns |  3.447 ns |  4.57 |    0.32 |         - |          NA |
| Generated_Publish           | .NET 10.0 | .NET 10.0 | 1            | 50.25 ns |  6.462 ns |  5.729 ns |  3.65 |    0.44 |         - |          NA |
| Generated_Publish_Interface | .NET 10.0 | .NET 10.0 | 1            | 70.37 ns |  7.294 ns |  6.823 ns |  5.12 |    0.54 |         - |          NA |
| SourceGen_Publish           | .NET 10.0 | .NET 10.0 | 1            | 45.73 ns |  2.793 ns |  2.613 ns |  3.33 |    0.24 |         - |          NA |
| SourceGen_Publish_Interface | .NET 10.0 | .NET 10.0 | 1            | 52.41 ns |  2.766 ns |  2.452 ns |  3.81 |    0.25 |         - |          NA |
| Direct_Publish              | .NET 11.0 | .NET 11.0 | 1            | 10.86 ns |  0.541 ns |  0.479 ns |  0.79 |    0.05 |         - |          NA |
| Resolve_Publish             | .NET 11.0 | .NET 11.0 | 1            | 45.95 ns |  2.293 ns |  2.145 ns |  3.34 |    0.22 |         - |          NA |
| LibraryTable_Publish        | .NET 11.0 | .NET 11.0 | 1            | 63.52 ns |  3.855 ns |  3.606 ns |  4.62 |    0.33 |         - |          NA |
| TypedTable_Publish          | .NET 11.0 | .NET 11.0 | 1            | 56.78 ns |  2.040 ns |  1.908 ns |  4.13 |    0.24 |         - |          NA |
| Generated_Publish           | .NET 11.0 | .NET 11.0 | 1            | 45.92 ns |  5.054 ns |  4.480 ns |  3.34 |    0.35 |         - |          NA |
| Generated_Publish_Interface | .NET 11.0 | .NET 11.0 | 1            | 64.08 ns |  3.104 ns |  2.903 ns |  4.66 |    0.30 |         - |          NA |
| SourceGen_Publish           | .NET 11.0 | .NET 11.0 | 1            | 43.30 ns |  1.177 ns |  1.101 ns |  3.15 |    0.17 |         - |          NA |
| SourceGen_Publish_Interface | .NET 11.0 | .NET 11.0 | 1            | 46.71 ns |  1.611 ns |  1.428 ns |  3.40 |    0.19 |         - |          NA |
| Container_Publish           | .NET 10.0 | .NET 10.0 | 1            | 66.51 ns |  7.033 ns |  6.579 ns |  4.84 |    0.52 |         - |          NA |
| Container_Publish           | .NET 11.0 | .NET 11.0 | 1            | 68.79 ns |  4.955 ns |  4.393 ns |  5.00 |    0.39 |         - |          NA |
|                             |           |           |              |          |           |           |       |         |           |             |
| **Direct_Publish**              | **.NET 10.0** | **.NET 10.0** | **5**            | **19.75 ns** |  **0.762 ns** |  **0.713 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish             | .NET 10.0 | .NET 10.0 | 5            | 54.47 ns |  0.855 ns |  0.758 ns |  2.76 |    0.10 |         - |          NA |
| LibraryTable_Publish        | .NET 10.0 | .NET 10.0 | 5            | 66.80 ns |  3.333 ns |  2.955 ns |  3.39 |    0.19 |         - |          NA |
| TypedTable_Publish          | .NET 10.0 | .NET 10.0 | 5            | 67.28 ns |  2.925 ns |  2.736 ns |  3.41 |    0.18 |         - |          NA |
| Generated_Publish           | .NET 10.0 | .NET 10.0 | 5            | 48.96 ns |  1.010 ns |  0.895 ns |  2.48 |    0.10 |         - |          NA |
| Generated_Publish_Interface | .NET 10.0 | .NET 10.0 | 5            | 67.80 ns |  2.384 ns |  2.113 ns |  3.44 |    0.16 |         - |          NA |
| SourceGen_Publish           | .NET 10.0 | .NET 10.0 | 5            | 59.93 ns |  2.403 ns |  2.248 ns |  3.04 |    0.15 |         - |          NA |
| SourceGen_Publish_Interface | .NET 10.0 | .NET 10.0 | 5            | 70.94 ns |  6.702 ns |  6.269 ns |  3.60 |    0.33 |         - |          NA |
| Direct_Publish              | .NET 11.0 | .NET 11.0 | 5            | 19.71 ns |  0.964 ns |  0.805 ns |  1.00 |    0.05 |         - |          NA |
| Resolve_Publish             | .NET 11.0 | .NET 11.0 | 5            | 53.07 ns |  2.813 ns |  2.349 ns |  2.69 |    0.15 |         - |          NA |
| LibraryTable_Publish        | .NET 11.0 | .NET 11.0 | 5            | 76.01 ns | 10.335 ns |  9.668 ns |  3.85 |    0.49 |         - |          NA |
| TypedTable_Publish          | .NET 11.0 | .NET 11.0 | 5            | 63.40 ns |  5.163 ns |  4.311 ns |  3.21 |    0.24 |         - |          NA |
| Generated_Publish           | .NET 11.0 | .NET 11.0 | 5            | 50.18 ns |  4.224 ns |  3.952 ns |  2.54 |    0.21 |         - |          NA |
| Generated_Publish_Interface | .NET 11.0 | .NET 11.0 | 5            | 86.72 ns | 13.572 ns | 12.695 ns |  4.40 |    0.64 |         - |          NA |
| SourceGen_Publish           | .NET 11.0 | .NET 11.0 | 5            | 65.62 ns | 13.187 ns | 12.335 ns |  3.33 |    0.62 |         - |          NA |
| SourceGen_Publish_Interface | .NET 11.0 | .NET 11.0 | 5            | 65.62 ns |  2.115 ns |  1.978 ns |  3.33 |    0.15 |         - |          NA |
| Container_Publish           | .NET 10.0 | .NET 10.0 | 5            | 66.69 ns |  3.455 ns |  3.232 ns |  3.38 |    0.20 |         - |          NA |
| Container_Publish           | .NET 11.0 | .NET 11.0 | 5            | 69.14 ns |  4.585 ns |  4.064 ns |  3.51 |    0.23 |         - |          NA |

### jit-1: R1_Scope

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 13.54 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                        | Job       | Runtime   | Mean       | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------ |---------- |---------- |-----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_ScopeSend              | .NET 10.0 | .NET 10.0 |   186.9 ns |  11.45 ns |  10.71 ns |  1.00 |    0.00 | 0.0028 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | .NET 10.0 | .NET 10.0 |   793.9 ns |  28.79 ns |  26.93 ns |  4.26 |    0.27 | 0.0138 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | .NET 10.0 | .NET 10.0 |   281.3 ns |  32.97 ns |  27.53 ns |  1.51 |    0.17 | 0.0031 |     472 B |        1.09 |
| Generated_ScopeSend           | .NET 10.0 | .NET 10.0 |   254.9 ns |  18.05 ns |  16.00 ns |  1.37 |    0.11 | 0.0025 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | .NET 10.0 | .NET 10.0 |   275.9 ns |  19.24 ns |  15.02 ns |  1.48 |    0.11 | 0.0035 |     472 B |        1.09 |
| SourceGen_ScopeSend           | .NET 10.0 | .NET 10.0 |   257.0 ns |  21.39 ns |  20.01 ns |  1.38 |    0.13 | 0.0033 |     464 B |        1.07 |
| SourceGen_ScopeSend_Interface | .NET 10.0 | .NET 10.0 |   259.9 ns |  10.32 ns |   8.62 ns |  1.39 |    0.09 | 0.0031 |     464 B |        1.07 |
| Direct_ScopeSend              | .NET 11.0 | .NET 11.0 |   170.4 ns |   8.58 ns |   8.03 ns |  0.91 |    0.07 | 0.0026 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | .NET 11.0 | .NET 11.0 |   767.6 ns |  35.77 ns |  31.71 ns |  4.12 |    0.28 | 0.0123 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | .NET 11.0 | .NET 11.0 |   245.9 ns |   9.73 ns |   9.10 ns |  1.32 |    0.09 | 0.0031 |     472 B |        1.09 |
| Generated_ScopeSend           | .NET 11.0 | .NET 11.0 |   233.9 ns |   6.57 ns |   6.14 ns |  1.26 |    0.08 | 0.0027 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | .NET 11.0 | .NET 11.0 |   253.4 ns |  10.84 ns |  10.14 ns |  1.36 |    0.09 | 0.0032 |     472 B |        1.09 |
| SourceGen_ScopeSend           | .NET 11.0 | .NET 11.0 |   239.0 ns |   5.09 ns |   4.51 ns |  1.28 |    0.07 | 0.0028 |     456 B |        1.06 |
| SourceGen_ScopeSend_Interface | .NET 11.0 | .NET 11.0 |   252.5 ns |  13.49 ns |  12.61 ns |  1.35 |    0.10 | 0.0031 |     456 B |        1.06 |
| Container_ScopeSend           | .NET 10.0 | .NET 10.0 | 1,865.8 ns | 151.01 ns | 133.86 ns | 10.01 |    0.89 | 0.0204 |    2848 B |        6.59 |
| Container_ScopeSend           | .NET 11.0 | .NET 11.0 | 1,679.9 ns | 237.83 ns | 222.47 ns |  9.01 |    1.26 | 0.0141 |    2792 B |        6.46 |

### jit-1: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 13.54 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                         | Job       | Runtime   | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------- |---------- |---------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                    | .NET 10.0 | .NET 10.0 |  33.68 ns |  0.603 ns |  0.503 ns |  1.00 |    0.00 | 0.0007 |      96 B |        1.00 |
| Resolve_Send                   | .NET 10.0 | .NET 10.0 |  70.41 ns |  4.453 ns |  3.719 ns |  2.09 |    0.11 | 0.0005 |      96 B |        1.00 |
| LibraryTable_Send              | .NET 10.0 | .NET 10.0 | 138.53 ns |  7.785 ns |  6.501 ns |  4.11 |    0.19 | 0.0017 |     240 B |        2.50 |
| TypedTable_Send                | .NET 10.0 | .NET 10.0 |  88.11 ns |  3.585 ns |  3.353 ns |  2.62 |    0.10 | 0.0004 |      96 B |        1.00 |
| Generated_Send                 | .NET 10.0 | .NET 10.0 |  74.35 ns |  3.318 ns |  2.942 ns |  2.21 |    0.09 | 0.0006 |      96 B |        1.00 |
| Generated_Send_Interface       | .NET 10.0 | .NET 10.0 |  91.51 ns | 18.300 ns | 17.118 ns |  2.72 |    0.49 | 0.0006 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | .NET 10.0 | .NET 10.0 |  86.17 ns |  5.953 ns |  5.277 ns |  2.56 |    0.16 | 0.0006 |      96 B |        1.00 |
| SourceGen_Send                 | .NET 10.0 | .NET 10.0 |  95.39 ns | 18.276 ns | 17.096 ns |  2.83 |    0.49 | 0.0004 |      88 B |        0.92 |
| SourceGen_Send_Interface       | .NET 10.0 | .NET 10.0 | 109.77 ns | 19.063 ns | 17.831 ns |  3.26 |    0.52 | 0.0004 |      88 B |        0.92 |
| Direct_Send                    | .NET 11.0 | .NET 11.0 |  30.34 ns |  0.679 ns |  0.567 ns |  0.90 |    0.02 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                   | .NET 11.0 | .NET 11.0 |  59.19 ns |  1.942 ns |  1.722 ns |  1.76 |    0.06 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send              | .NET 11.0 | .NET 11.0 | 137.56 ns | 12.320 ns | 10.922 ns |  4.09 |    0.32 | 0.0018 |     240 B |        2.50 |
| TypedTable_Send                | .NET 11.0 | .NET 11.0 | 101.45 ns | 17.705 ns | 16.561 ns |  3.01 |    0.48 | 0.0006 |      96 B |        1.00 |
| Generated_Send                 | .NET 11.0 | .NET 11.0 |  65.69 ns |  5.114 ns |  4.534 ns |  1.95 |    0.13 | 0.0006 |      96 B |        1.00 |
| Generated_Send_Interface       | .NET 11.0 | .NET 11.0 |  74.50 ns |  1.394 ns |  1.304 ns |  2.21 |    0.05 | 0.0006 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | .NET 11.0 | .NET 11.0 |  81.56 ns |  3.549 ns |  2.963 ns |  2.42 |    0.09 | 0.0006 |      96 B |        1.00 |
| SourceGen_Send                 | .NET 11.0 | .NET 11.0 |  82.10 ns |  5.917 ns |  5.535 ns |  2.44 |    0.16 | 0.0003 |      80 B |        0.83 |
| SourceGen_Send_Interface       | .NET 11.0 | .NET 11.0 | 100.49 ns | 24.148 ns | 22.588 ns |  2.98 |    0.65 | 0.0004 |      80 B |        0.83 |
| Container_Send                 | .NET 10.0 | .NET 10.0 | 148.91 ns | 13.754 ns | 12.193 ns |  4.42 |    0.36 | 0.0017 |     240 B |        2.50 |
| Container_Send                 | .NET 11.0 | .NET 11.0 | 123.85 ns |  3.304 ns |  3.090 ns |  3.68 |    0.10 | 0.0015 |     240 B |        2.50 |

### jit-1: R1_Send_Pipeline

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 13.54 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                   | Job       | Runtime   | BehaviorCount | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------- |---------- |---------- |-------------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| **Direct_Send**              | **.NET 10.0** | **.NET 10.0** | **1**             |  **31.23 ns** |  **0.566 ns** |  **0.473 ns** |  **1.00** |    **0.00** | **0.0007** |      **96 B** |        **1.00** |
| LibraryTable_Send        | .NET 10.0 | .NET 10.0 | 1             | 220.72 ns | 16.568 ns | 15.498 ns |  7.07 |    0.49 | 0.0025 |     352 B |        3.67 |
| TypedTable_Send          | .NET 10.0 | .NET 10.0 | 1             | 186.62 ns | 36.498 ns | 34.140 ns |  5.98 |    1.06 | 0.0012 |     208 B |        2.17 |
| Generated_Send           | .NET 10.0 | .NET 10.0 | 1             | 146.52 ns | 34.992 ns | 32.731 ns |  4.69 |    1.02 | 0.0008 |     208 B |        2.17 |
| Generated_Send_Interface | .NET 10.0 | .NET 10.0 | 1             | 172.24 ns | 31.651 ns | 29.606 ns |  5.52 |    0.92 | 0.0008 |     208 B |        2.17 |
| SourceGen_Send           | .NET 10.0 | .NET 10.0 | 1             | 147.03 ns | 18.085 ns | 16.031 ns |  4.71 |    0.50 | 0.0011 |     184 B |        1.92 |
| SourceGen_Send_Interface | .NET 10.0 | .NET 10.0 | 1             | 165.31 ns | 31.822 ns | 29.767 ns |  5.29 |    0.93 | 0.0008 |     184 B |        1.92 |
| Direct_Send              | .NET 11.0 | .NET 11.0 | 1             |  35.74 ns |  4.723 ns |  4.418 ns |  1.14 |    0.14 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send        | .NET 11.0 | .NET 11.0 | 1             | 181.90 ns |  4.927 ns |  4.368 ns |  5.83 |    0.16 | 0.0023 |     344 B |        3.58 |
| TypedTable_Send          | .NET 11.0 | .NET 11.0 | 1             | 209.45 ns | 11.256 ns | 10.529 ns |  6.71 |    0.34 | 0.0008 |     200 B |        2.08 |
| Generated_Send           | .NET 11.0 | .NET 11.0 | 1             | 160.55 ns | 24.085 ns | 22.529 ns |  5.14 |    0.70 | 0.0010 |     200 B |        2.08 |
| Generated_Send_Interface | .NET 11.0 | .NET 11.0 | 1             | 172.76 ns | 35.124 ns | 32.855 ns |  5.53 |    1.02 | 0.0008 |     200 B |        2.08 |
| SourceGen_Send           | .NET 11.0 | .NET 11.0 | 1             | 161.10 ns | 22.331 ns | 20.889 ns |  5.16 |    0.65 | 0.0010 |     168 B |        1.75 |
| SourceGen_Send_Interface | .NET 11.0 | .NET 11.0 | 1             | 194.85 ns | 33.466 ns | 31.304 ns |  6.24 |    0.98 | 0.0006 |     168 B |        1.75 |
| Container_Send           | .NET 10.0 | .NET 10.0 | 1             | 236.27 ns | 49.592 ns | 46.388 ns |  7.57 |    1.44 | 0.0019 |     352 B |        3.67 |
| Container_Send           | .NET 11.0 | .NET 11.0 | 1             | 283.25 ns | 65.254 ns | 61.038 ns |  9.07 |    1.90 | 0.0020 |     344 B |        3.58 |
|                          |           |           |               |           |           |           |       |         |        |           |             |
| **Direct_Send**              | **.NET 10.0** | **.NET 10.0** | **5**             |  **35.99 ns** |  **3.860 ns** |  **3.611 ns** |  **1.00** |    **0.00** | **0.0006** |      **96 B** |        **1.00** |
| LibraryTable_Send        | .NET 10.0 | .NET 10.0 | 5             | 355.14 ns | 60.976 ns | 57.037 ns |  9.95 |    1.79 | 0.0044 |     608 B |        6.33 |
| TypedTable_Send          | .NET 10.0 | .NET 10.0 | 5             | 231.07 ns | 14.985 ns | 12.513 ns |  6.48 |    0.68 | 0.0030 |     464 B |        4.83 |
| Generated_Send           | .NET 10.0 | .NET 10.0 | 5             | 273.03 ns | 30.108 ns | 28.163 ns |  7.65 |    1.03 | 0.0026 |     464 B |        4.83 |
| Generated_Send_Interface | .NET 10.0 | .NET 10.0 | 5             | 282.22 ns | 45.575 ns | 42.631 ns |  7.91 |    1.36 | 0.0033 |     464 B |        4.83 |
| SourceGen_Send           | .NET 10.0 | .NET 10.0 | 5             | 306.93 ns | 19.250 ns | 18.006 ns |  8.60 |    0.92 | 0.0038 |     568 B |        5.92 |
| SourceGen_Send_Interface | .NET 10.0 | .NET 10.0 | 5             | 283.69 ns | 53.999 ns | 50.510 ns |  7.95 |    1.55 | 0.0036 |     568 B |        5.92 |
| Direct_Send              | .NET 11.0 | .NET 11.0 | 5             |  37.29 ns |  3.277 ns |  3.065 ns |  1.05 |    0.13 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send        | .NET 11.0 | .NET 11.0 | 5             | 391.91 ns |  7.095 ns |  6.636 ns | 10.98 |    1.01 | 0.0034 |     568 B |        5.92 |
| TypedTable_Send          | .NET 11.0 | .NET 11.0 | 5             | 312.82 ns | 32.259 ns | 30.175 ns |  8.77 |    1.14 | 0.0027 |     424 B |        4.42 |
| Generated_Send           | .NET 11.0 | .NET 11.0 | 5             | 212.15 ns | 27.303 ns | 25.539 ns |  5.95 |    0.88 | 0.0023 |     424 B |        4.42 |
| Generated_Send_Interface | .NET 11.0 | .NET 11.0 | 5             | 212.84 ns | 14.689 ns | 12.266 ns |  5.97 |    0.63 | 0.0025 |     424 B |        4.42 |
| SourceGen_Send           | .NET 11.0 | .NET 11.0 | 5             | 222.34 ns | 12.462 ns | 11.048 ns |  6.23 |    0.64 | 0.0033 |     520 B |        5.42 |
| SourceGen_Send_Interface | .NET 11.0 | .NET 11.0 | 5             | 277.52 ns | 45.624 ns | 42.677 ns |  7.78 |    1.36 | 0.0038 |     520 B |        5.42 |
| Container_Send           | .NET 10.0 | .NET 10.0 | 5             | 370.91 ns | 55.754 ns | 52.152 ns | 10.40 |    1.70 | 0.0043 |     608 B |        6.33 |
| Container_Send           | .NET 11.0 | .NET 11.0 | 5             | 395.31 ns | 44.693 ns | 41.806 ns | 11.08 |    1.52 | 0.0031 |     568 B |        5.92 |

### aot-1: R1_Publish

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.06 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                      | Job            | Runtime        | HandlerCount | Mean      | Error    | StdDev   | Ratio | RatioSD | Allocated | Alloc Ratio |
|---------------------------- |--------------- |--------------- |------------- |----------:|---------:|---------:|------:|--------:|----------:|------------:|
| **Direct_Publish**              | **NativeAOT 10.0** | **NativeAOT 10.0** | **1**            |  **14.78 ns** | **0.307 ns** | **0.287 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish             | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  80.58 ns | 5.766 ns | 5.111 ns |  5.45 |    0.35 |         - |          NA |
| LibraryTable_Publish        | NativeAOT 10.0 | NativeAOT 10.0 | 1            | 106.36 ns | 2.452 ns | 2.293 ns |  7.20 |    0.20 |         - |          NA |
| TypedTable_Publish          | NativeAOT 10.0 | NativeAOT 10.0 | 1            | 104.96 ns | 2.594 ns | 2.426 ns |  7.10 |    0.21 |         - |          NA |
| Generated_Publish           | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  83.69 ns | 3.744 ns | 3.502 ns |  5.66 |    0.25 |         - |          NA |
| Generated_Publish_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  95.79 ns | 1.639 ns | 1.453 ns |  6.48 |    0.15 |         - |          NA |
| SourceGen_Publish           | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  90.55 ns | 1.129 ns | 1.001 ns |  6.13 |    0.13 |         - |          NA |
| SourceGen_Publish_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 1            | 100.64 ns | 1.865 ns | 1.745 ns |  6.81 |    0.17 |         - |          NA |
| Direct_Publish              | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  13.66 ns | 0.239 ns | 0.224 ns |  0.92 |    0.02 |         - |          NA |
| Resolve_Publish             | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  77.12 ns | 3.675 ns | 3.069 ns |  5.22 |    0.22 |         - |          NA |
| LibraryTable_Publish        | NativeAOT 11.0 | NativeAOT 11.0 | 1            | 102.98 ns | 1.796 ns | 1.402 ns |  6.97 |    0.16 |         - |          NA |
| TypedTable_Publish          | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  96.60 ns | 2.829 ns | 2.646 ns |  6.54 |    0.21 |         - |          NA |
| Generated_Publish           | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  85.61 ns | 2.082 ns | 1.948 ns |  5.79 |    0.17 |         - |          NA |
| Generated_Publish_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  93.69 ns | 2.725 ns | 2.275 ns |  6.34 |    0.19 |         - |          NA |
| SourceGen_Publish           | NativeAOT 11.0 | NativeAOT 11.0 | 1            | 103.42 ns | 6.904 ns | 6.458 ns |  7.00 |    0.44 |         - |          NA |
| SourceGen_Publish_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 1            | 106.63 ns | 3.508 ns | 3.281 ns |  7.21 |    0.25 |         - |          NA |
|                             |                |                |              |           |          |          |       |         |           |             |
| **Direct_Publish**              | **NativeAOT 10.0** | **NativeAOT 10.0** | **5**            |  **28.43 ns** | **0.830 ns** | **0.777 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish             | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  88.29 ns | 1.834 ns | 1.626 ns |  3.11 |    0.10 |         - |          NA |
| LibraryTable_Publish        | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 129.66 ns | 9.619 ns | 8.527 ns |  4.56 |    0.31 |         - |          NA |
| TypedTable_Publish          | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 122.17 ns | 2.078 ns | 1.842 ns |  4.30 |    0.13 |         - |          NA |
| Generated_Publish           | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 101.60 ns | 2.790 ns | 2.609 ns |  3.58 |    0.13 |         - |          NA |
| Generated_Publish_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 114.39 ns | 2.849 ns | 2.526 ns |  4.03 |    0.14 |         - |          NA |
| SourceGen_Publish           | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 116.16 ns | 3.216 ns | 3.009 ns |  4.09 |    0.15 |         - |          NA |
| SourceGen_Publish_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 124.84 ns | 6.118 ns | 5.424 ns |  4.39 |    0.22 |         - |          NA |
| Direct_Publish              | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  26.36 ns | 0.784 ns | 0.695 ns |  0.93 |    0.03 |         - |          NA |
| Resolve_Publish             | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  87.29 ns | 1.607 ns | 1.424 ns |  3.07 |    0.09 |         - |          NA |
| LibraryTable_Publish        | NativeAOT 11.0 | NativeAOT 11.0 | 5            | 127.42 ns | 3.628 ns | 3.216 ns |  4.48 |    0.16 |         - |          NA |
| TypedTable_Publish          | NativeAOT 11.0 | NativeAOT 11.0 | 5            | 114.17 ns | 5.470 ns | 5.117 ns |  4.02 |    0.20 |         - |          NA |
| Generated_Publish           | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  97.24 ns | 4.686 ns | 4.383 ns |  3.42 |    0.17 |         - |          NA |
| Generated_Publish_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 5            | 100.63 ns | 1.255 ns | 1.048 ns |  3.54 |    0.10 |         - |          NA |
| SourceGen_Publish           | NativeAOT 11.0 | NativeAOT 11.0 | 5            | 119.96 ns | 4.358 ns | 4.076 ns |  4.22 |    0.18 |         - |          NA |
| SourceGen_Publish_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 5            | 121.90 ns | 3.806 ns | 3.560 ns |  4.29 |    0.17 |         - |          NA |

### aot-1: R1_Scope

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.06 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                        | Job            | Runtime        | Mean       | Error    | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------ |--------------- |--------------- |-----------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct_ScopeSend              | NativeAOT 10.0 | NativeAOT 10.0 |   237.1 ns |  6.64 ns |  6.21 ns |  1.00 |    0.00 | 0.0027 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | NativeAOT 10.0 | NativeAOT 10.0 | 1,139.7 ns | 58.98 ns | 55.17 ns |  4.81 |    0.26 | 0.0130 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | NativeAOT 10.0 | NativeAOT 10.0 |   386.7 ns | 12.86 ns | 12.03 ns |  1.63 |    0.06 | 0.0032 |     472 B |        1.09 |
| Generated_ScopeSend           | NativeAOT 10.0 | NativeAOT 10.0 |   356.4 ns | 15.16 ns | 13.44 ns |  1.50 |    0.07 | 0.0028 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | NativeAOT 10.0 | NativeAOT 10.0 |   382.2 ns | 10.41 ns |  9.23 ns |  1.61 |    0.06 | 0.0031 |     472 B |        1.09 |
| SourceGen_ScopeSend           | NativeAOT 10.0 | NativeAOT 10.0 |   463.5 ns | 16.37 ns | 14.51 ns |  1.96 |    0.08 | 0.0018 |     480 B |        1.11 |
| SourceGen_ScopeSend_Interface | NativeAOT 10.0 | NativeAOT 10.0 |   464.9 ns | 13.78 ns | 12.21 ns |  1.96 |    0.07 | 0.0019 |     480 B |        1.11 |
| Direct_ScopeSend              | NativeAOT 11.0 | NativeAOT 11.0 |   227.7 ns | 10.38 ns |  9.71 ns |  0.96 |    0.05 | 0.0027 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | NativeAOT 11.0 | NativeAOT 11.0 | 1,097.1 ns | 23.82 ns | 22.28 ns |  4.63 |    0.15 | 0.0131 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | NativeAOT 11.0 | NativeAOT 11.0 |   385.2 ns |  9.27 ns |  8.67 ns |  1.63 |    0.05 | 0.0030 |     472 B |        1.09 |
| Generated_ScopeSend           | NativeAOT 11.0 | NativeAOT 11.0 |   338.4 ns |  5.76 ns |  4.81 ns |  1.43 |    0.04 | 0.0030 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | NativeAOT 11.0 | NativeAOT 11.0 |   376.2 ns | 18.98 ns | 17.75 ns |  1.59 |    0.08 | 0.0028 |     472 B |        1.09 |
| SourceGen_ScopeSend           | NativeAOT 11.0 | NativeAOT 11.0 |   449.3 ns | 19.22 ns | 16.05 ns |  1.90 |    0.08 | 0.0035 |     480 B |        1.11 |
| SourceGen_ScopeSend_Interface | NativeAOT 11.0 | NativeAOT 11.0 |   441.5 ns |  7.74 ns |  6.46 ns |  1.86 |    0.05 | 0.0035 |     480 B |        1.11 |

### aot-1: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.06 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                         | Job            | Runtime        | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------- |--------------- |--------------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                    | NativeAOT 10.0 | NativeAOT 10.0 |  34.61 ns |  2.137 ns |  1.999 ns |  1.00 |    0.00 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                   | NativeAOT 10.0 | NativeAOT 10.0 |  91.15 ns |  3.804 ns |  3.559 ns |  2.64 |    0.18 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send              | NativeAOT 10.0 | NativeAOT 10.0 | 197.79 ns | 11.593 ns | 10.844 ns |  5.73 |    0.44 | 0.0016 |     240 B |        2.50 |
| TypedTable_Send                | NativeAOT 10.0 | NativeAOT 10.0 | 139.10 ns | 18.981 ns | 17.755 ns |  4.03 |    0.55 | 0.0005 |      96 B |        1.00 |
| Generated_Send                 | NativeAOT 10.0 | NativeAOT 10.0 |  97.28 ns |  9.147 ns |  8.556 ns |  2.82 |    0.29 | 0.0005 |      96 B |        1.00 |
| Generated_Send_Interface       | NativeAOT 10.0 | NativeAOT 10.0 | 118.21 ns | 11.719 ns |  9.786 ns |  3.43 |    0.33 | 0.0004 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 133.26 ns | 21.732 ns | 20.328 ns |  3.86 |    0.61 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                 | NativeAOT 10.0 | NativeAOT 10.0 | 128.60 ns |  4.632 ns |  4.333 ns |  3.73 |    0.24 | 0.0005 |      72 B |        0.75 |
| SourceGen_Send_Interface       | NativeAOT 10.0 | NativeAOT 10.0 | 150.53 ns | 15.725 ns | 14.709 ns |  4.36 |    0.48 |      - |      72 B |        0.75 |
| Direct_Send                    | NativeAOT 11.0 | NativeAOT 11.0 |  35.41 ns |  4.198 ns |  3.927 ns |  1.03 |    0.12 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                   | NativeAOT 11.0 | NativeAOT 11.0 |  97.03 ns |  3.148 ns |  2.944 ns |  2.81 |    0.17 | 0.0004 |      96 B |        1.00 |
| LibraryTable_Send              | NativeAOT 11.0 | NativeAOT 11.0 | 188.48 ns |  8.133 ns |  7.607 ns |  5.46 |    0.37 | 0.0015 |     240 B |        2.50 |
| TypedTable_Send                | NativeAOT 11.0 | NativeAOT 11.0 | 128.81 ns | 11.883 ns | 10.534 ns |  3.73 |    0.36 | 0.0005 |      96 B |        1.00 |
| Generated_Send                 | NativeAOT 11.0 | NativeAOT 11.0 | 104.98 ns | 14.807 ns | 13.126 ns |  3.04 |    0.40 | 0.0006 |      96 B |        1.00 |
| Generated_Send_Interface       | NativeAOT 11.0 | NativeAOT 11.0 | 116.65 ns |  8.883 ns |  8.309 ns |  3.38 |    0.30 | 0.0004 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 137.58 ns | 24.069 ns | 22.514 ns |  3.99 |    0.67 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                 | NativeAOT 11.0 | NativeAOT 11.0 | 138.68 ns | 18.453 ns | 17.261 ns |  4.02 |    0.53 | 0.0005 |      72 B |        0.75 |
| SourceGen_Send_Interface       | NativeAOT 11.0 | NativeAOT 11.0 | 154.82 ns | 24.246 ns | 22.680 ns |  4.49 |    0.68 | 0.0005 |      72 B |        0.75 |

### aot-1: R1_Send_Pipeline

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.06 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                   | Job            | Runtime        | BehaviorCount | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------- |--------------- |--------------- |-------------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| **Direct_Send**              | **NativeAOT 10.0** | **NativeAOT 10.0** | **1**             |  **32.07 ns** |  **0.998 ns** |  **0.885 ns** |  **1.00** |    **0.00** | **0.0007** |      **96 B** |        **1.00** |
| LibraryTable_Send        | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 287.10 ns |  8.422 ns |  7.033 ns |  8.96 |    0.32 | 0.0023 |     336 B |        3.50 |
| TypedTable_Send          | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 219.10 ns |  5.418 ns |  4.803 ns |  6.84 |    0.23 | 0.0009 |     192 B |        2.00 |
| Generated_Send           | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 191.25 ns |  8.628 ns |  7.649 ns |  5.97 |    0.28 | 0.0007 |     192 B |        2.00 |
| Generated_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 212.47 ns | 15.241 ns | 12.727 ns |  6.63 |    0.42 | 0.0008 |     192 B |        2.00 |
| SourceGen_Send           | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 197.40 ns | 17.903 ns | 14.950 ns |  6.16 |    0.48 | 0.0008 |     152 B |        1.58 |
| SourceGen_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 210.85 ns | 19.764 ns | 18.488 ns |  6.58 |    0.58 | 0.0008 |     152 B |        1.58 |
| Direct_Send              | NativeAOT 11.0 | NativeAOT 11.0 | 1             |  33.88 ns |  4.577 ns |  4.281 ns |  1.06 |    0.13 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send        | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 427.67 ns | 38.256 ns | 35.785 ns | 13.35 |    1.14 | 0.0024 |     336 B |        3.50 |
| TypedTable_Send          | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 249.62 ns | 13.769 ns | 10.750 ns |  7.79 |    0.38 | 0.0014 |     192 B |        2.00 |
| Generated_Send           | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 198.33 ns | 18.549 ns | 15.489 ns |  6.19 |    0.49 | 0.0009 |     192 B |        2.00 |
| Generated_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 228.93 ns | 22.583 ns | 20.019 ns |  7.14 |    0.63 | 0.0008 |     192 B |        2.00 |
| SourceGen_Send           | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 195.54 ns |  4.667 ns |  4.365 ns |  6.10 |    0.21 | 0.0008 |     152 B |        1.58 |
| SourceGen_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 206.70 ns |  9.730 ns |  8.625 ns |  6.45 |    0.31 | 0.0008 |     152 B |        1.58 |
|                          |                |                |               |           |           |           |       |         |        |           |             |
| **Direct_Send**              | **NativeAOT 10.0** | **NativeAOT 10.0** | **5**             |  **31.34 ns** |  **0.712 ns** |  **0.666 ns** |  **1.00** |    **0.00** | **0.0006** |      **96 B** |        **1.00** |
| LibraryTable_Send        | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 372.72 ns | 12.984 ns | 11.510 ns | 11.90 |    0.43 | 0.0030 |     528 B |        5.50 |
| TypedTable_Send          | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 299.94 ns | 11.571 ns | 10.258 ns |  9.57 |    0.37 | 0.0023 |     384 B |        4.00 |
| Generated_Send           | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 288.70 ns | 19.184 ns | 17.944 ns |  9.21 |    0.59 | 0.0021 |     384 B |        4.00 |
| Generated_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 317.74 ns | 62.206 ns | 58.187 ns | 10.14 |    1.81 | 0.0024 |     384 B |        4.00 |
| SourceGen_Send           | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 301.54 ns |  8.556 ns |  8.003 ns |  9.62 |    0.32 | 0.0030 |     472 B |        4.92 |
| SourceGen_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 322.33 ns | 13.192 ns | 10.300 ns | 10.29 |    0.38 | 0.0018 |     472 B |        4.92 |
| Direct_Send              | NativeAOT 11.0 | NativeAOT 11.0 | 5             |  29.31 ns |  0.648 ns |  0.541 ns |  0.94 |    0.03 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send        | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 357.54 ns |  9.389 ns |  8.783 ns | 11.41 |    0.36 | 0.0028 |     528 B |        5.50 |
| TypedTable_Send          | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 273.65 ns |  3.014 ns |  2.353 ns |  8.73 |    0.19 | 0.0024 |     384 B |        4.00 |
| Generated_Send           | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 258.62 ns |  8.644 ns |  7.218 ns |  8.25 |    0.28 | 0.0021 |     384 B |        4.00 |
| Generated_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 284.27 ns | 24.720 ns | 21.914 ns |  9.07 |    0.70 | 0.0021 |     384 B |        4.00 |
| SourceGen_Send           | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 328.22 ns | 41.942 ns | 37.180 ns | 10.48 |    1.17 | 0.0024 |     472 B |        4.92 |
| SourceGen_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 309.21 ns | 22.127 ns | 19.615 ns |  9.87 |    0.64 | 0.0028 |     472 B |        4.92 |

### jit-2: R1_Publish

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.05 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                      | Job       | Runtime   | HandlerCount | Mean      | Error     | StdDev    | Ratio | RatioSD | Allocated | Alloc Ratio |
|---------------------------- |---------- |---------- |------------- |----------:|----------:|----------:|------:|--------:|----------:|------------:|
| **Direct_Publish**              | **.NET 10.0** | **.NET 10.0** | **1**            |  **15.12 ns** |  **1.071 ns** |  **1.002 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish             | .NET 10.0 | .NET 10.0 | 1            |  55.66 ns | 11.581 ns | 10.833 ns |  3.70 |    0.73 |         - |          NA |
| LibraryTable_Publish        | .NET 10.0 | .NET 10.0 | 1            |  69.60 ns | 11.237 ns | 10.511 ns |  4.62 |    0.74 |         - |          NA |
| TypedTable_Publish          | .NET 10.0 | .NET 10.0 | 1            |  64.12 ns |  5.336 ns |  4.730 ns |  4.26 |    0.40 |         - |          NA |
| Generated_Publish           | .NET 10.0 | .NET 10.0 | 1            |  52.51 ns |  6.543 ns |  5.800 ns |  3.49 |    0.43 |         - |          NA |
| Generated_Publish_Interface | .NET 10.0 | .NET 10.0 | 1            |  64.15 ns |  4.534 ns |  4.019 ns |  4.26 |    0.37 |         - |          NA |
| SourceGen_Publish           | .NET 10.0 | .NET 10.0 | 1            |  53.41 ns |  8.547 ns |  7.995 ns |  3.55 |    0.56 |         - |          NA |
| SourceGen_Publish_Interface | .NET 10.0 | .NET 10.0 | 1            |  61.27 ns | 10.975 ns | 10.266 ns |  4.07 |    0.71 |         - |          NA |
| Direct_Publish              | .NET 11.0 | .NET 11.0 | 1            |  11.70 ns |  0.888 ns |  0.694 ns |  0.78 |    0.07 |         - |          NA |
| Resolve_Publish             | .NET 11.0 | .NET 11.0 | 1            |  43.91 ns |  2.959 ns |  2.471 ns |  2.92 |    0.24 |         - |          NA |
| LibraryTable_Publish        | .NET 11.0 | .NET 11.0 | 1            |  66.05 ns |  3.808 ns |  3.376 ns |  4.39 |    0.35 |         - |          NA |
| TypedTable_Publish          | .NET 11.0 | .NET 11.0 | 1            |  60.79 ns |  6.197 ns |  5.493 ns |  4.04 |    0.43 |         - |          NA |
| Generated_Publish           | .NET 11.0 | .NET 11.0 | 1            |  52.11 ns |  5.949 ns |  5.274 ns |  3.46 |    0.40 |         - |          NA |
| Generated_Publish_Interface | .NET 11.0 | .NET 11.0 | 1            |  69.34 ns | 11.909 ns | 11.140 ns |  4.60 |    0.77 |         - |          NA |
| SourceGen_Publish           | .NET 11.0 | .NET 11.0 | 1            |  54.98 ns |  9.010 ns |  8.428 ns |  3.65 |    0.59 |         - |          NA |
| SourceGen_Publish_Interface | .NET 11.0 | .NET 11.0 | 1            |  50.93 ns |  8.150 ns |  7.225 ns |  3.38 |    0.51 |         - |          NA |
| Container_Publish           | .NET 10.0 | .NET 10.0 | 1            |  93.30 ns |  6.685 ns |  6.253 ns |  6.20 |    0.56 |         - |          NA |
| Container_Publish           | .NET 11.0 | .NET 11.0 | 1            |  91.89 ns | 10.443 ns |  9.768 ns |  6.10 |    0.73 |         - |          NA |
|                             |           |           |              |           |           |           |       |         |           |             |
| **Direct_Publish**              | **.NET 10.0** | **.NET 10.0** | **5**            |  **26.34 ns** |  **5.014 ns** |  **4.690 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish             | .NET 10.0 | .NET 10.0 | 5            |  78.87 ns | 16.121 ns | 15.079 ns |  3.09 |    0.81 |         - |          NA |
| LibraryTable_Publish        | .NET 10.0 | .NET 10.0 | 5            |  65.21 ns |  2.512 ns |  2.097 ns |  2.55 |    0.47 |         - |          NA |
| TypedTable_Publish          | .NET 10.0 | .NET 10.0 | 5            |  81.10 ns | 15.967 ns | 14.936 ns |  3.18 |    0.82 |         - |          NA |
| Generated_Publish           | .NET 10.0 | .NET 10.0 | 5            |  63.78 ns | 11.850 ns | 11.084 ns |  2.50 |    0.62 |         - |          NA |
| Generated_Publish_Interface | .NET 10.0 | .NET 10.0 | 5            |  95.01 ns | 20.727 ns | 19.388 ns |  3.72 |    1.01 |         - |          NA |
| SourceGen_Publish           | .NET 10.0 | .NET 10.0 | 5            |  65.00 ns | 10.441 ns |  9.256 ns |  2.55 |    0.59 |         - |          NA |
| SourceGen_Publish_Interface | .NET 10.0 | .NET 10.0 | 5            |  79.91 ns | 16.978 ns | 15.881 ns |  3.13 |    0.84 |         - |          NA |
| Direct_Publish              | .NET 11.0 | .NET 11.0 | 5            |  23.74 ns |  5.083 ns |  4.755 ns |  0.93 |    0.25 |         - |          NA |
| Resolve_Publish             | .NET 11.0 | .NET 11.0 | 5            |  78.96 ns | 13.153 ns | 12.303 ns |  3.09 |    0.74 |         - |          NA |
| LibraryTable_Publish        | .NET 11.0 | .NET 11.0 | 5            | 100.04 ns |  4.255 ns |  3.980 ns |  3.92 |    0.73 |         - |          NA |
| TypedTable_Publish          | .NET 11.0 | .NET 11.0 | 5            |  87.06 ns | 14.799 ns | 13.843 ns |  3.41 |    0.82 |         - |          NA |
| Generated_Publish           | .NET 11.0 | .NET 11.0 | 5            |  47.76 ns |  4.046 ns |  3.586 ns |  1.87 |    0.37 |         - |          NA |
| Generated_Publish_Interface | .NET 11.0 | .NET 11.0 | 5            |  84.36 ns | 13.898 ns | 13.000 ns |  3.31 |    0.78 |         - |          NA |
| SourceGen_Publish           | .NET 11.0 | .NET 11.0 | 5            |  86.15 ns | 13.731 ns | 12.844 ns |  3.37 |    0.79 |         - |          NA |
| SourceGen_Publish_Interface | .NET 11.0 | .NET 11.0 | 5            | 107.57 ns | 10.330 ns |  9.663 ns |  4.21 |    0.85 |         - |          NA |
| Container_Publish           | .NET 10.0 | .NET 10.0 | 5            |  96.73 ns | 12.847 ns | 12.017 ns |  3.79 |    0.83 |         - |          NA |
| Container_Publish           | .NET 11.0 | .NET 11.0 | 5            |  89.79 ns | 16.209 ns | 15.162 ns |  3.52 |    0.87 |         - |          NA |

### jit-2: R1_Scope

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.05 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                        | Job       | Runtime   | Mean       | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------ |---------- |---------- |-----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_ScopeSend              | .NET 10.0 | .NET 10.0 |   234.1 ns |  14.24 ns |  13.32 ns |  1.00 |    0.00 | 0.0028 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | .NET 10.0 | .NET 10.0 | 1,227.0 ns |  85.50 ns |  79.98 ns |  5.26 |    0.44 | 0.0122 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | .NET 10.0 | .NET 10.0 |   374.1 ns |  70.56 ns |  66.00 ns |  1.60 |    0.29 | 0.0031 |     472 B |        1.09 |
| Generated_ScopeSend           | .NET 10.0 | .NET 10.0 |   332.6 ns |  76.25 ns |  71.32 ns |  1.43 |    0.31 | 0.0030 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | .NET 10.0 | .NET 10.0 |   346.6 ns |  61.01 ns |  57.06 ns |  1.49 |    0.25 | 0.0035 |     472 B |        1.09 |
| SourceGen_ScopeSend           | .NET 10.0 | .NET 10.0 |   408.4 ns |  39.91 ns |  37.33 ns |  1.75 |    0.18 | 0.0026 |     464 B |        1.07 |
| SourceGen_ScopeSend_Interface | .NET 10.0 | .NET 10.0 |   429.1 ns |  55.51 ns |  51.93 ns |  1.84 |    0.24 | 0.0017 |     464 B |        1.07 |
| Direct_ScopeSend              | .NET 11.0 | .NET 11.0 |   224.6 ns |  29.29 ns |  27.40 ns |  0.96 |    0.13 | 0.0030 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | .NET 11.0 | .NET 11.0 |   972.6 ns | 166.86 ns | 156.08 ns |  4.17 |    0.69 | 0.0139 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | .NET 11.0 | .NET 11.0 |   369.5 ns |  61.28 ns |  57.32 ns |  1.58 |    0.25 | 0.0031 |     472 B |        1.09 |
| Generated_ScopeSend           | .NET 11.0 | .NET 11.0 |   354.5 ns |  28.54 ns |  26.70 ns |  1.52 |    0.14 | 0.0030 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | .NET 11.0 | .NET 11.0 |   339.7 ns |  52.41 ns |  49.03 ns |  1.46 |    0.22 | 0.0030 |     472 B |        1.09 |
| SourceGen_ScopeSend           | .NET 11.0 | .NET 11.0 |   294.2 ns |  57.63 ns |  53.91 ns |  1.26 |    0.23 | 0.0032 |     456 B |        1.06 |
| SourceGen_ScopeSend_Interface | .NET 11.0 | .NET 11.0 |   350.2 ns |  69.46 ns |  64.97 ns |  1.50 |    0.28 | 0.0029 |     456 B |        1.06 |
| Container_ScopeSend           | .NET 10.0 | .NET 10.0 | 2,126.3 ns | 393.76 ns | 368.33 ns |  9.11 |    1.61 | 0.0167 |    2848 B |        6.59 |
| Container_ScopeSend           | .NET 11.0 | .NET 11.0 | 2,062.2 ns | 380.36 ns | 355.79 ns |  8.84 |    1.56 | 0.0140 |    2792 B |        6.46 |

### jit-2: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.05 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                         | Job       | Runtime   | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------- |---------- |---------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                    | .NET 10.0 | .NET 10.0 |  38.42 ns |  2.288 ns |  2.140 ns |  1.00 |    0.00 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                   | .NET 10.0 | .NET 10.0 |  92.04 ns |  3.092 ns |  2.741 ns |  2.40 |    0.15 | 0.0004 |      96 B |        1.00 |
| LibraryTable_Send              | .NET 10.0 | .NET 10.0 | 189.72 ns | 23.269 ns | 21.766 ns |  4.95 |    0.62 | 0.0016 |     240 B |        2.50 |
| TypedTable_Send                | .NET 10.0 | .NET 10.0 | 128.02 ns | 10.627 ns |  9.940 ns |  3.34 |    0.32 | 0.0004 |      96 B |        1.00 |
| Generated_Send                 | .NET 10.0 | .NET 10.0 |  90.02 ns |  9.684 ns |  9.059 ns |  2.35 |    0.27 | 0.0004 |      96 B |        1.00 |
| Generated_Send_Interface       | .NET 10.0 | .NET 10.0 |  98.31 ns |  4.993 ns |  4.426 ns |  2.57 |    0.18 | 0.0004 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | .NET 10.0 | .NET 10.0 | 108.68 ns | 19.658 ns | 18.388 ns |  2.84 |    0.49 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                 | .NET 10.0 | .NET 10.0 | 109.67 ns | 17.132 ns | 16.025 ns |  2.86 |    0.44 | 0.0005 |      88 B |        0.92 |
| SourceGen_Send_Interface       | .NET 10.0 | .NET 10.0 | 104.84 ns | 15.110 ns | 14.134 ns |  2.74 |    0.39 | 0.0005 |      88 B |        0.92 |
| Direct_Send                    | .NET 11.0 | .NET 11.0 |  35.69 ns |  2.764 ns |  2.586 ns |  0.93 |    0.08 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                   | .NET 11.0 | .NET 11.0 |  83.87 ns | 17.043 ns | 15.942 ns |  2.19 |    0.42 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send              | .NET 11.0 | .NET 11.0 | 145.64 ns | 15.759 ns | 14.741 ns |  3.80 |    0.43 | 0.0016 |     240 B |        2.50 |
| TypedTable_Send                | .NET 11.0 | .NET 11.0 |  77.82 ns |  7.599 ns |  5.933 ns |  2.03 |    0.19 | 0.0005 |      96 B |        1.00 |
| Generated_Send                 | .NET 11.0 | .NET 11.0 |  78.61 ns | 12.379 ns | 11.579 ns |  2.05 |    0.32 | 0.0004 |      96 B |        1.00 |
| Generated_Send_Interface       | .NET 11.0 | .NET 11.0 | 115.79 ns |  3.531 ns |  3.303 ns |  3.02 |    0.19 | 0.0004 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | .NET 11.0 | .NET 11.0 | 128.55 ns |  3.855 ns |  3.606 ns |  3.36 |    0.21 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                 | .NET 11.0 | .NET 11.0 |  90.64 ns | 18.899 ns | 17.678 ns |  2.37 |    0.47 | 0.0005 |      80 B |        0.83 |
| SourceGen_Send_Interface       | .NET 11.0 | .NET 11.0 | 113.95 ns | 21.900 ns | 20.485 ns |  2.98 |    0.55 | 0.0004 |      80 B |        0.83 |
| Container_Send                 | .NET 10.0 | .NET 10.0 | 194.71 ns | 15.889 ns | 14.863 ns |  5.08 |    0.47 | 0.0015 |     240 B |        2.50 |
| Container_Send                 | .NET 11.0 | .NET 11.0 | 198.38 ns | 21.756 ns | 20.351 ns |  5.18 |    0.59 | 0.0015 |     240 B |        2.50 |

### jit-2: R1_Send_Pipeline

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.05 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                   | Job       | Runtime   | BehaviorCount | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------- |---------- |---------- |-------------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| **Direct_Send**              | **.NET 10.0** | **.NET 10.0** | **1**             |  **38.91 ns** |  **4.184 ns** |  **3.914 ns** |  **1.00** |    **0.00** | **0.0007** |      **96 B** |        **1.00** |
| LibraryTable_Send        | .NET 10.0 | .NET 10.0 | 1             | 303.90 ns | 55.221 ns | 51.654 ns |  7.89 |    1.54 | 0.0025 |     352 B |        3.67 |
| TypedTable_Send          | .NET 10.0 | .NET 10.0 | 1             | 212.75 ns | 44.779 ns | 41.886 ns |  5.52 |    1.20 | 0.0013 |     208 B |        2.17 |
| Generated_Send           | .NET 10.0 | .NET 10.0 | 1             | 191.89 ns |  7.554 ns |  7.066 ns |  4.98 |    0.54 | 0.0010 |     208 B |        2.17 |
| Generated_Send_Interface | .NET 10.0 | .NET 10.0 | 1             | 193.85 ns | 25.887 ns | 24.215 ns |  5.03 |    0.80 | 0.0012 |     208 B |        2.17 |
| SourceGen_Send           | .NET 10.0 | .NET 10.0 | 1             | 158.68 ns | 30.464 ns | 28.496 ns |  4.12 |    0.83 | 0.0011 |     184 B |        1.92 |
| SourceGen_Send_Interface | .NET 10.0 | .NET 10.0 | 1             | 167.89 ns | 29.382 ns | 27.484 ns |  4.36 |    0.83 | 0.0012 |     184 B |        1.92 |
| Direct_Send              | .NET 11.0 | .NET 11.0 | 1             |  31.69 ns |  2.102 ns |  1.864 ns |  0.82 |    0.10 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send        | .NET 11.0 | .NET 11.0 | 1             | 248.91 ns | 55.614 ns | 52.022 ns |  6.46 |    1.47 | 0.0023 |     344 B |        3.58 |
| TypedTable_Send          | .NET 11.0 | .NET 11.0 | 1             | 178.89 ns | 43.867 ns | 41.033 ns |  4.64 |    1.14 | 0.0008 |     200 B |        2.08 |
| Generated_Send           | .NET 11.0 | .NET 11.0 | 1             | 197.12 ns |  0.914 ns |  0.855 ns |  5.12 |    0.52 | 0.0013 |     200 B |        2.08 |
| Generated_Send_Interface | .NET 11.0 | .NET 11.0 | 1             | 192.43 ns | 24.383 ns | 22.808 ns |  5.00 |    0.77 | 0.0008 |     200 B |        2.08 |
| SourceGen_Send           | .NET 11.0 | .NET 11.0 | 1             | 174.98 ns | 23.517 ns | 21.997 ns |  4.54 |    0.72 | 0.0007 |     168 B |        1.75 |
| SourceGen_Send_Interface | .NET 11.0 | .NET 11.0 | 1             | 170.93 ns |  2.247 ns |  1.876 ns |  4.44 |    0.46 | 0.0007 |     168 B |        1.75 |
| Container_Send           | .NET 10.0 | .NET 10.0 | 1             | 317.61 ns | 53.035 ns | 49.609 ns |  8.25 |    1.51 | 0.0013 |     352 B |        3.67 |
| Container_Send           | .NET 11.0 | .NET 11.0 | 1             | 311.94 ns | 12.094 ns | 11.313 ns |  8.10 |    0.88 | 0.0017 |     344 B |        3.58 |
|                          |           |           |               |           |           |           |       |         |        |           |             |
| **Direct_Send**              | **.NET 10.0** | **.NET 10.0** | **5**             |  **38.22 ns** |  **3.356 ns** |  **3.139 ns** |  **1.00** |    **0.00** | **0.0007** |      **96 B** |        **1.00** |
| LibraryTable_Send        | .NET 10.0 | .NET 10.0 | 5             | 354.84 ns | 46.275 ns | 43.286 ns |  9.34 |    1.33 | 0.0035 |     608 B |        6.33 |
| TypedTable_Send          | .NET 10.0 | .NET 10.0 | 5             | 386.22 ns | 36.188 ns | 33.850 ns | 10.17 |    1.17 | 0.0030 |     464 B |        4.83 |
| Generated_Send           | .NET 10.0 | .NET 10.0 | 5             | 269.54 ns |  9.465 ns |  7.903 ns |  7.10 |    0.59 | 0.0027 |     464 B |        4.83 |
| Generated_Send_Interface | .NET 10.0 | .NET 10.0 | 5             | 281.73 ns | 30.709 ns | 28.726 ns |  7.42 |    0.94 | 0.0027 |     464 B |        4.83 |
| SourceGen_Send           | .NET 10.0 | .NET 10.0 | 5             | 313.83 ns | 28.022 ns | 26.212 ns |  8.26 |    0.93 | 0.0041 |     568 B |        5.92 |
| SourceGen_Send_Interface | .NET 10.0 | .NET 10.0 | 5             | 368.54 ns | 49.587 ns | 46.383 ns |  9.70 |    1.41 | 0.0035 |     568 B |        5.92 |
| Direct_Send              | .NET 11.0 | .NET 11.0 | 5             |  36.30 ns |  2.991 ns |  2.798 ns |  0.96 |    0.10 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send        | .NET 11.0 | .NET 11.0 | 5             | 412.13 ns |  6.168 ns |  5.467 ns | 10.85 |    0.86 | 0.0028 |     568 B |        5.92 |
| TypedTable_Send          | .NET 11.0 | .NET 11.0 | 5             | 247.92 ns | 40.974 ns | 38.327 ns |  6.53 |    1.10 | 0.0023 |     424 B |        4.42 |
| Generated_Send           | .NET 11.0 | .NET 11.0 | 5             | 223.27 ns | 19.140 ns | 16.967 ns |  5.88 |    0.63 | 0.0031 |     424 B |        4.42 |
| Generated_Send_Interface | .NET 11.0 | .NET 11.0 | 5             | 250.54 ns | 31.954 ns | 29.890 ns |  6.60 |    0.92 | 0.0026 |     424 B |        4.42 |
| SourceGen_Send           | .NET 11.0 | .NET 11.0 | 5             | 276.85 ns | 34.922 ns | 32.666 ns |  7.29 |    1.01 | 0.0037 |     520 B |        5.42 |
| SourceGen_Send_Interface | .NET 11.0 | .NET 11.0 | 5             | 319.38 ns | 27.989 ns | 26.181 ns |  8.41 |    0.94 | 0.0034 |     520 B |        5.42 |
| Container_Send           | .NET 10.0 | .NET 10.0 | 5             | 380.06 ns | 34.968 ns | 32.710 ns | 10.01 |    1.14 | 0.0036 |     608 B |        6.33 |
| Container_Send           | .NET 11.0 | .NET 11.0 | 5             | 374.04 ns | 53.039 ns | 49.613 ns |  9.85 |    1.48 | 0.0034 |     568 B |        5.92 |

### jit-3: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 13.98 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  LaunchCount=3
WarmupCount=6

```
| Method                         | Job       | Runtime   | Mean      | Error     | StdDev    | Median    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------- |---------- |---------- |----------:|----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                    | .NET 10.0 | .NET 10.0 |  39.94 ns |  1.643 ns |  3.085 ns |  41.03 ns |  1.00 |    0.00 | 0.0007 |      96 B |        1.00 |
| Resolve_Send                   | .NET 10.0 | .NET 10.0 |  77.50 ns |  5.509 ns | 10.347 ns |  75.31 ns |  1.95 |    0.31 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send              | .NET 10.0 | .NET 10.0 | 146.59 ns |  7.863 ns | 14.575 ns | 139.68 ns |  3.70 |    0.49 | 0.0016 |     240 B |        2.50 |
| TypedTable_Send                | .NET 10.0 | .NET 10.0 |  85.28 ns |  1.655 ns |  3.109 ns |  85.91 ns |  2.15 |    0.20 | 0.0007 |      96 B |        1.00 |
| Generated_Send                 | .NET 10.0 | .NET 10.0 |  78.07 ns |  5.439 ns | 10.349 ns |  74.60 ns |  1.97 |    0.31 | 0.0005 |      96 B |        1.00 |
| Generated_Send_Interface       | .NET 10.0 | .NET 10.0 |  83.97 ns |  6.337 ns | 11.746 ns |  80.57 ns |  2.12 |    0.35 | 0.0006 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | .NET 10.0 | .NET 10.0 |  88.92 ns |  5.705 ns | 10.431 ns |  87.18 ns |  2.24 |    0.33 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                 | .NET 10.0 | .NET 10.0 |  96.47 ns |  7.589 ns | 14.440 ns |  92.93 ns |  2.43 |    0.42 | 0.0003 |      88 B |        0.92 |
| SourceGen_Send_Interface       | .NET 10.0 | .NET 10.0 | 105.95 ns | 10.224 ns | 19.452 ns | 106.72 ns |  2.67 |    0.54 | 0.0003 |      88 B |        0.92 |
| Direct_Send                    | .NET 11.0 | .NET 11.0 |  32.26 ns |  0.842 ns |  1.540 ns |  32.21 ns |  0.81 |    0.08 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                   | .NET 11.0 | .NET 11.0 |  59.51 ns |  1.643 ns |  3.004 ns |  58.35 ns |  1.50 |    0.15 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send              | .NET 11.0 | .NET 11.0 | 144.35 ns | 11.140 ns | 21.196 ns | 135.88 ns |  3.64 |    0.62 | 0.0015 |     240 B |        2.50 |
| TypedTable_Send                | .NET 11.0 | .NET 11.0 |  82.61 ns |  3.627 ns |  6.901 ns |  80.73 ns |  2.08 |    0.25 | 0.0005 |      96 B |        1.00 |
| Generated_Send                 | .NET 11.0 | .NET 11.0 |  69.40 ns |  4.246 ns |  7.656 ns |  68.75 ns |  1.75 |    0.25 | 0.0005 |      96 B |        1.00 |
| Generated_Send_Interface       | .NET 11.0 | .NET 11.0 |  88.00 ns |  8.518 ns | 16.000 ns |  82.99 ns |  2.22 |    0.44 | 0.0006 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | .NET 11.0 | .NET 11.0 |  79.19 ns |  2.882 ns |  5.269 ns |  78.41 ns |  2.00 |    0.22 | 0.0006 |      96 B |        1.00 |
| SourceGen_Send                 | .NET 11.0 | .NET 11.0 |  77.21 ns |  1.697 ns |  3.145 ns |  76.56 ns |  1.95 |    0.19 | 0.0003 |      80 B |        0.83 |
| SourceGen_Send_Interface       | .NET 11.0 | .NET 11.0 |  83.47 ns |  2.213 ns |  3.877 ns |  83.46 ns |  2.10 |    0.21 | 0.0003 |      80 B |        0.83 |
| Container_Send                 | .NET 10.0 | .NET 10.0 | 141.89 ns |  6.806 ns | 12.783 ns | 137.36 ns |  3.58 |    0.45 | 0.0016 |     240 B |        2.50 |
| Container_Send                 | .NET 11.0 | .NET 11.0 | 162.40 ns | 19.220 ns | 35.145 ns | 157.62 ns |  4.09 |    0.95 | 0.0015 |     240 B |        2.50 |

### aot-2: R1_Scope

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 11.97 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                        | Job            | Runtime        | Mean       | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------ |--------------- |--------------- |-----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_ScopeSend              | NativeAOT 10.0 | NativeAOT 10.0 |   358.2 ns |  56.56 ns |  52.91 ns |  1.00 |    0.00 | 0.0032 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | NativeAOT 10.0 | NativeAOT 10.0 | 1,573.9 ns | 261.44 ns | 244.55 ns |  4.50 |    1.00 | 0.0140 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | NativeAOT 10.0 | NativeAOT 10.0 |   692.2 ns |  19.10 ns |  17.87 ns |  1.98 |    0.33 | 0.0034 |     472 B |        1.09 |
| Generated_ScopeSend           | NativeAOT 10.0 | NativeAOT 10.0 |   544.1 ns |  26.22 ns |  24.52 ns |  1.55 |    0.26 | 0.0028 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | NativeAOT 10.0 | NativeAOT 10.0 |   495.5 ns | 122.72 ns | 114.80 ns |  1.42 |    0.40 | 0.0030 |     472 B |        1.09 |
| SourceGen_ScopeSend           | NativeAOT 10.0 | NativeAOT 10.0 |   757.6 ns |  80.73 ns |  75.51 ns |  2.16 |    0.41 | 0.0019 |     480 B |        1.11 |
| SourceGen_ScopeSend_Interface | NativeAOT 10.0 | NativeAOT 10.0 |   665.5 ns | 116.55 ns | 109.02 ns |  1.90 |    0.44 | 0.0018 |     480 B |        1.11 |
| Direct_ScopeSend              | NativeAOT 11.0 | NativeAOT 11.0 |   355.3 ns |   2.42 ns |   2.14 ns |  1.02 |    0.17 | 0.0029 |     432 B |        1.00 |
| LibraryTable_ScopeSend        | NativeAOT 11.0 | NativeAOT 11.0 | 1,539.3 ns | 293.28 ns | 274.33 ns |  4.40 |    1.05 | 0.0114 |    1928 B |        4.46 |
| TypedTable_ScopeSend          | NativeAOT 11.0 | NativeAOT 11.0 |   463.8 ns | 104.26 ns |  97.52 ns |  1.33 |    0.35 | 0.0026 |     472 B |        1.09 |
| Generated_ScopeSend           | NativeAOT 11.0 | NativeAOT 11.0 |   422.3 ns |  69.19 ns |  64.72 ns |  1.21 |    0.27 | 0.0028 |     472 B |        1.09 |
| Generated_ScopeSend_Interface | NativeAOT 11.0 | NativeAOT 11.0 |   465.4 ns |  96.88 ns |  90.62 ns |  1.33 |    0.33 | 0.0020 |     472 B |        1.09 |
| SourceGen_ScopeSend           | NativeAOT 11.0 | NativeAOT 11.0 |   439.9 ns |  30.32 ns |  26.87 ns |  1.26 |    0.22 | 0.0033 |     480 B |        1.11 |
| SourceGen_ScopeSend_Interface | NativeAOT 11.0 | NativeAOT 11.0 |   568.5 ns | 132.21 ns | 123.67 ns |  1.62 |    0.44 | 0.0035 |     480 B |        1.11 |

### aot-2: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 11.97 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                         | Job            | Runtime        | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|------------------------------- |--------------- |--------------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                    | NativeAOT 10.0 | NativeAOT 10.0 |  40.48 ns |  1.577 ns |  1.231 ns |  1.00 |    0.00 | 0.0007 |      96 B |        1.00 |
| Resolve_Send                   | NativeAOT 10.0 | NativeAOT 10.0 | 131.81 ns |  2.193 ns |  1.831 ns |  3.26 |    0.11 | 0.0005 |      96 B |        1.00 |
| LibraryTable_Send              | NativeAOT 10.0 | NativeAOT 10.0 | 219.47 ns | 38.872 ns | 36.360 ns |  5.43 |    0.89 | 0.0010 |     240 B |        2.50 |
| TypedTable_Send                | NativeAOT 10.0 | NativeAOT 10.0 | 147.40 ns | 25.665 ns | 24.007 ns |  3.64 |    0.59 | 0.0005 |      96 B |        1.00 |
| Generated_Send                 | NativeAOT 10.0 | NativeAOT 10.0 | 118.76 ns | 22.867 ns | 21.390 ns |  2.94 |    0.52 | 0.0005 |      96 B |        1.00 |
| Generated_Send_Interface       | NativeAOT 10.0 | NativeAOT 10.0 | 153.35 ns | 29.649 ns | 27.734 ns |  3.79 |    0.68 | 0.0005 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 137.30 ns | 26.887 ns | 25.150 ns |  3.39 |    0.61 |      - |      96 B |        1.00 |
| SourceGen_Send                 | NativeAOT 10.0 | NativeAOT 10.0 | 140.34 ns | 13.057 ns | 11.574 ns |  3.47 |    0.30 |      - |      72 B |        0.75 |
| SourceGen_Send_Interface       | NativeAOT 10.0 | NativeAOT 10.0 | 161.81 ns | 38.383 ns | 35.903 ns |  4.00 |    0.87 |      - |      72 B |        0.75 |
| Direct_Send                    | NativeAOT 11.0 | NativeAOT 11.0 |  30.96 ns |  1.197 ns |  1.120 ns |  0.77 |    0.04 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                   | NativeAOT 11.0 | NativeAOT 11.0 | 115.77 ns | 17.184 ns | 16.074 ns |  2.86 |    0.40 | 0.0004 |      96 B |        1.00 |
| LibraryTable_Send              | NativeAOT 11.0 | NativeAOT 11.0 | 224.16 ns | 41.634 ns | 38.945 ns |  5.54 |    0.95 | 0.0014 |     240 B |        2.50 |
| TypedTable_Send                | NativeAOT 11.0 | NativeAOT 11.0 | 113.21 ns |  5.099 ns |  4.258 ns |  2.80 |    0.13 |      - |      96 B |        1.00 |
| Generated_Send                 | NativeAOT 11.0 | NativeAOT 11.0 | 105.78 ns | 13.645 ns | 12.764 ns |  2.62 |    0.32 | 0.0004 |      96 B |        1.00 |
| Generated_Send_Interface       | NativeAOT 11.0 | NativeAOT 11.0 | 112.11 ns | 12.792 ns | 10.682 ns |  2.77 |    0.27 | 0.0004 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 120.61 ns | 16.320 ns | 13.628 ns |  2.98 |    0.34 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                 | NativeAOT 11.0 | NativeAOT 11.0 | 142.85 ns | 23.711 ns | 22.179 ns |  3.53 |    0.54 |      - |      72 B |        0.75 |
| SourceGen_Send_Interface       | NativeAOT 11.0 | NativeAOT 11.0 | 135.86 ns |  7.665 ns |  5.984 ns |  3.36 |    0.18 | 0.0005 |      72 B |        0.75 |
