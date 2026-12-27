# The core in the library, measured

ADR-002 moves the dispatch core into the library and asks the change that does it to measure the
real layout: the core in another assembly than the mediator that calls it, and a catch at the entry
of `Send`, so that a failure never leaves the call. The spike measured neither. This directory is
that measurement. Like the rest of the project, it does not ship.

## What is here

`LibraryCoreMediator.cs` is the generated mediator of `Prototypes/GeneratedMediator.cs` again,
written by hand, for the same three message types. It calls the library's `TypedDispatch` and
`RequestDispatchState` where the prototype calls the core in `Prototypes/TypedDispatch.cs`. The
frozen-dictionary form of the runtime-type path is not repeated here: that question is R2.

The file also holds two more forms of the path behind `IMediator.Send`. They exist to answer one
question: what does it cost to leave the cast of the request and the conversion of the task to the
library?

## Rows

- `LibraryCore`: the mediator through its typed overload.
- `LibraryCore…Interface`: the same mediator through `IMediator`. Each request type is one type
  test and one call to the library's `SendAs`, which casts the request and, for a call site that
  asks for a base type of the handler's response, converts the task.
- `LibraryCoreInline…Interface`: the mediator casts the request and tests the task itself, and
  calls the library's `Send`.
- `LibraryCoreAs…Interface`: the mediator casts the request, calls `Send`, and leaves the task to
  one helper call. The helper is in this project and stands in for a library method of that shape.

The other rows are those of the [spike](../README.md#rows).

## Where it behaves differently from the prototype

The self-checks in `PrototypeChecks.cs` run against these mediators as they do against every other
shape, and they pin the first row.

| Behavior | Prototype (`Generated`) | `LibraryCore` |
|---|---|---|
| A failure before `Send` has a task to return: a handler or behavior that throws synchronously, a request without a handler, an unknown request type, a null request | Leaves the `Send` call | Arrives through the returned task, as in the library's container and table modes |
| The dispatch core | In the mediator's assembly, internal | In the library's assembly, public |

Everything else is the same: configuration errors are raised as they are, a message type the
mediator does not know is a missing-entry error, "exactly one handler" and "has behaviors" are
established once per container, and the publisher is resolved on the first Publish in a scope.

The library's core also answers a handler or behavior that returns null instead of a task with a
failed task that names the request type. The prototype core has no such check.

## Measurements

- Date: 2026-12-24. One session on one machine: a shared cloud VM (Intel Xeon 2.10 GHz, 4 cores,
  Ubuntu 24.04). The library was the commit that adds this directory; its parent on `main` is ae0a585.
- The VM is noisy, as it was for the spike. Compare rows within a pass, and read a difference as
  real only when it keeps its sign in every pass. Allocated bytes are exact.
- In the passes with three process launches per row, the mean of one row moved from launch to
  launch by a median of 3 to 4 ns on JIT and of 2 ns under Native AOT. Five JIT rows moved by more
  than 8 ns, one of them by 45 ns; under Native AOT the largest movement was 7 ns. A difference of
  that size between two rows is not established by one pass.
- Runtimes: .NET 10.0.16 and .NET 11.0.1, RyuJIT and Native AOT. BenchmarkDotNet 0.16.0-preview.2.
- Competitor: martinothamar/Mediator 3.0.2 (MIT), registered with `ServiceLifetime.Scoped` to match
  ours. The Singleton lifetime that its documentation recommends is not measured here. Its handler
  returns `ValueTask<Pong>`, so its rows are not comparable byte for byte.
- These are microbenchmark numbers, not application-level numbers.

### Passes

Every pass used `--warmupCount 6 --iterationCount 15 --iterationTime 250` on top of the arguments below.
The passes ran in the order of the table.

| Pass | Arguments | Rows |
|---|---|---|
| jit-send | `--filter "*R1_Send.*" --runtimes net10.0 net11.0 --launchCount 3` | Send, three process launches per row |
| jit-rest | `--filter "*R1_Send_Pipeline*" "*R1_Publish*" "*R1_Scope*" --runtimes net10.0 net11.0` | Send through behaviors, Publish, per scope |
| aot | `--filter "*" --anyCategories Aot --runtimes nativeaot10.0 nativeaot11.0` | All rows in category `Aot` |
| jit-all | `--filter "*" --runtimes net10.0 net11.0` | All |
| jit-path | `--filter "*R1_Send.Direct_Send" "*R1_Send.Generated_Send*" "*R1_Send.LibraryCore*" --runtimes net10.0 net11.0 --launchCount 3` | The Send rows of the two hand-written generated mediators, three launches per row |
| aot-path | The same filter, `--runtimes nativeaot10.0 nativeaot11.0 --launchCount 3` | The same rows under Native AOT |

The `LibraryCoreAs…Interface` row was added between jit-all and jit-path. No other measured code
path changed during the session.

Self-checks at the end of the session: 222 of 222 on .NET 10 and on .NET 11; 196 of 196 under Native
AOT 10 and 11, where the library's container mode is skipped.

## What the numbers show

Each line restates rows of the tables below.

- **The gain over container mode is still there.** Send without behaviors: 54 to 66 ns faster
  through the typed overload (1.9 to 2.1 times), 46 to 56 ns faster through `IMediator` (1.7 to 1.8
  times), and 96 B instead of 240 B. Per scope through `IMediator`: 5.1 to 6.1 times faster, 472 B
  instead of about 2800 B. Through one behavior: 1.3 to 1.4 times through `IMediator`. Through five
  behaviors the difference kept its sign in all four measurements and ranged from 13 to 79 ns.
  Container mode has no Native AOT row, so these are JIT numbers.
- **Publish gains only through the typed overload**: 13 to 30 ns faster than container mode.
  Through `IMediator` it was not told apart from container mode: for either handler count, one of
  four measurements went the other way. The prototype's `IMediator` rows sit at the same level, so
  this belongs to the generic entry point of the mediator, not to the core.
- **The real layout costs a few nanoseconds on Send.** Against the prototype: a median of 2.4 ns
  on the typed overload (nine of ten measurements positive, six with intervals apart), and a median
  of 4.9 ns through `IMediator` (nine of ten positive, nine apart). Through behaviors and per scope
  the typed overload was slower in five of six measurements, by a median of 7 to 13 ns, without
  keeping its sign in every pass. On Publish the two were not told apart.
- **The three forms of the path behind `IMediator.Send` were not told apart.** `SendAs` against
  the inline form: from 3.9 ns faster to 10.4 ns slower, a median of 1.0 ns slower, over ten
  measurements, two of which went the other way. The helper form against the inline form: from
  0.2 ns faster to 2.6 ns slower over four. The medians are below the launch-to-launch movement of
  a single row.
- **Allocation is unchanged**: the mediator adds no bytes to a Send without behaviors (96 B is the
  handler's task) and none to Publish. With behaviors the allocation is the prototype's.

## Combined view

Mean, in ns. Several numbers in a cell are the passes, in the order given in the heading; a dash
is a pass that did not run the row. The BenchmarkDotNet tables with error, ratio and allocation
ratio follow below.

### Send, no behaviors (mean ns; passes: jit-send / jit-all / jit-path; aot / aot-path)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Send | 30.2 / 29.2 / 29.1 | 30.0 / 29.6 / 29.4 | 30.3 / 27.7 | 33.7 / 27.6 | 96 / 96 / 96 / 96 |
| Resolve_Send | 57.8 / 59.1 / — | 71.3 / 62.2 / — | 85.1 / — | 88.9 / — | 96 / 96 / 96 / 96 |
| Container_Send | 127.1 / 117.2 / — | 121.1 / 114.8 / — | — | — | 240 / 240 / — / — |
| LibraryTable_Send | 125.2 / 123.8 / — | 123.9 / 116.9 / — | 161.5 / — | 170.7 / — | 240 / 240 / 240 / 240 |
| TypedTable_Send | 73.0 / 71.3 / — | 71.7 / 68.6 / — | 105.4 / — | 104.2 / — | 96 / 96 / 96 / 96 |
| Generated_Send_Interface | 66.8 / 61.4 / 63.9 | 64.8 / 62.3 / 63.0 | 94.6 / 87.2 | 91.6 / 93.3 | 96 / 96 / 96 / 96 |
| GeneratedLookup_Send_Interface | 69.6 / 66.4 / — | 71.4 / 69.0 / — | 100.8 / — | 99.9 / — | 96 / 96 / 96 / 96 |
| Generated_Send | 56.1 / 59.8 / 56.7 | 56.7 / 54.0 / 54.9 | 80.8 / 81.3 | 89.8 / 90.6 | 96 / 96 / 96 / 96 |
| LibraryCore_Send_Interface | 71.4 / 64.2 / 68.6 | 69.8 / 69.1 / 73.0 | 102.1 / 89.5 | 98.2 / 91.9 | 96 / 96 / 96 / 96 |
| LibraryCoreInline_Send_Interface | 67.9 / 68.2 / 67.9 | 68.6 / 65.0 / 64.3 | 91.7 / 88.8 | 98.0 / 92.9 | 96 / 96 / 96 / 96 |
| LibraryCoreAs_Send_Interface | — / — / 67.7 | — / — / 64.5 | — / 91.4 | — / 93.0 | 96 / 96 / 96 / 96 |
| LibraryCore_Send | 61.2 / 62.9 / 58.9 | 58.7 / 56.7 / 58.7 | 83.7 / 82.4 | 90.0 / 87.1 | 96 / 96 / 96 / 96 |
| SourceGen_Send_Interface | 81.0 / 76.0 / — | 76.5 / 70.7 / — | 115.9 / — | 114.0 / — | 88 / 80 / 72 / 72 |
| SourceGen_Send | 69.7 / 65.8 / — | 67.4 / 69.4 / — | 112.9 / — | 108.7 / — | 88 / 80 / 72 / 72 |

### Per scope: create scope, resolve, one Send, dispose (mean ns; passes: jit-rest / jit-all; aot)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_ScopeSend | 226.3 / 164.8 | 176.5 / 159.0 | 232.3 | 216.3 | 432 / 432 / 432 / 432 |
| Container_ScopeSend | 1689.1 / 1568.5 | 1608.6 / 1446.3 | — | — | 2848 / 2792 / — / — |
| LibraryTable_ScopeSend | 958.3 / 737.2 | 800.1 / 726.1 | 1002.7 | 966.7 | 1928 / 1928 / 1928 / 1928 |
| TypedTable_ScopeSend | 359.3 / 239.1 | 295.4 / 228.5 | 347.9 | 349.1 | 472 / 472 / 472 / 472 |
| Generated_ScopeSend_Interface | 319.4 / 248.9 | 273.6 / 227.0 | 346.4 | 356.4 | 472 / 472 / 472 / 472 |
| Generated_ScopeSend | 248.9 / 228.9 | 228.2 / 220.4 | 322.3 | 324.5 | 472 / 472 / 472 / 472 |
| LibraryCore_ScopeSend_Interface | 331.5 / 269.9 | 262.7 / 235.7 | 360.0 | 345.0 | 472 / 472 / 472 / 472 |
| LibraryCore_ScopeSend | 280.0 / 244.4 | 239.3 / 220.4 | 348.6 | 329.2 | 472 / 472 / 472 / 472 |
| SourceGen_ScopeSend_Interface | 316.4 / 255.5 | 310.7 / 226.7 | 429.3 | 417.5 | 464 / 456 / 480 / 480 |
| SourceGen_ScopeSend | 348.1 / 257.3 | 259.2 / 234.5 | 406.2 | 419.4 | 464 / 456 / 480 / 480 |

### Send through 1 behavior (mean ns; passes: jit-rest / jit-all; aot)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Send | 32.4 / 31.2 | 34.3 / 27.7 | 29.1 | 29.2 | 96 / 96 / 96 / 96 |
| Container_Send | 190.8 / 183.1 | 180.8 / 172.5 | — | — | 352 / 344 / — / — |
| LibraryTable_Send | 225.0 / 198.1 | 194.3 / 177.3 | 264.5 | 265.2 | 352 / 344 / 336 / 336 |
| TypedTable_Send | 142.5 / 134.3 | 127.3 / 120.3 | 190.0 | 195.3 | 208 / 200 / 192 / 192 |
| Generated_Send_Interface | 160.4 / 161.3 | 120.2 / 118.1 | 176.7 | 179.5 | 208 / 200 / 192 / 192 |
| Generated_Send | 128.0 / 110.3 | 113.8 / 107.5 | 160.6 | 176.6 | 208 / 200 / 192 / 192 |
| LibraryCore_Send_Interface | 148.6 / 131.2 | 134.0 / 122.9 | 173.7 | 176.3 | 208 / 200 / 192 / 192 |
| LibraryCore_Send | 140.0 / 125.1 | 118.9 / 117.1 | 164.6 | 173.1 | 208 / 200 / 192 / 192 |
| SourceGen_Send_Interface | 133.7 / 136.7 | 133.9 / 117.3 | 171.6 | 182.7 | 184 / 168 / 152 / 152 |
| SourceGen_Send | 139.7 / 114.9 | 128.4 / 107.9 | 175.4 | 175.4 | 184 / 168 / 152 / 152 |

### Send through 5 behaviors (mean ns; passes: jit-rest / jit-all; aot)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Send | 30.3 / 29.0 | 27.8 / 27.7 | 28.6 | 28.4 | 96 / 96 / 96 / 96 |
| Container_Send | 256.9 / 245.4 | 272.6 / 246.5 | — | — | 608 / 568 / — / — |
| LibraryTable_Send | 288.0 / 252.0 | 244.5 / 246.9 | 341.9 | 370.1 | 608 / 568 / 528 / 528 |
| TypedTable_Send | 224.8 / 198.5 | 197.7 / 191.7 | 262.0 | 277.5 | 464 / 424 / 384 / 384 |
| Generated_Send_Interface | 259.5 / 191.0 | 190.0 / 183.7 | 244.6 | 261.3 | 464 / 424 / 384 / 384 |
| Generated_Send | 212.9 / 179.4 | 178.5 / 172.8 | 228.3 | 246.7 | 464 / 424 / 384 / 384 |
| LibraryCore_Send_Interface | 215.0 / 232.7 | 193.7 / 188.9 | 251.2 | 247.9 | 464 / 424 / 384 / 384 |
| LibraryCore_Send | 254.2 / 189.6 | 179.0 / 177.9 | 255.9 | 236.9 | 464 / 424 / 384 / 384 |
| SourceGen_Send_Interface | 239.9 / 224.2 | 227.0 / 211.5 | 280.1 | 293.7 | 568 / 520 / 472 / 472 |
| SourceGen_Send | 221.5 / 207.4 | 209.4 / 201.2 | 282.3 | 292.0 | 568 / 520 / 472 / 472 |

### Publish, 1 handler (mean ns; passes: jit-rest / jit-all; aot)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Publish | 10.8 / 10.3 | 11.6 / 9.9 | 13.8 | 11.9 | 0 / 0 / 0 / 0 |
| Resolve_Publish | 38.5 / 35.3 | 37.5 / 35.8 | 75.5 | 68.0 | 0 / 0 / 0 / 0 |
| Container_Publish | 60.0 / 50.5 | 60.5 / 48.9 | — | — | 0 / 0 / — / — |
| LibraryTable_Publish | 51.0 / 48.2 | 55.4 / 51.9 | 110.0 | 82.2 | 0 / 0 / 0 / 0 |
| TypedTable_Publish | 65.5 / 46.9 | 48.2 / 47.0 | 88.3 | 82.0 | 0 / 0 / 0 / 0 |
| Generated_Publish_Interface | 55.4 / 49.0 | 55.1 / 51.5 | 77.8 | 81.5 | 0 / 0 / 0 / 0 |
| Generated_Publish | 38.1 / 36.5 | 40.3 / 35.8 | 90.4 | 75.2 | 0 / 0 / 0 / 0 |
| LibraryCore_Publish_Interface | 54.1 / 50.5 | 52.1 / 61.3 | 76.7 | 78.1 | 0 / 0 / 0 / 0 |
| LibraryCore_Publish | 37.4 / 36.0 | 42.3 / 35.7 | 73.7 | 74.4 | 0 / 0 / 0 / 0 |
| SourceGen_Publish_Interface | 42.5 / 48.5 | 42.4 / 41.1 | 86.6 | 93.8 | 0 / 0 / 0 / 0 |
| SourceGen_Publish | 38.2 / 39.7 | 36.7 / 37.4 | 81.2 | 87.5 | 0 / 0 / 0 / 0 |

### Publish, 5 handlers (mean ns; passes: jit-rest / jit-all; aot)

| Row | .NET 10 JIT | .NET 11 JIT | AOT 10 | AOT 11 | Allocated, B (JIT 10 / JIT 11 / AOT 10 / AOT 11) |
|---|---:|---:|---:|---:|---|
| Direct_Publish | 19.4 / 18.6 | 21.1 / 18.6 | 24.9 | 23.8 | 0 / 0 / 0 / 0 |
| Resolve_Publish | 46.1 / 45.6 | 45.2 / 44.1 | 75.8 | 78.7 | 0 / 0 / 0 / 0 |
| Container_Publish | 73.6 / 55.7 | 76.6 / 56.1 | — | — | 0 / 0 / — / — |
| LibraryTable_Publish | 56.4 / 56.1 | 67.3 / 55.4 | 103.7 | 98.6 | 0 / 0 / 0 / 0 |
| TypedTable_Publish | 53.5 / 58.9 | 54.2 / 53.0 | 93.0 | 95.6 | 0 / 0 / 0 / 0 |
| Generated_Publish_Interface | 58.6 / 57.3 | 58.8 / 53.6 | 91.7 | 88.4 | 0 / 0 / 0 / 0 |
| Generated_Publish | 43.5 / 41.4 | 46.4 / 40.4 | 76.8 | 86.0 | 0 / 0 / 0 / 0 |
| LibraryCore_Publish_Interface | 58.3 / 79.9 | 60.0 / 53.7 | 89.2 | 86.7 | 0 / 0 / 0 / 0 |
| LibraryCore_Publish | 43.8 / 42.0 | 48.7 / 40.1 | 81.0 | 85.0 | 0 / 0 / 0 / 0 |
| SourceGen_Publish_Interface | 60.2 / 56.6 | 60.0 / 55.1 | 103.2 | 111.3 | 0 / 0 / 0 / 0 |
| SourceGen_Publish | 47.3 / 48.9 | 54.8 / 47.0 | 97.8 | 105.7 | 0 / 0 / 0 / 0 |

## Differences between rows

"Intervals apart" counts the measurements in which the two rows are further apart than the sum of
their BenchmarkDotNet errors (each is half of a 99.9% confidence interval). The ratio is the first
row over the second.

| Difference | Measurements | Positive | Negative | Intervals apart | Min, ns | Median, ns | Max, ns | Ratio |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| LibraryCore typed − Generated typed (Send) | 10 | 9 | 1 | 6 | -3.5 | +2.4 | +5.1 | 0.96 to 1.09 |
| LibraryCore via IMediator − Generated via IMediator (Send) | 10 | 9 | 1 | 9 | -1.4 | +4.9 | +10.1 | 0.98 to 1.16 |
| LibraryCore via IMediator − LibraryCoreInline via IMediator (Send) | 10 | 8 | 2 | 5 | -3.9 | +1.0 | +10.4 | 0.94 to 1.13 |
| LibraryCore via IMediator − LibraryCoreAs via IMediator (Send) | 4 | 2 | 2 | 2 | -1.9 | -0.1 | +8.5 | 0.98 to 1.13 |
| LibraryCoreAs via IMediator − LibraryCoreInline via IMediator (Send) | 4 | 3 | 1 | 1 | -0.2 | +0.1 | +2.6 | 1.00 to 1.03 |
| LibraryCoreAs via IMediator − Generated via IMediator (Send) | 4 | 3 | 1 | 3 | -0.3 | +2.7 | +4.2 | 1.00 to 1.06 |
| LibraryCore via IMediator − typed overload (Send) | 10 | 10 | 0 | 9 | +1.3 | +9.9 | +18.5 | 1.02 to 1.24 |
| LibraryCore typed − Resolve (Send) | 6 | 3 | 3 | 2 | -12.6 | -0.2 | +3.8 | 0.82 to 1.06 |
| Container − LibraryCore typed (Send) | 4 | 4 | 0 | 4 | +54.3 | +60.2 | +65.9 | 1.86 to 2.08 |
| Container − LibraryCore via IMediator (Send) | 4 | 4 | 0 | 4 | +45.7 | +52.1 | +55.8 | 1.66 to 1.82 |
| LibraryTable − LibraryCore via IMediator (Send) | 6 | 6 | 0 | 6 | +47.8 | +56.7 | +72.5 | 1.58 to 1.93 |
| LibraryCore typed − SourceGen typed (Send) | 6 | 0 | 6 | 6 | -29.3 | -10.7 | -2.9 | 0.74 to 0.96 |
| LibraryCore via IMediator − SourceGen via IMediator (Send) | 6 | 0 | 6 | 6 | -15.8 | -10.7 | -1.5 | 0.85 to 0.98 |
| LibraryCore typed − Generated typed (1 behavior) | 6 | 5 | 1 | 3 | -3.5 | +7.3 | +14.8 | 0.98 to 1.13 |
| Container − LibraryCore typed (1 behavior) | 4 | 4 | 0 | 4 | +50.8 | +56.7 | +61.8 | 1.36 to 1.52 |
| Container − LibraryCore via IMediator (1 behavior) | 4 | 4 | 0 | 4 | +42.2 | +48.2 | +51.9 | 1.28 to 1.40 |
| LibraryCore typed − SourceGen typed (1 behavior) | 6 | 3 | 3 | 4 | -10.8 | -1.0 | +10.2 | 0.93 to 1.09 |
| LibraryCore via IMediator − SourceGen via IMediator (1 behavior) | 6 | 4 | 2 | 2 | -6.4 | +1.1 | +14.9 | 0.96 to 1.11 |
| LibraryCore typed − Generated typed (5 behaviors) | 6 | 5 | 1 | 4 | -9.8 | +7.6 | +41.3 | 0.96 to 1.19 |
| Container − LibraryCore typed (5 behaviors) | 4 | 4 | 0 | 3 | +2.7 | +62.2 | +93.6 | 1.01 to 1.52 |
| Container − LibraryCore via IMediator (5 behaviors) | 4 | 4 | 0 | 4 | +12.8 | +49.7 | +78.8 | 1.05 to 1.41 |
| LibraryCore typed − SourceGen typed (5 behaviors) | 6 | 1 | 5 | 5 | -55.0 | -24.8 | +32.7 | 0.81 to 1.15 |
| LibraryCore via IMediator − SourceGen via IMediator (5 behaviors) | 6 | 1 | 5 | 6 | -45.8 | -26.9 | +8.4 | 0.84 to 1.04 |
| LibraryCore typed − Generated typed (Publish, 1 handler) | 6 | 1 | 5 | 0 | -16.6 | -0.7 | +2.0 | 0.82 to 1.05 |
| LibraryCore via IMediator − Generated via IMediator (Publish, 1 handler) | 6 | 2 | 4 | 2 | -3.5 | -1.2 | +9.8 | 0.95 to 1.19 |
| Container − LibraryCore typed (Publish, 1 handler) | 4 | 4 | 0 | 4 | +13.2 | +16.4 | +22.7 | 1.37 to 1.61 |
| Container − LibraryCore via IMediator (Publish, 1 handler) | 4 | 3 | 1 | 2 | -12.4 | +3.0 | +8.4 | 0.80 to 1.16 |
| LibraryCore via IMediator − typed overload (Publish, 1 handler) | 6 | 6 | 0 | 5 | +2.9 | +12.2 | +25.6 | 1.04 to 1.72 |
| LibraryCore typed − SourceGen typed (Publish, 1 handler) | 6 | 1 | 5 | 5 | -13.1 | -2.7 | +5.5 | 0.85 to 1.15 |
| LibraryCore via IMediator − SourceGen via IMediator (Publish, 1 handler) | 6 | 4 | 2 | 5 | -15.8 | +5.9 | +20.3 | 0.83 to 1.49 |
| LibraryCore typed − Generated typed (Publish, 5 handlers) | 6 | 4 | 2 | 1 | -1.0 | +0.4 | +4.2 | 0.99 to 1.05 |
| LibraryCore via IMediator − Generated via IMediator (Publish, 5 handlers) | 6 | 3 | 3 | 0 | -2.4 | -0.1 | +22.6 | 0.97 to 1.40 |
| Container − LibraryCore typed (Publish, 5 handlers) | 4 | 4 | 0 | 4 | +13.7 | +21.9 | +29.8 | 1.33 to 1.68 |
| Container − LibraryCore via IMediator (Publish, 5 handlers) | 4 | 3 | 1 | 2 | -24.3 | +8.8 | +16.6 | 0.70 to 1.28 |
| LibraryCore via IMediator − typed overload (Publish, 5 handlers) | 6 | 6 | 0 | 5 | +1.7 | +12.4 | +37.9 | 1.02 to 1.90 |
| LibraryCore typed − SourceGen typed (Publish, 5 handlers) | 6 | 0 | 6 | 4 | -20.7 | -6.9 | -3.5 | 0.80 to 0.93 |
| LibraryCore via IMediator − SourceGen via IMediator (Publish, 5 handlers) | 6 | 1 | 5 | 3 | -24.5 | -1.7 | +23.4 | 0.78 to 1.41 |
| LibraryCore typed − Generated typed (per scope) | 6 | 5 | 1 | 2 | +0.0 | +13.3 | +31.1 | 1.00 to 1.12 |
| LibraryCore via IMediator − Generated via IMediator (per scope) | 6 | 4 | 2 | 1 | -11.4 | +10.4 | +21.0 | 0.96 to 1.08 |
| Container − LibraryCore typed (per scope) | 4 | 4 | 0 | 4 | +1225.9 | +1346.7 | +1409.1 | 6.03 to 6.72 |
| Container − LibraryCore via IMediator (per scope) | 4 | 4 | 0 | 4 | +1210.6 | +1322.2 | +1357.6 | 5.10 to 6.14 |
| LibraryTable − LibraryCore via IMediator (per scope) | 6 | 6 | 0 | 6 | +467.3 | +579.6 | +642.7 | 2.73 to 3.08 |
| LibraryCore typed − SourceGen typed (per scope) | 6 | 0 | 6 | 4 | -90.2 | -38.7 | -12.9 | 0.78 to 0.95 |
| LibraryCore via IMediator − SourceGen via IMediator (per scope) | 6 | 3 | 3 | 4 | -72.5 | -19.5 | +15.1 | 0.83 to 1.06 |

The same differences, measurement by measurement:

- LibraryCore typed − Generated typed (Send): jit-send net10.0: +5.1; jit-send net11.0: +2.0; aot AOT 10.0: +2.9; aot AOT 11.0: +0.1 (intervals overlap); jit-all net10.0: +3.1 (intervals overlap); jit-all net11.0: +2.7; jit-path net10.0: +2.1 (intervals overlap); jit-path net11.0: +3.8; aot-path AOT 10.0: +1.1 (intervals overlap); aot-path AOT 11.0: -3.5
- LibraryCore via IMediator − Generated via IMediator (Send): jit-send net10.0: +4.6; jit-send net11.0: +5.0; aot AOT 10.0: +7.6; aot AOT 11.0: +6.5; jit-all net10.0: +2.8; jit-all net11.0: +6.9; jit-path net10.0: +4.7; jit-path net11.0: +10.1; aot-path AOT 10.0: +2.3; aot-path AOT 11.0: -1.4 (intervals overlap)
- LibraryCore via IMediator − LibraryCoreInline via IMediator (Send): jit-send net10.0: +3.5; jit-send net11.0: +1.2 (intervals overlap); aot AOT 10.0: +10.4; aot AOT 11.0: +0.2 (intervals overlap); jit-all net10.0: -3.9; jit-all net11.0: +4.2; jit-path net10.0: +0.7 (intervals overlap); jit-path net11.0: +8.7; aot-path AOT 10.0: +0.7 (intervals overlap); aot-path AOT 11.0: -1.0 (intervals overlap)
- LibraryCore via IMediator − LibraryCoreAs via IMediator (Send): jit-path net10.0: +0.9 (intervals overlap); jit-path net11.0: +8.5; aot-path AOT 10.0: -1.9; aot-path AOT 11.0: -1.1 (intervals overlap)
- LibraryCoreAs via IMediator − LibraryCoreInline via IMediator (Send): jit-path net10.0: -0.2 (intervals overlap); jit-path net11.0: +0.2 (intervals overlap); aot-path AOT 10.0: +2.6; aot-path AOT 11.0: +0.1 (intervals overlap)
- LibraryCoreAs via IMediator − Generated via IMediator (Send): jit-path net10.0: +3.8; jit-path net11.0: +1.6; aot-path AOT 10.0: +4.2; aot-path AOT 11.0: -0.3 (intervals overlap)
- LibraryCore via IMediator − typed overload (Send): jit-send net10.0: +10.1; jit-send net11.0: +11.1; aot AOT 10.0: +18.5; aot AOT 11.0: +8.2; jit-all net10.0: +1.3 (intervals overlap); jit-all net11.0: +12.4; jit-path net10.0: +9.7; jit-path net11.0: +14.4; aot-path AOT 10.0: +7.2; aot-path AOT 11.0: +4.8
- LibraryCore typed − Resolve (Send): jit-send net10.0: +3.4; jit-send net11.0: -12.6 (intervals overlap); aot AOT 10.0: -1.4 (intervals overlap); aot AOT 11.0: +1.0 (intervals overlap); jit-all net10.0: +3.8 (intervals overlap); jit-all net11.0: -5.5
- Container − LibraryCore typed (Send): jit-send net10.0: +65.9; jit-send net11.0: +62.4; jit-all net10.0: +54.3; jit-all net11.0: +58.1
- Container − LibraryCore via IMediator (Send): jit-send net10.0: +55.8; jit-send net11.0: +51.3; jit-all net10.0: +53.0; jit-all net11.0: +45.7
- LibraryTable − LibraryCore via IMediator (Send): jit-send net10.0: +53.8; jit-send net11.0: +54.0; aot AOT 10.0: +59.4; aot AOT 11.0: +72.5; jit-all net10.0: +59.5; jit-all net11.0: +47.8
- LibraryCore typed − SourceGen typed (Send): jit-send net10.0: -8.5; jit-send net11.0: -8.7; aot AOT 10.0: -29.3; aot AOT 11.0: -18.7; jit-all net10.0: -2.9; jit-all net11.0: -12.7
- LibraryCore via IMediator − SourceGen via IMediator (Send): jit-send net10.0: -9.7; jit-send net11.0: -6.6; aot AOT 10.0: -13.8; aot AOT 11.0: -15.8; jit-all net10.0: -11.8; jit-all net11.0: -1.5
- LibraryCore typed − Generated typed (1 behavior): jit-rest net10.0: +12.0 (intervals overlap); jit-rest net11.0: +5.1 (intervals overlap); aot AOT 10.0: +4.0; aot AOT 11.0: -3.5 (intervals overlap); jit-all net10.0: +14.8; jit-all net11.0: +9.6
- Container − LibraryCore typed (1 behavior): jit-rest net10.0: +50.8; jit-rest net11.0: +61.8; jit-all net10.0: +58.0; jit-all net11.0: +55.4
- Container − LibraryCore via IMediator (1 behavior): jit-rest net10.0: +42.2; jit-rest net11.0: +46.8; jit-all net10.0: +51.9; jit-all net11.0: +49.6
- LibraryCore typed − SourceGen typed (1 behavior): jit-rest net10.0: +0.3 (intervals overlap); jit-rest net11.0: -9.4; aot AOT 10.0: -10.8; aot AOT 11.0: -2.3 (intervals overlap); jit-all net10.0: +10.2; jit-all net11.0: +9.2
- LibraryCore via IMediator − SourceGen via IMediator (1 behavior): jit-rest net10.0: +14.9 (intervals overlap); jit-rest net11.0: +0.1 (intervals overlap); aot AOT 10.0: +2.1 (intervals overlap); aot AOT 11.0: -6.4; jit-all net10.0: -5.5 (intervals overlap); jit-all net11.0: +5.6
- LibraryCore typed − Generated typed (5 behaviors): jit-rest net10.0: +41.3 (intervals overlap); jit-rest net11.0: +0.5 (intervals overlap); aot AOT 10.0: +27.6; aot AOT 11.0: -9.8; jit-all net10.0: +10.2; jit-all net11.0: +5.1
- Container − LibraryCore typed (5 behaviors): jit-rest net10.0: +2.7 (intervals overlap); jit-rest net11.0: +93.6; jit-all net10.0: +55.8; jit-all net11.0: +68.6
- Container − LibraryCore via IMediator (5 behaviors): jit-rest net10.0: +41.9; jit-rest net11.0: +78.8; jit-all net10.0: +12.8; jit-all net11.0: +57.5
- LibraryCore typed − SourceGen typed (5 behaviors): jit-rest net10.0: +32.7 (intervals overlap); jit-rest net11.0: -30.4; aot AOT 10.0: -26.3; aot AOT 11.0: -55.0; jit-all net10.0: -17.8; jit-all net11.0: -23.4
- LibraryCore via IMediator − SourceGen via IMediator (5 behaviors): jit-rest net10.0: -24.8; jit-rest net11.0: -33.3; aot AOT 10.0: -28.9; aot AOT 11.0: -45.8; jit-all net10.0: +8.4; jit-all net11.0: -22.6
- LibraryCore typed − Generated typed (Publish, 1 handler): jit-rest net10.0: -0.8 (intervals overlap); jit-rest net11.0: +2.0 (intervals overlap); aot AOT 10.0: -16.6 (intervals overlap); aot AOT 11.0: -0.8 (intervals overlap); jit-all net10.0: -0.5 (intervals overlap); jit-all net11.0: -0.1 (intervals overlap)
- LibraryCore via IMediator − Generated via IMediator (Publish, 1 handler): jit-rest net10.0: -1.3 (intervals overlap); jit-rest net11.0: -3.0 (intervals overlap); aot AOT 10.0: -1.1 (intervals overlap); aot AOT 11.0: -3.5 (intervals overlap); jit-all net10.0: +1.5; jit-all net11.0: +9.8
- Container − LibraryCore typed (Publish, 1 handler): jit-rest net10.0: +22.7; jit-rest net11.0: +18.2; jit-all net10.0: +14.6; jit-all net11.0: +13.2
- Container − LibraryCore via IMediator (Publish, 1 handler): jit-rest net10.0: +5.9 (intervals overlap); jit-rest net11.0: +8.4; jit-all net10.0: +0.0 (intervals overlap); jit-all net11.0: -12.4
- LibraryCore via IMediator − typed overload (Publish, 1 handler): jit-rest net10.0: +16.8; jit-rest net11.0: +9.8; aot AOT 10.0: +2.9 (intervals overlap); aot AOT 11.0: +3.7; jit-all net10.0: +14.5; jit-all net11.0: +25.6
- LibraryCore typed − SourceGen typed (Publish, 1 handler): jit-rest net10.0: -0.9 (intervals overlap); jit-rest net11.0: +5.5; aot AOT 10.0: -7.5; aot AOT 11.0: -13.1; jit-all net10.0: -3.7; jit-all net11.0: -1.7
- LibraryCore via IMediator − SourceGen via IMediator (Publish, 1 handler): jit-rest net10.0: +11.6; jit-rest net11.0: +9.7; aot AOT 10.0: -9.9; aot AOT 11.0: -15.8; jit-all net10.0: +2.0 (intervals overlap); jit-all net11.0: +20.3
- LibraryCore typed − Generated typed (Publish, 5 handlers): jit-rest net10.0: +0.2 (intervals overlap); jit-rest net11.0: +2.3 (intervals overlap); aot AOT 10.0: +4.2; aot AOT 11.0: -1.0 (intervals overlap); jit-all net10.0: +0.6 (intervals overlap); jit-all net11.0: -0.2 (intervals overlap)
- LibraryCore via IMediator − Generated via IMediator (Publish, 5 handlers): jit-rest net10.0: -0.3 (intervals overlap); jit-rest net11.0: +1.1 (intervals overlap); aot AOT 10.0: -2.4 (intervals overlap); aot AOT 11.0: -1.7 (intervals overlap); jit-all net10.0: +22.6 (intervals overlap); jit-all net11.0: +0.1 (intervals overlap)
- Container − LibraryCore typed (Publish, 5 handlers): jit-rest net10.0: +29.8; jit-rest net11.0: +27.9; jit-all net10.0: +13.7; jit-all net11.0: +15.9
- Container − LibraryCore via IMediator (Publish, 5 handlers): jit-rest net10.0: +15.3; jit-rest net11.0: +16.6 (intervals overlap); jit-all net10.0: -24.3 (intervals overlap); jit-all net11.0: +2.4
- LibraryCore via IMediator − typed overload (Publish, 5 handlers): jit-rest net10.0: +14.5; jit-rest net11.0: +11.3; aot AOT 10.0: +8.2; aot AOT 11.0: +1.7 (intervals overlap); jit-all net10.0: +37.9; jit-all net11.0: +13.6
- LibraryCore typed − SourceGen typed (Publish, 5 handlers): jit-rest net10.0: -3.5 (intervals overlap); jit-rest net11.0: -6.1 (intervals overlap); aot AOT 10.0: -16.8; aot AOT 11.0: -20.7; jit-all net10.0: -6.9; jit-all net11.0: -6.8
- LibraryCore via IMediator − SourceGen via IMediator (Publish, 5 handlers): jit-rest net10.0: -1.9 (intervals overlap); jit-rest net11.0: -0.1 (intervals overlap); aot AOT 10.0: -14.0; aot AOT 11.0: -24.5; jit-all net10.0: +23.4 (intervals overlap); jit-all net11.0: -1.4
- LibraryCore typed − Generated typed (per scope): jit-rest net10.0: +31.1 (intervals overlap); jit-rest net11.0: +11.1 (intervals overlap); aot AOT 10.0: +26.3; aot AOT 11.0: +4.7 (intervals overlap); jit-all net10.0: +15.5; jit-all net11.0: +0.0 (intervals overlap)
- LibraryCore via IMediator − Generated via IMediator (per scope): jit-rest net10.0: +12.1 (intervals overlap); jit-rest net11.0: -10.9 (intervals overlap); aot AOT 10.0: +13.6 (intervals overlap); aot AOT 11.0: -11.4 (intervals overlap); jit-all net10.0: +21.0; jit-all net11.0: +8.7 (intervals overlap)
- Container − LibraryCore typed (per scope): jit-rest net10.0: +1409.1; jit-rest net11.0: +1369.3; jit-all net10.0: +1324.1; jit-all net11.0: +1225.9
- Container − LibraryCore via IMediator (per scope): jit-rest net10.0: +1357.6; jit-rest net11.0: +1345.9; jit-all net10.0: +1298.6; jit-all net11.0: +1210.6
- LibraryTable − LibraryCore via IMediator (per scope): jit-rest net10.0: +626.8; jit-rest net11.0: +537.4; aot AOT 10.0: +642.7; aot AOT 11.0: +621.7; jit-all net10.0: +467.3; jit-all net11.0: +490.4
- LibraryCore typed − SourceGen typed (per scope): jit-rest net10.0: -68.1; jit-rest net11.0: -19.9 (intervals overlap); aot AOT 10.0: -57.6; aot AOT 11.0: -90.2; jit-all net10.0: -12.9 (intervals overlap); jit-all net11.0: -14.1
- LibraryCore via IMediator − SourceGen via IMediator (per scope): jit-rest net10.0: +15.1 (intervals overlap); jit-rest net11.0: -48.0 (intervals overlap); aot AOT 10.0: -69.3; aot AOT 11.0: -72.5; jit-all net10.0: +14.4; jit-all net11.0: +9.0

## BenchmarkDotNet tables, pass by pass

### jit-send: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  LaunchCount=3
WarmupCount=6

```
| Method                           | Job       | Runtime   | Mean      | Error     | StdDev    | Median    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------------- |---------- |---------- |----------:|----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                      | .NET 10.0 | .NET 10.0 |  30.17 ns |  0.528 ns |  0.979 ns |  30.30 ns |  1.00 |    0.00 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                     | .NET 10.0 | .NET 10.0 |  57.81 ns |  1.536 ns |  2.808 ns |  57.26 ns |  1.92 |    0.11 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send                | .NET 10.0 | .NET 10.0 | 125.15 ns |  1.458 ns |  2.703 ns | 124.83 ns |  4.15 |    0.16 | 0.0015 |     240 B |        2.50 |
| TypedTable_Send                  | .NET 10.0 | .NET 10.0 |  73.00 ns |  0.792 ns |  1.449 ns |  73.10 ns |  2.42 |    0.09 | 0.0006 |      96 B |        1.00 |
| Generated_Send                   | .NET 10.0 | .NET 10.0 |  56.09 ns |  0.782 ns |  1.489 ns |  55.55 ns |  1.86 |    0.08 | 0.0007 |      96 B |        1.00 |
| Generated_Send_Interface         | .NET 10.0 | .NET 10.0 |  66.80 ns |  2.311 ns |  4.108 ns |  64.99 ns |  2.22 |    0.15 | 0.0005 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface   | .NET 10.0 | .NET 10.0 |  69.59 ns |  0.843 ns |  1.476 ns |  69.35 ns |  2.31 |    0.09 | 0.0006 |      96 B |        1.00 |
| LibraryCore_Send                 | .NET 10.0 | .NET 10.0 |  61.24 ns |  1.188 ns |  2.231 ns |  61.42 ns |  2.03 |    0.10 | 0.0005 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | .NET 10.0 | .NET 10.0 |  71.38 ns |  1.935 ns |  3.587 ns |  70.68 ns |  2.37 |    0.14 | 0.0006 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | .NET 10.0 | .NET 10.0 |  67.89 ns |  0.885 ns |  1.595 ns |  67.83 ns |  2.25 |    0.09 | 0.0004 |      96 B |        1.00 |
| SourceGen_Send                   | .NET 10.0 | .NET 10.0 |  69.72 ns |  1.702 ns |  3.069 ns |  68.67 ns |  2.31 |    0.13 | 0.0006 |      88 B |        0.92 |
| SourceGen_Send_Interface         | .NET 10.0 | .NET 10.0 |  81.03 ns |  3.387 ns |  5.933 ns |  78.51 ns |  2.69 |    0.21 | 0.0006 |      88 B |        0.92 |
| Direct_Send                      | .NET 11.0 | .NET 11.0 |  30.00 ns |  0.970 ns |  1.773 ns |  29.59 ns |  1.00 |    0.07 | 0.0007 |      96 B |        1.00 |
| Resolve_Send                     | .NET 11.0 | .NET 11.0 |  71.29 ns | 16.347 ns | 30.703 ns |  56.38 ns |  2.37 |    1.01 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send                | .NET 11.0 | .NET 11.0 | 123.88 ns |  3.132 ns |  5.647 ns | 122.28 ns |  4.11 |    0.23 | 0.0014 |     240 B |        2.50 |
| TypedTable_Send                  | .NET 11.0 | .NET 11.0 |  71.67 ns |  1.760 ns |  3.218 ns |  71.05 ns |  2.38 |    0.13 | 0.0006 |      96 B |        1.00 |
| Generated_Send                   | .NET 11.0 | .NET 11.0 |  56.72 ns |  0.878 ns |  1.627 ns |  56.35 ns |  1.88 |    0.08 | 0.0007 |      96 B |        1.00 |
| Generated_Send_Interface         | .NET 11.0 | .NET 11.0 |  64.85 ns |  0.820 ns |  1.499 ns |  64.49 ns |  2.15 |    0.08 | 0.0005 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface   | .NET 11.0 | .NET 11.0 |  71.42 ns |  1.630 ns |  2.897 ns |  70.72 ns |  2.37 |    0.12 | 0.0006 |      96 B |        1.00 |
| LibraryCore_Send                 | .NET 11.0 | .NET 11.0 |  58.71 ns |  0.772 ns |  1.373 ns |  58.47 ns |  1.95 |    0.08 | 0.0005 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | .NET 11.0 | .NET 11.0 |  69.85 ns |  1.385 ns |  2.498 ns |  69.76 ns |  2.32 |    0.11 | 0.0006 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | .NET 11.0 | .NET 11.0 |  68.63 ns |  0.874 ns |  1.554 ns |  68.45 ns |  2.28 |    0.09 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                   | .NET 11.0 | .NET 11.0 |  67.39 ns |  1.128 ns |  2.062 ns |  67.33 ns |  2.24 |    0.10 | 0.0005 |      80 B |        0.83 |
| SourceGen_Send_Interface         | .NET 11.0 | .NET 11.0 |  76.45 ns |  2.074 ns |  3.687 ns |  74.83 ns |  2.54 |    0.15 | 0.0006 |      80 B |        0.83 |
| Container_Send                   | .NET 10.0 | .NET 10.0 | 127.14 ns |  3.698 ns |  6.669 ns | 125.87 ns |  4.22 |    0.26 | 0.0015 |     240 B |        2.50 |
| Container_Send                   | .NET 11.0 | .NET 11.0 | 121.11 ns |  2.050 ns |  3.800 ns | 120.23 ns |  4.02 |    0.18 | 0.0016 |     240 B |        2.50 |

### jit-rest: R1_Publish

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.69 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                        | Job       | Runtime   | HandlerCount | Mean     | Error     | StdDev    | Ratio | RatioSD | Allocated | Alloc Ratio |
|------------------------------ |---------- |---------- |------------- |---------:|----------:|----------:|------:|--------:|----------:|------------:|
| **Direct_Publish**                | **.NET 10.0** | **.NET 10.0** | **1**            | **10.75 ns** |  **0.255 ns** |  **0.199 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish               | .NET 10.0 | .NET 10.0 | 1            | 38.53 ns |  2.256 ns |  1.761 ns |  3.59 |    0.17 |         - |          NA |
| LibraryTable_Publish          | .NET 10.0 | .NET 10.0 | 1            | 51.04 ns |  1.635 ns |  1.365 ns |  4.75 |    0.15 |         - |          NA |
| TypedTable_Publish            | .NET 10.0 | .NET 10.0 | 1            | 65.55 ns | 18.132 ns | 16.961 ns |  6.10 |    1.53 |         - |          NA |
| Generated_Publish             | .NET 10.0 | .NET 10.0 | 1            | 38.11 ns |  1.114 ns |  0.930 ns |  3.55 |    0.10 |         - |          NA |
| Generated_Publish_Interface   | .NET 10.0 | .NET 10.0 | 1            | 55.43 ns |  4.503 ns |  3.760 ns |  5.16 |    0.35 |         - |          NA |
| LibraryCore_Publish           | .NET 10.0 | .NET 10.0 | 1            | 37.35 ns |  1.232 ns |  1.029 ns |  3.48 |    0.11 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 10.0 | .NET 10.0 | 1            | 54.15 ns |  3.891 ns |  3.639 ns |  5.04 |    0.34 |         - |          NA |
| SourceGen_Publish             | .NET 10.0 | .NET 10.0 | 1            | 38.20 ns |  1.774 ns |  1.481 ns |  3.56 |    0.15 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 10.0 | .NET 10.0 | 1            | 42.54 ns |  1.589 ns |  1.409 ns |  3.96 |    0.14 |         - |          NA |
| Direct_Publish                | .NET 11.0 | .NET 11.0 | 1            | 11.62 ns |  1.106 ns |  1.035 ns |  1.08 |    0.10 |         - |          NA |
| Resolve_Publish               | .NET 11.0 | .NET 11.0 | 1            | 37.52 ns |  0.973 ns |  0.910 ns |  3.49 |    0.10 |         - |          NA |
| LibraryTable_Publish          | .NET 11.0 | .NET 11.0 | 1            | 55.40 ns |  2.417 ns |  2.018 ns |  5.16 |    0.20 |         - |          NA |
| TypedTable_Publish            | .NET 11.0 | .NET 11.0 | 1            | 48.24 ns |  1.027 ns |  0.961 ns |  4.49 |    0.12 |         - |          NA |
| Generated_Publish             | .NET 11.0 | .NET 11.0 | 1            | 40.26 ns |  2.951 ns |  2.761 ns |  3.75 |    0.26 |         - |          NA |
| Generated_Publish_Interface   | .NET 11.0 | .NET 11.0 | 1            | 55.06 ns |  3.006 ns |  2.665 ns |  5.12 |    0.26 |         - |          NA |
| LibraryCore_Publish           | .NET 11.0 | .NET 11.0 | 1            | 42.27 ns |  3.711 ns |  3.098 ns |  3.93 |    0.29 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 11.0 | .NET 11.0 | 1            | 52.09 ns |  0.906 ns |  0.803 ns |  4.85 |    0.11 |         - |          NA |
| SourceGen_Publish             | .NET 11.0 | .NET 11.0 | 1            | 36.74 ns |  0.698 ns |  0.619 ns |  3.42 |    0.08 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 11.0 | .NET 11.0 | 1            | 42.41 ns |  0.727 ns |  0.680 ns |  3.95 |    0.09 |         - |          NA |
| Container_Publish             | .NET 10.0 | .NET 10.0 | 1            | 60.02 ns |  6.690 ns |  6.258 ns |  5.59 |    0.57 |         - |          NA |
| Container_Publish             | .NET 11.0 | .NET 11.0 | 1            | 60.50 ns |  6.752 ns |  6.316 ns |  5.63 |    0.58 |         - |          NA |
|                               |           |           |              |          |           |           |       |         |           |             |
| **Direct_Publish**                | **.NET 10.0** | **.NET 10.0** | **5**            | **19.44 ns** |  **1.355 ns** |  **1.131 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish               | .NET 10.0 | .NET 10.0 | 5            | 46.10 ns |  1.635 ns |  1.530 ns |  2.38 |    0.14 |         - |          NA |
| LibraryTable_Publish          | .NET 10.0 | .NET 10.0 | 5            | 56.39 ns |  3.133 ns |  2.777 ns |  2.91 |    0.20 |         - |          NA |
| TypedTable_Publish            | .NET 10.0 | .NET 10.0 | 5            | 53.49 ns |  0.682 ns |  0.638 ns |  2.76 |    0.15 |         - |          NA |
| Generated_Publish             | .NET 10.0 | .NET 10.0 | 5            | 43.55 ns |  2.091 ns |  1.746 ns |  2.25 |    0.15 |         - |          NA |
| Generated_Publish_Interface   | .NET 10.0 | .NET 10.0 | 5            | 58.59 ns |  5.567 ns |  4.648 ns |  3.02 |    0.28 |         - |          NA |
| LibraryCore_Publish           | .NET 10.0 | .NET 10.0 | 5            | 43.77 ns |  1.386 ns |  1.229 ns |  2.26 |    0.13 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 10.0 | .NET 10.0 | 5            | 58.30 ns |  2.748 ns |  2.570 ns |  3.01 |    0.20 |         - |          NA |
| SourceGen_Publish             | .NET 10.0 | .NET 10.0 | 5            | 47.29 ns |  2.136 ns |  1.668 ns |  2.44 |    0.15 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 10.0 | .NET 10.0 | 5            | 60.24 ns |  4.839 ns |  4.526 ns |  3.11 |    0.28 |         - |          NA |
| Direct_Publish                | .NET 11.0 | .NET 11.0 | 5            | 21.12 ns |  3.063 ns |  2.558 ns |  1.09 |    0.14 |         - |          NA |
| Resolve_Publish               | .NET 11.0 | .NET 11.0 | 5            | 45.18 ns |  3.070 ns |  2.564 ns |  2.33 |    0.18 |         - |          NA |
| LibraryTable_Publish          | .NET 11.0 | .NET 11.0 | 5            | 67.34 ns |  4.201 ns |  3.724 ns |  3.47 |    0.26 |         - |          NA |
| TypedTable_Publish            | .NET 11.0 | .NET 11.0 | 5            | 54.25 ns |  3.339 ns |  3.123 ns |  2.80 |    0.21 |         - |          NA |
| Generated_Publish             | .NET 11.0 | .NET 11.0 | 5            | 46.40 ns |  5.146 ns |  4.562 ns |  2.39 |    0.26 |         - |          NA |
| Generated_Publish_Interface   | .NET 11.0 | .NET 11.0 | 5            | 58.84 ns |  4.362 ns |  3.867 ns |  3.03 |    0.25 |         - |          NA |
| LibraryCore_Publish           | .NET 11.0 | .NET 11.0 | 5            | 48.69 ns |  5.646 ns |  4.715 ns |  2.51 |    0.27 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 11.0 | .NET 11.0 | 5            | 59.95 ns |  5.400 ns |  4.216 ns |  3.09 |    0.26 |         - |          NA |
| SourceGen_Publish             | .NET 11.0 | .NET 11.0 | 5            | 54.83 ns |  2.956 ns |  2.621 ns |  2.83 |    0.20 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 11.0 | .NET 11.0 | 5            | 60.02 ns |  4.421 ns |  4.136 ns |  3.10 |    0.26 |         - |          NA |
| Container_Publish             | .NET 10.0 | .NET 10.0 | 5            | 73.60 ns | 10.797 ns |  9.571 ns |  3.80 |    0.52 |         - |          NA |
| Container_Publish             | .NET 11.0 | .NET 11.0 | 5            | 76.60 ns | 12.895 ns | 12.062 ns |  3.95 |    0.64 |         - |          NA |

### jit-rest: R1_Scope

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.69 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                          | Job       | Runtime   | Mean       | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|-------------------------------- |---------- |---------- |-----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| Direct_ScopeSend                | .NET 10.0 | .NET 10.0 |   226.3 ns |  20.98 ns |  19.62 ns |  1.00 |    0.00 | 0.0025 |     432 B |        1.00 |
| LibraryTable_ScopeSend          | .NET 10.0 | .NET 10.0 |   958.3 ns | 143.79 ns | 134.50 ns |  4.27 |    0.70 | 0.0131 |    1928 B |        4.46 |
| TypedTable_ScopeSend            | .NET 10.0 | .NET 10.0 |   359.3 ns |  56.27 ns |  46.99 ns |  1.60 |    0.25 | 0.0023 |     472 B |        1.09 |
| Generated_ScopeSend             | .NET 10.0 | .NET 10.0 |   248.9 ns |  10.04 ns |   8.38 ns |  1.11 |    0.11 | 0.0034 |     472 B |        1.09 |
| Generated_ScopeSend_Interface   | .NET 10.0 | .NET 10.0 |   319.4 ns |  28.47 ns |  26.63 ns |  1.42 |    0.17 | 0.0031 |     472 B |        1.09 |
| LibraryCore_ScopeSend           | .NET 10.0 | .NET 10.0 |   280.0 ns |  24.61 ns |  20.55 ns |  1.25 |    0.14 | 0.0023 |     472 B |        1.09 |
| LibraryCore_ScopeSend_Interface | .NET 10.0 | .NET 10.0 |   331.5 ns |  54.61 ns |  48.41 ns |  1.48 |    0.25 | 0.0034 |     472 B |        1.09 |
| SourceGen_ScopeSend             | .NET 10.0 | .NET 10.0 |   348.1 ns |  27.22 ns |  25.46 ns |  1.55 |    0.18 | 0.0031 |     464 B |        1.07 |
| SourceGen_ScopeSend_Interface   | .NET 10.0 | .NET 10.0 |   316.4 ns |  50.71 ns |  47.44 ns |  1.41 |    0.24 | 0.0025 |     464 B |        1.07 |
| Direct_ScopeSend                | .NET 11.0 | .NET 11.0 |   176.5 ns |  10.37 ns |   9.19 ns |  0.79 |    0.08 | 0.0029 |     432 B |        1.00 |
| LibraryTable_ScopeSend          | .NET 11.0 | .NET 11.0 |   800.1 ns |  28.82 ns |  24.07 ns |  3.56 |    0.34 | 0.0121 |    1928 B |        4.46 |
| TypedTable_ScopeSend            | .NET 11.0 | .NET 11.0 |   295.4 ns |  61.07 ns |  57.12 ns |  1.32 |    0.27 | 0.0028 |     472 B |        1.09 |
| Generated_ScopeSend             | .NET 11.0 | .NET 11.0 |   228.2 ns |  11.09 ns |   9.83 ns |  1.02 |    0.10 | 0.0027 |     472 B |        1.09 |
| Generated_ScopeSend_Interface   | .NET 11.0 | .NET 11.0 |   273.6 ns |  42.28 ns |  39.55 ns |  1.22 |    0.20 | 0.0027 |     472 B |        1.09 |
| LibraryCore_ScopeSend           | .NET 11.0 | .NET 11.0 |   239.3 ns |  12.87 ns |  11.41 ns |  1.07 |    0.11 | 0.0027 |     472 B |        1.09 |
| LibraryCore_ScopeSend_Interface | .NET 11.0 | .NET 11.0 |   262.7 ns |  16.25 ns |  14.41 ns |  1.17 |    0.12 | 0.0030 |     472 B |        1.09 |
| SourceGen_ScopeSend             | .NET 11.0 | .NET 11.0 |   259.2 ns |  14.79 ns |  11.55 ns |  1.15 |    0.12 | 0.0029 |     456 B |        1.06 |
| SourceGen_ScopeSend_Interface   | .NET 11.0 | .NET 11.0 |   310.7 ns |  48.51 ns |  45.38 ns |  1.38 |    0.23 | 0.0029 |     456 B |        1.06 |
| Container_ScopeSend             | .NET 10.0 | .NET 10.0 | 1,689.1 ns | 122.34 ns | 114.44 ns |  7.52 |    0.85 | 0.0185 |    2848 B |        6.59 |
| Container_ScopeSend             | .NET 11.0 | .NET 11.0 | 1,608.6 ns |  66.95 ns |  62.62 ns |  7.16 |    0.71 | 0.0177 |    2792 B |        6.46 |

### jit-rest: R1_Send_Pipeline

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.69 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                     | Job       | Runtime   | BehaviorCount | Mean      | Error     | StdDev    | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------- |---------- |---------- |-------------- |----------:|----------:|----------:|------:|--------:|-------:|----------:|------------:|
| **Direct_Send**                | **.NET 10.0** | **.NET 10.0** | **1**             |  **32.42 ns** |  **1.160 ns** |  **0.969 ns** |  **1.00** |    **0.00** | **0.0006** |      **96 B** |        **1.00** |
| LibraryTable_Send          | .NET 10.0 | .NET 10.0 | 1             | 224.98 ns | 39.244 ns | 36.709 ns |  6.95 |    1.12 | 0.0024 |     352 B |        3.67 |
| TypedTable_Send            | .NET 10.0 | .NET 10.0 | 1             | 142.53 ns |  7.662 ns |  6.398 ns |  4.40 |    0.23 | 0.0011 |     208 B |        2.17 |
| Generated_Send             | .NET 10.0 | .NET 10.0 | 1             | 127.97 ns |  5.597 ns |  4.674 ns |  3.95 |    0.18 | 0.0015 |     208 B |        2.17 |
| Generated_Send_Interface   | .NET 10.0 | .NET 10.0 | 1             | 160.42 ns | 22.791 ns | 21.318 ns |  4.95 |    0.65 | 0.0012 |     208 B |        2.17 |
| LibraryCore_Send           | .NET 10.0 | .NET 10.0 | 1             | 139.98 ns |  7.592 ns |  6.730 ns |  4.32 |    0.23 | 0.0011 |     208 B |        2.17 |
| LibraryCore_Send_Interface | .NET 10.0 | .NET 10.0 | 1             | 148.61 ns | 14.221 ns | 12.607 ns |  4.59 |    0.40 | 0.0012 |     208 B |        2.17 |
| SourceGen_Send             | .NET 10.0 | .NET 10.0 | 1             | 139.69 ns | 21.327 ns | 19.949 ns |  4.31 |    0.61 | 0.0010 |     184 B |        1.92 |
| SourceGen_Send_Interface   | .NET 10.0 | .NET 10.0 | 1             | 133.70 ns |  2.901 ns |  2.571 ns |  4.13 |    0.14 | 0.0011 |     184 B |        1.92 |
| Direct_Send                | .NET 11.0 | .NET 11.0 | 1             |  34.29 ns |  3.816 ns |  3.569 ns |  1.06 |    0.11 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send          | .NET 11.0 | .NET 11.0 | 1             | 194.31 ns |  7.663 ns |  6.399 ns |  6.00 |    0.25 | 0.0024 |     344 B |        3.58 |
| TypedTable_Send            | .NET 11.0 | .NET 11.0 | 1             | 127.31 ns |  4.476 ns |  3.968 ns |  3.93 |    0.16 | 0.0010 |     200 B |        2.08 |
| Generated_Send             | .NET 11.0 | .NET 11.0 | 1             | 113.85 ns |  6.115 ns |  5.720 ns |  3.51 |    0.20 | 0.0013 |     200 B |        2.08 |
| Generated_Send_Interface   | .NET 11.0 | .NET 11.0 | 1             | 120.25 ns |  2.753 ns |  2.440 ns |  3.71 |    0.13 | 0.0014 |     200 B |        2.08 |
| LibraryCore_Send           | .NET 11.0 | .NET 11.0 | 1             | 118.94 ns |  1.757 ns |  1.558 ns |  3.67 |    0.11 | 0.0014 |     200 B |        2.08 |
| LibraryCore_Send_Interface | .NET 11.0 | .NET 11.0 | 1             | 134.02 ns | 12.770 ns | 10.663 ns |  4.14 |    0.34 | 0.0010 |     200 B |        2.08 |
| SourceGen_Send             | .NET 11.0 | .NET 11.0 | 1             | 128.38 ns |  2.949 ns |  2.614 ns |  3.96 |    0.14 | 0.0010 |     168 B |        1.75 |
| SourceGen_Send_Interface   | .NET 11.0 | .NET 11.0 | 1             | 133.90 ns |  2.889 ns |  2.702 ns |  4.13 |    0.14 | 0.0010 |     168 B |        1.75 |
| Container_Send             | .NET 10.0 | .NET 10.0 | 1             | 190.79 ns |  5.742 ns |  5.090 ns |  5.89 |    0.22 | 0.0023 |     352 B |        3.67 |
| Container_Send             | .NET 11.0 | .NET 11.0 | 1             | 180.78 ns |  6.164 ns |  5.464 ns |  5.58 |    0.23 | 0.0021 |     344 B |        3.58 |
|                            |           |           |               |           |           |           |       |         |        |           |             |
| **Direct_Send**                | **.NET 10.0** | **.NET 10.0** | **5**             |  **30.30 ns** |  **1.238 ns** |  **1.158 ns** |  **1.00** |    **0.00** | **0.0007** |      **96 B** |        **1.00** |
| LibraryTable_Send          | .NET 10.0 | .NET 10.0 | 5             | 288.00 ns | 24.962 ns | 20.844 ns |  9.52 |    0.75 | 0.0043 |     608 B |        6.33 |
| TypedTable_Send            | .NET 10.0 | .NET 10.0 | 5             | 224.82 ns |  6.799 ns |  6.027 ns |  7.43 |    0.33 | 0.0027 |     464 B |        4.83 |
| Generated_Send             | .NET 10.0 | .NET 10.0 | 5             | 212.87 ns | 11.751 ns | 10.417 ns |  7.04 |    0.42 | 0.0032 |     464 B |        4.83 |
| Generated_Send_Interface   | .NET 10.0 | .NET 10.0 | 5             | 259.52 ns | 34.579 ns | 32.345 ns |  8.58 |    1.08 | 0.0027 |     464 B |        4.83 |
| LibraryCore_Send           | .NET 10.0 | .NET 10.0 | 5             | 254.20 ns | 40.805 ns | 38.169 ns |  8.40 |    1.26 | 0.0026 |     464 B |        4.83 |
| LibraryCore_Send_Interface | .NET 10.0 | .NET 10.0 | 5             | 215.03 ns | 10.189 ns |  9.032 ns |  7.11 |    0.39 | 0.0034 |     464 B |        4.83 |
| SourceGen_Send             | .NET 10.0 | .NET 10.0 | 5             | 221.50 ns |  4.147 ns |  3.879 ns |  7.32 |    0.30 | 0.0035 |     568 B |        5.92 |
| SourceGen_Send_Interface   | .NET 10.0 | .NET 10.0 | 5             | 239.87 ns |  9.567 ns |  7.988 ns |  7.93 |    0.39 | 0.0036 |     568 B |        5.92 |
| Direct_Send                | .NET 11.0 | .NET 11.0 | 5             |  27.80 ns |  0.378 ns |  0.315 ns |  0.92 |    0.04 | 0.0006 |      96 B |        1.00 |
| LibraryTable_Send          | .NET 11.0 | .NET 11.0 | 5             | 244.50 ns |  3.623 ns |  3.212 ns |  8.08 |    0.31 | 0.0040 |     568 B |        5.92 |
| TypedTable_Send            | .NET 11.0 | .NET 11.0 | 5             | 197.66 ns |  5.349 ns |  4.741 ns |  6.53 |    0.28 | 0.0030 |     424 B |        4.42 |
| Generated_Send             | .NET 11.0 | .NET 11.0 | 5             | 178.49 ns |  4.035 ns |  3.577 ns |  5.90 |    0.25 | 0.0028 |     424 B |        4.42 |
| Generated_Send_Interface   | .NET 11.0 | .NET 11.0 | 5             | 189.96 ns |  4.564 ns |  4.269 ns |  6.28 |    0.27 | 0.0030 |     424 B |        4.42 |
| LibraryCore_Send           | .NET 11.0 | .NET 11.0 | 5             | 179.00 ns |  2.154 ns |  1.909 ns |  5.92 |    0.23 | 0.0029 |     424 B |        4.42 |
| LibraryCore_Send_Interface | .NET 11.0 | .NET 11.0 | 5             | 193.73 ns |  3.843 ns |  3.209 ns |  6.40 |    0.26 | 0.0030 |     424 B |        4.42 |
| SourceGen_Send             | .NET 11.0 | .NET 11.0 | 5             | 209.44 ns |  3.213 ns |  2.848 ns |  6.92 |    0.27 | 0.0036 |     520 B |        5.42 |
| SourceGen_Send_Interface   | .NET 11.0 | .NET 11.0 | 5             | 227.01 ns |  8.273 ns |  6.908 ns |  7.50 |    0.35 | 0.0036 |     520 B |        5.42 |
| Container_Send             | .NET 10.0 | .NET 10.0 | 5             | 256.93 ns |  5.377 ns |  4.198 ns |  8.49 |    0.34 | 0.0041 |     608 B |        6.33 |
| Container_Send             | .NET 11.0 | .NET 11.0 | 5             | 272.56 ns | 26.176 ns | 24.485 ns |  9.01 |    0.85 | 0.0041 |     568 B |        5.92 |

### aot: R1_Publish

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.68 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                        | Job            | Runtime        | HandlerCount | Mean      | Error     | StdDev    | Ratio | RatioSD | Allocated | Alloc Ratio |
|------------------------------ |--------------- |--------------- |------------- |----------:|----------:|----------:|------:|--------:|----------:|------------:|
| **Direct_Publish**                | **NativeAOT 10.0** | **NativeAOT 10.0** | **1**            |  **13.76 ns** |  **1.678 ns** |  **1.569 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish               | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  75.49 ns | 11.813 ns | 11.050 ns |  5.55 |    0.96 |         - |          NA |
| LibraryTable_Publish          | NativeAOT 10.0 | NativeAOT 10.0 | 1            | 110.04 ns | 21.334 ns | 19.956 ns |  8.08 |    1.63 |         - |          NA |
| TypedTable_Publish            | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  88.31 ns |  3.119 ns |  2.605 ns |  6.49 |    0.67 |         - |          NA |
| Generated_Publish             | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  90.37 ns | 22.041 ns | 20.617 ns |  6.64 |    1.61 |         - |          NA |
| Generated_Publish_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  77.80 ns |  2.660 ns |  2.358 ns |  5.71 |    0.59 |         - |          NA |
| LibraryCore_Publish           | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  73.74 ns |  4.521 ns |  3.775 ns |  5.42 |    0.60 |         - |          NA |
| LibraryCore_Publish_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  76.68 ns |  2.515 ns |  2.352 ns |  5.63 |    0.58 |         - |          NA |
| SourceGen_Publish             | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  81.22 ns |  0.408 ns |  0.341 ns |  5.97 |    0.59 |         - |          NA |
| SourceGen_Publish_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 1            |  86.58 ns |  0.435 ns |  0.340 ns |  6.36 |    0.63 |         - |          NA |
| Direct_Publish                | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  11.87 ns |  0.073 ns |  0.068 ns |  0.87 |    0.09 |         - |          NA |
| Resolve_Publish               | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  68.00 ns |  0.912 ns |  0.762 ns |  5.00 |    0.50 |         - |          NA |
| LibraryTable_Publish          | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  82.22 ns |  1.207 ns |  1.129 ns |  6.04 |    0.60 |         - |          NA |
| TypedTable_Publish            | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  81.97 ns |  1.010 ns |  0.945 ns |  6.02 |    0.60 |         - |          NA |
| Generated_Publish             | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  75.24 ns |  0.685 ns |  0.607 ns |  5.53 |    0.55 |         - |          NA |
| Generated_Publish_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  81.53 ns |  2.867 ns |  2.542 ns |  5.99 |    0.62 |         - |          NA |
| LibraryCore_Publish           | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  74.39 ns |  1.255 ns |  1.174 ns |  5.46 |    0.55 |         - |          NA |
| LibraryCore_Publish_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  78.06 ns |  0.633 ns |  0.494 ns |  5.73 |    0.57 |         - |          NA |
| SourceGen_Publish             | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  87.49 ns |  0.814 ns |  0.679 ns |  6.43 |    0.64 |         - |          NA |
| SourceGen_Publish_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 1            |  93.84 ns |  0.535 ns |  0.474 ns |  6.89 |    0.68 |         - |          NA |
|                               |                |                |              |           |           |           |       |         |           |             |
| **Direct_Publish**                | **NativeAOT 10.0** | **NativeAOT 10.0** | **5**            |  **24.90 ns** |  **0.431 ns** |  **0.403 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish               | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  75.82 ns |  3.079 ns |  2.729 ns |  3.05 |    0.12 |         - |          NA |
| LibraryTable_Publish          | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 103.73 ns |  1.965 ns |  1.838 ns |  4.17 |    0.10 |         - |          NA |
| TypedTable_Publish            | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  93.02 ns |  1.341 ns |  1.255 ns |  3.74 |    0.08 |         - |          NA |
| Generated_Publish             | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  76.79 ns |  0.449 ns |  0.398 ns |  3.08 |    0.05 |         - |          NA |
| Generated_Publish_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  91.67 ns |  2.871 ns |  2.545 ns |  3.68 |    0.11 |         - |          NA |
| LibraryCore_Publish           | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  81.00 ns |  1.987 ns |  1.859 ns |  3.25 |    0.09 |         - |          NA |
| LibraryCore_Publish_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  89.25 ns |  2.139 ns |  2.001 ns |  3.59 |    0.10 |         - |          NA |
| SourceGen_Publish             | NativeAOT 10.0 | NativeAOT 10.0 | 5            |  97.78 ns |  0.975 ns |  0.864 ns |  3.93 |    0.07 |         - |          NA |
| SourceGen_Publish_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 5            | 103.21 ns |  1.282 ns |  1.136 ns |  4.15 |    0.08 |         - |          NA |
| Direct_Publish                | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  23.75 ns |  0.462 ns |  0.386 ns |  0.95 |    0.02 |         - |          NA |
| Resolve_Publish               | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  78.69 ns |  3.450 ns |  3.058 ns |  3.16 |    0.13 |         - |          NA |
| LibraryTable_Publish          | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  98.56 ns |  0.665 ns |  0.622 ns |  3.96 |    0.07 |         - |          NA |
| TypedTable_Publish            | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  95.63 ns |  3.234 ns |  3.025 ns |  3.84 |    0.13 |         - |          NA |
| Generated_Publish             | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  85.99 ns |  2.929 ns |  2.740 ns |  3.45 |    0.12 |         - |          NA |
| Generated_Publish_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  88.42 ns |  1.422 ns |  1.261 ns |  3.55 |    0.07 |         - |          NA |
| LibraryCore_Publish           | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  84.98 ns |  2.740 ns |  2.563 ns |  3.41 |    0.11 |         - |          NA |
| LibraryCore_Publish_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 5            |  86.72 ns |  1.211 ns |  1.133 ns |  3.48 |    0.07 |         - |          NA |
| SourceGen_Publish             | NativeAOT 11.0 | NativeAOT 11.0 | 5            | 105.69 ns |  1.556 ns |  1.380 ns |  4.25 |    0.09 |         - |          NA |
| SourceGen_Publish_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 5            | 111.27 ns |  1.337 ns |  1.185 ns |  4.47 |    0.08 |         - |          NA |

### aot: R1_Scope

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.68 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                          | Job            | Runtime        | Mean       | Error    | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|-------------------------------- |--------------- |--------------- |-----------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct_ScopeSend                | NativeAOT 10.0 | NativeAOT 10.0 |   232.3 ns |  6.13 ns |  5.74 ns |  1.00 |    0.00 | 0.0027 |     432 B |        1.00 |
| LibraryTable_ScopeSend          | NativeAOT 10.0 | NativeAOT 10.0 | 1,002.7 ns | 20.39 ns | 19.08 ns |  4.32 |    0.13 | 0.0117 |    1928 B |        4.46 |
| TypedTable_ScopeSend            | NativeAOT 10.0 | NativeAOT 10.0 |   347.9 ns |  4.68 ns |  4.14 ns |  1.50 |    0.04 | 0.0027 |     472 B |        1.09 |
| Generated_ScopeSend             | NativeAOT 10.0 | NativeAOT 10.0 |   322.3 ns |  7.28 ns |  6.45 ns |  1.39 |    0.04 | 0.0027 |     472 B |        1.09 |
| Generated_ScopeSend_Interface   | NativeAOT 10.0 | NativeAOT 10.0 |   346.4 ns |  8.13 ns |  7.61 ns |  1.49 |    0.05 | 0.0027 |     472 B |        1.09 |
| LibraryCore_ScopeSend           | NativeAOT 10.0 | NativeAOT 10.0 |   348.6 ns |  9.30 ns |  8.24 ns |  1.50 |    0.05 | 0.0028 |     472 B |        1.09 |
| LibraryCore_ScopeSend_Interface | NativeAOT 10.0 | NativeAOT 10.0 |   360.0 ns |  9.95 ns |  8.31 ns |  1.55 |    0.05 | 0.0028 |     472 B |        1.09 |
| SourceGen_ScopeSend             | NativeAOT 10.0 | NativeAOT 10.0 |   406.2 ns |  7.15 ns |  6.69 ns |  1.75 |    0.05 | 0.0019 |     480 B |        1.11 |
| SourceGen_ScopeSend_Interface   | NativeAOT 10.0 | NativeAOT 10.0 |   429.3 ns |  8.30 ns |  6.93 ns |  1.85 |    0.05 | 0.0034 |     480 B |        1.11 |
| Direct_ScopeSend                | NativeAOT 11.0 | NativeAOT 11.0 |   216.3 ns |  9.87 ns |  9.23 ns |  0.93 |    0.04 | 0.0026 |     432 B |        1.00 |
| LibraryTable_ScopeSend          | NativeAOT 11.0 | NativeAOT 11.0 |   966.7 ns | 12.61 ns | 11.80 ns |  4.16 |    0.11 | 0.0115 |    1928 B |        4.46 |
| TypedTable_ScopeSend            | NativeAOT 11.0 | NativeAOT 11.0 |   349.1 ns |  6.47 ns |  5.73 ns |  1.50 |    0.04 | 0.0028 |     472 B |        1.09 |
| Generated_ScopeSend             | NativeAOT 11.0 | NativeAOT 11.0 |   324.5 ns | 11.24 ns | 10.51 ns |  1.40 |    0.05 | 0.0025 |     472 B |        1.09 |
| Generated_ScopeSend_Interface   | NativeAOT 11.0 | NativeAOT 11.0 |   356.4 ns |  9.59 ns |  8.50 ns |  1.53 |    0.05 | 0.0027 |     472 B |        1.09 |
| LibraryCore_ScopeSend           | NativeAOT 11.0 | NativeAOT 11.0 |   329.2 ns |  5.13 ns |  4.29 ns |  1.42 |    0.04 | 0.0025 |     472 B |        1.09 |
| LibraryCore_ScopeSend_Interface | NativeAOT 11.0 | NativeAOT 11.0 |   345.0 ns |  7.44 ns |  6.21 ns |  1.49 |    0.04 | 0.0027 |     472 B |        1.09 |
| SourceGen_ScopeSend             | NativeAOT 11.0 | NativeAOT 11.0 |   419.4 ns | 16.96 ns | 15.86 ns |  1.81 |    0.08 | 0.0033 |     480 B |        1.11 |
| SourceGen_ScopeSend_Interface   | NativeAOT 11.0 | NativeAOT 11.0 |   417.5 ns |  7.93 ns |  7.42 ns |  1.80 |    0.05 | 0.0033 |     480 B |        1.11 |

### aot: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.68 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                           | Job            | Runtime        | Mean      | Error    | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------------- |--------------- |--------------- |----------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                      | NativeAOT 10.0 | NativeAOT 10.0 |  30.27 ns | 0.533 ns | 0.499 ns |  1.00 |    0.00 | 0.0007 |      96 B |        1.00 |
| Resolve_Send                     | NativeAOT 10.0 | NativeAOT 10.0 |  85.06 ns | 2.790 ns | 2.609 ns |  2.81 |    0.09 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send                | NativeAOT 10.0 | NativeAOT 10.0 | 161.52 ns | 3.585 ns | 2.994 ns |  5.34 |    0.13 | 0.0013 |     240 B |        2.50 |
| TypedTable_Send                  | NativeAOT 10.0 | NativeAOT 10.0 | 105.38 ns | 1.870 ns | 1.749 ns |  3.48 |    0.08 | 0.0004 |      96 B |        1.00 |
| Generated_Send                   | NativeAOT 10.0 | NativeAOT 10.0 |  80.80 ns | 0.722 ns | 0.603 ns |  2.67 |    0.05 | 0.0006 |      96 B |        1.00 |
| Generated_Send_Interface         | NativeAOT 10.0 | NativeAOT 10.0 |  94.57 ns | 1.941 ns | 1.720 ns |  3.13 |    0.07 | 0.0004 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 100.85 ns | 2.245 ns | 2.100 ns |  3.33 |    0.09 | 0.0004 |      96 B |        1.00 |
| LibraryCore_Send                 | NativeAOT 10.0 | NativeAOT 10.0 |  83.65 ns | 0.910 ns | 0.851 ns |  2.76 |    0.05 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | NativeAOT 10.0 | NativeAOT 10.0 | 102.13 ns | 2.106 ns | 1.970 ns |  3.38 |    0.08 | 0.0004 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 |  91.71 ns | 1.056 ns | 0.988 ns |  3.03 |    0.06 | 0.0004 |      96 B |        1.00 |
| SourceGen_Send                   | NativeAOT 10.0 | NativeAOT 10.0 | 112.94 ns | 2.919 ns | 2.587 ns |  3.73 |    0.10 | 0.0004 |      72 B |        0.75 |
| SourceGen_Send_Interface         | NativeAOT 10.0 | NativeAOT 10.0 | 115.93 ns | 1.622 ns | 1.354 ns |  3.83 |    0.07 | 0.0005 |      72 B |        0.75 |
| Direct_Send                      | NativeAOT 11.0 | NativeAOT 11.0 |  33.72 ns | 4.035 ns | 3.775 ns |  1.11 |    0.12 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                     | NativeAOT 11.0 | NativeAOT 11.0 |  88.90 ns | 2.699 ns | 2.525 ns |  2.94 |    0.09 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send                | NativeAOT 11.0 | NativeAOT 11.0 | 170.69 ns | 3.823 ns | 3.576 ns |  5.64 |    0.15 | 0.0014 |     240 B |        2.50 |
| TypedTable_Send                  | NativeAOT 11.0 | NativeAOT 11.0 | 104.19 ns | 1.419 ns | 1.327 ns |  3.44 |    0.07 | 0.0004 |      96 B |        1.00 |
| Generated_Send                   | NativeAOT 11.0 | NativeAOT 11.0 |  89.85 ns | 2.898 ns | 2.710 ns |  2.97 |    0.10 | 0.0004 |      96 B |        1.00 |
| Generated_Send_Interface         | NativeAOT 11.0 | NativeAOT 11.0 |  91.64 ns | 0.867 ns | 0.724 ns |  3.03 |    0.05 | 0.0004 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface   | NativeAOT 11.0 | NativeAOT 11.0 |  99.87 ns | 1.394 ns | 1.304 ns |  3.30 |    0.07 | 0.0004 |      96 B |        1.00 |
| LibraryCore_Send                 | NativeAOT 11.0 | NativeAOT 11.0 |  89.95 ns | 1.468 ns | 1.301 ns |  2.97 |    0.06 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | NativeAOT 11.0 | NativeAOT 11.0 |  98.17 ns | 1.830 ns | 1.712 ns |  3.24 |    0.08 | 0.0004 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 |  98.02 ns | 1.174 ns | 1.098 ns |  3.24 |    0.06 | 0.0004 |      96 B |        1.00 |
| SourceGen_Send                   | NativeAOT 11.0 | NativeAOT 11.0 | 108.66 ns | 1.726 ns | 1.614 ns |  3.59 |    0.08 | 0.0004 |      72 B |        0.75 |
| SourceGen_Send_Interface         | NativeAOT 11.0 | NativeAOT 11.0 | 113.95 ns | 1.460 ns | 1.366 ns |  3.77 |    0.07 | 0.0004 |      72 B |        0.75 |

### aot: R1_Send_Pipeline

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.68 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                     | Job            | Runtime        | BehaviorCount | Mean      | Error    | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------- |--------------- |--------------- |-------------- |----------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| **Direct_Send**                | **NativeAOT 10.0** | **NativeAOT 10.0** | **1**             |  **29.07 ns** | **0.654 ns** | **0.612 ns** |  **1.00** |    **0.00** | **0.0006** |      **96 B** |        **1.00** |
| LibraryTable_Send          | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 264.51 ns | 5.103 ns | 4.524 ns |  9.10 |    0.24 | 0.0021 |     336 B |        3.50 |
| TypedTable_Send            | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 189.97 ns | 1.488 ns | 1.319 ns |  6.54 |    0.14 | 0.0008 |     192 B |        2.00 |
| Generated_Send             | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 160.64 ns | 1.331 ns | 1.245 ns |  5.53 |    0.12 | 0.0013 |     192 B |        2.00 |
| Generated_Send_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 176.65 ns | 7.917 ns | 7.406 ns |  6.08 |    0.28 | 0.0014 |     192 B |        2.00 |
| LibraryCore_Send           | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 164.60 ns | 0.700 ns | 0.585 ns |  5.66 |    0.12 | 0.0013 |     192 B |        2.00 |
| LibraryCore_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 173.68 ns | 1.640 ns | 1.535 ns |  5.98 |    0.13 | 0.0014 |     192 B |        2.00 |
| SourceGen_Send             | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 175.44 ns | 4.273 ns | 3.568 ns |  6.04 |    0.17 | 0.0007 |     152 B |        1.58 |
| SourceGen_Send_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 1             | 171.59 ns | 0.773 ns | 0.646 ns |  5.90 |    0.12 | 0.0007 |     152 B |        1.58 |
| Direct_Send                | NativeAOT 11.0 | NativeAOT 11.0 | 1             |  29.25 ns | 0.858 ns | 0.761 ns |  1.01 |    0.03 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send          | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 265.23 ns | 2.448 ns | 2.290 ns |  9.13 |    0.20 | 0.0021 |     336 B |        3.50 |
| TypedTable_Send            | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 195.31 ns | 2.298 ns | 2.037 ns |  6.72 |    0.15 | 0.0008 |     192 B |        2.00 |
| Generated_Send             | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 176.59 ns | 4.036 ns | 3.775 ns |  6.08 |    0.18 | 0.0007 |     192 B |        2.00 |
| Generated_Send_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 179.54 ns | 2.063 ns | 1.929 ns |  6.18 |    0.14 | 0.0007 |     192 B |        2.00 |
| LibraryCore_Send           | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 173.07 ns | 2.122 ns | 1.985 ns |  5.96 |    0.14 | 0.0014 |     192 B |        2.00 |
| LibraryCore_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 176.27 ns | 2.179 ns | 2.038 ns |  6.07 |    0.14 | 0.0014 |     192 B |        2.00 |
| SourceGen_Send             | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 175.38 ns | 0.748 ns | 0.700 ns |  6.04 |    0.12 | 0.0007 |     152 B |        1.58 |
| SourceGen_Send_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 1             | 182.67 ns | 3.907 ns | 3.655 ns |  6.29 |    0.18 | 0.0007 |     152 B |        1.58 |
|                            |                |                |               |           |          |          |       |         |        |           |             |
| **Direct_Send**                | **NativeAOT 10.0** | **NativeAOT 10.0** | **5**             |  **28.64 ns** | **0.425 ns** | **0.377 ns** |  **1.00** |    **0.00** | **0.0007** |      **96 B** |        **1.00** |
| LibraryTable_Send          | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 341.89 ns | 2.591 ns | 2.424 ns | 11.94 |    0.17 | 0.0028 |     528 B |        5.50 |
| TypedTable_Send            | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 262.03 ns | 3.070 ns | 2.872 ns |  9.15 |    0.15 | 0.0022 |     384 B |        4.00 |
| Generated_Send             | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 228.30 ns | 2.225 ns | 1.858 ns |  7.97 |    0.12 | 0.0019 |     384 B |        4.00 |
| Generated_Send_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 244.62 ns | 2.445 ns | 2.168 ns |  8.54 |    0.13 | 0.0020 |     384 B |        4.00 |
| LibraryCore_Send           | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 255.92 ns | 5.210 ns | 4.874 ns |  8.94 |    0.20 | 0.0019 |     384 B |        4.00 |
| LibraryCore_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 251.21 ns | 3.186 ns | 2.980 ns |  8.77 |    0.15 | 0.0020 |     384 B |        4.00 |
| SourceGen_Send             | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 282.26 ns | 2.058 ns | 1.719 ns |  9.86 |    0.14 | 0.0035 |     472 B |        4.92 |
| SourceGen_Send_Interface   | NativeAOT 10.0 | NativeAOT 10.0 | 5             | 280.10 ns | 8.716 ns | 8.153 ns |  9.78 |    0.30 | 0.0035 |     472 B |        4.92 |
| Direct_Send                | NativeAOT 11.0 | NativeAOT 11.0 | 5             |  28.41 ns | 0.548 ns | 0.513 ns |  0.99 |    0.02 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send          | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 370.06 ns | 2.397 ns | 2.125 ns | 12.92 |    0.18 | 0.0029 |     528 B |        5.50 |
| TypedTable_Send            | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 277.50 ns | 3.508 ns | 3.110 ns |  9.69 |    0.16 | 0.0023 |     384 B |        4.00 |
| Generated_Send             | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 246.68 ns | 5.025 ns | 4.701 ns |  8.61 |    0.19 | 0.0019 |     384 B |        4.00 |
| Generated_Send_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 261.32 ns | 1.927 ns | 1.803 ns |  9.13 |    0.13 | 0.0021 |     384 B |        4.00 |
| LibraryCore_Send           | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 236.91 ns | 4.701 ns | 4.167 ns |  8.27 |    0.18 | 0.0019 |     384 B |        4.00 |
| LibraryCore_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 247.92 ns | 5.091 ns | 4.763 ns |  8.66 |    0.20 | 0.0019 |     384 B |        4.00 |
| SourceGen_Send             | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 291.96 ns | 2.599 ns | 2.431 ns | 10.20 |    0.15 | 0.0023 |     472 B |        4.92 |
| SourceGen_Send_Interface   | NativeAOT 11.0 | NativeAOT 11.0 | 5             | 293.74 ns | 3.243 ns | 3.033 ns | 10.26 |    0.17 | 0.0024 |     472 B |        4.92 |

### jit-all: R1_Publish

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.24 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                        | Job       | Runtime   | HandlerCount | Mean      | Error      | StdDev     | Median    | Ratio | RatioSD | Allocated | Alloc Ratio |
|------------------------------ |---------- |---------- |------------- |----------:|-----------:|-----------:|----------:|------:|--------:|----------:|------------:|
| **Direct_Publish**                | **.NET 10.0** | **.NET 10.0** | **1**            | **10.336 ns** |  **0.1504 ns** |  **0.1407 ns** | **10.367 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish               | .NET 10.0 | .NET 10.0 | 1            | 35.261 ns |  0.1975 ns |  0.1751 ns | 35.191 ns |  3.41 |    0.05 |         - |          NA |
| LibraryTable_Publish          | .NET 10.0 | .NET 10.0 | 1            | 48.151 ns |  0.3891 ns |  0.3640 ns | 48.159 ns |  4.66 |    0.07 |         - |          NA |
| TypedTable_Publish            | .NET 10.0 | .NET 10.0 | 1            | 46.902 ns |  0.1748 ns |  0.1635 ns | 46.919 ns |  4.54 |    0.06 |         - |          NA |
| Generated_Publish             | .NET 10.0 | .NET 10.0 | 1            | 36.513 ns |  0.5958 ns |  0.4975 ns | 36.470 ns |  3.53 |    0.07 |         - |          NA |
| Generated_Publish_Interface   | .NET 10.0 | .NET 10.0 | 1            | 49.021 ns |  0.5423 ns |  0.4528 ns | 48.878 ns |  4.74 |    0.08 |         - |          NA |
| LibraryCore_Publish           | .NET 10.0 | .NET 10.0 | 1            | 35.968 ns |  0.0839 ns |  0.0700 ns | 35.985 ns |  3.48 |    0.05 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 10.0 | .NET 10.0 | 1            | 50.491 ns |  0.2101 ns |  0.1862 ns | 50.465 ns |  4.89 |    0.07 |         - |          NA |
| SourceGen_Publish             | .NET 10.0 | .NET 10.0 | 1            | 39.664 ns |  1.3779 ns |  1.2214 ns | 39.985 ns |  3.84 |    0.13 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 10.0 | .NET 10.0 | 1            | 48.459 ns |  4.0780 ns |  3.8145 ns | 50.333 ns |  4.69 |    0.36 |         - |          NA |
| Direct_Publish                | .NET 11.0 | .NET 11.0 | 1            |  9.868 ns |  0.1604 ns |  0.1422 ns |  9.846 ns |  0.95 |    0.02 |         - |          NA |
| Resolve_Publish               | .NET 11.0 | .NET 11.0 | 1            | 35.824 ns |  0.3795 ns |  0.3550 ns | 35.735 ns |  3.47 |    0.06 |         - |          NA |
| LibraryTable_Publish          | .NET 11.0 | .NET 11.0 | 1            | 51.930 ns |  0.1657 ns |  0.1469 ns | 51.948 ns |  5.03 |    0.07 |         - |          NA |
| TypedTable_Publish            | .NET 11.0 | .NET 11.0 | 1            | 46.971 ns |  0.3453 ns |  0.2883 ns | 46.958 ns |  4.55 |    0.07 |         - |          NA |
| Generated_Publish             | .NET 11.0 | .NET 11.0 | 1            | 35.812 ns |  0.2738 ns |  0.2137 ns | 35.854 ns |  3.47 |    0.05 |         - |          NA |
| Generated_Publish_Interface   | .NET 11.0 | .NET 11.0 | 1            | 51.476 ns |  0.4949 ns |  0.4629 ns | 51.422 ns |  4.98 |    0.08 |         - |          NA |
| LibraryCore_Publish           | .NET 11.0 | .NET 11.0 | 1            | 35.687 ns |  0.1934 ns |  0.1809 ns | 35.664 ns |  3.45 |    0.05 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 11.0 | .NET 11.0 | 1            | 61.307 ns |  0.4127 ns |  0.3860 ns | 61.192 ns |  5.93 |    0.09 |         - |          NA |
| SourceGen_Publish             | .NET 11.0 | .NET 11.0 | 1            | 37.393 ns |  0.2106 ns |  0.1970 ns | 37.360 ns |  3.62 |    0.05 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 11.0 | .NET 11.0 | 1            | 41.051 ns |  0.2161 ns |  0.1916 ns | 41.036 ns |  3.97 |    0.06 |         - |          NA |
| Container_Publish             | .NET 10.0 | .NET 10.0 | 1            | 50.530 ns |  1.0638 ns |  0.9950 ns | 50.314 ns |  4.89 |    0.11 |         - |          NA |
| Container_Publish             | .NET 11.0 | .NET 11.0 | 1            | 48.924 ns |  0.4871 ns |  0.4556 ns | 48.962 ns |  4.73 |    0.08 |         - |          NA |
|                               |           |           |              |           |            |            |           |       |         |           |             |
| **Direct_Publish**                | **.NET 10.0** | **.NET 10.0** | **5**            | **18.592 ns** |  **0.1601 ns** |  **0.1250 ns** | **18.618 ns** |  **1.00** |    **0.00** |         **-** |          **NA** |
| Resolve_Publish               | .NET 10.0 | .NET 10.0 | 5            | 45.582 ns |  2.4825 ns |  2.2007 ns | 44.261 ns |  2.45 |    0.12 |         - |          NA |
| LibraryTable_Publish          | .NET 10.0 | .NET 10.0 | 5            | 56.069 ns |  1.7200 ns |  1.5247 ns | 55.465 ns |  3.02 |    0.08 |         - |          NA |
| TypedTable_Publish            | .NET 10.0 | .NET 10.0 | 5            | 58.912 ns |  3.2563 ns |  2.5423 ns | 58.811 ns |  3.17 |    0.13 |         - |          NA |
| Generated_Publish             | .NET 10.0 | .NET 10.0 | 5            | 41.393 ns |  0.4705 ns |  0.3929 ns | 41.390 ns |  2.23 |    0.02 |         - |          NA |
| Generated_Publish_Interface   | .NET 10.0 | .NET 10.0 | 5            | 57.287 ns |  2.8290 ns |  2.5078 ns | 57.071 ns |  3.08 |    0.13 |         - |          NA |
| LibraryCore_Publish           | .NET 10.0 | .NET 10.0 | 5            | 41.988 ns |  1.7501 ns |  1.3664 ns | 41.784 ns |  2.26 |    0.07 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 10.0 | .NET 10.0 | 5            | 79.929 ns | 31.8248 ns | 29.7689 ns | 58.684 ns |  4.30 |    1.55 |         - |          NA |
| SourceGen_Publish             | .NET 10.0 | .NET 10.0 | 5            | 48.882 ns |  1.3579 ns |  1.0601 ns | 48.503 ns |  2.63 |    0.06 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 10.0 | .NET 10.0 | 5            | 56.575 ns |  1.1107 ns |  0.9846 ns | 56.231 ns |  3.04 |    0.05 |         - |          NA |
| Direct_Publish                | .NET 11.0 | .NET 11.0 | 5            | 18.611 ns |  0.3298 ns |  0.2575 ns | 18.572 ns |  1.00 |    0.01 |         - |          NA |
| Resolve_Publish               | .NET 11.0 | .NET 11.0 | 5            | 44.122 ns |  1.0566 ns |  0.9366 ns | 43.804 ns |  2.37 |    0.05 |         - |          NA |
| LibraryTable_Publish          | .NET 11.0 | .NET 11.0 | 5            | 55.446 ns |  1.4449 ns |  1.2809 ns | 54.966 ns |  2.98 |    0.07 |         - |          NA |
| TypedTable_Publish            | .NET 11.0 | .NET 11.0 | 5            | 52.958 ns |  0.9397 ns |  0.7847 ns | 52.709 ns |  2.85 |    0.04 |         - |          NA |
| Generated_Publish             | .NET 11.0 | .NET 11.0 | 5            | 40.381 ns |  0.5152 ns |  0.4302 ns | 40.283 ns |  2.17 |    0.03 |         - |          NA |
| Generated_Publish_Interface   | .NET 11.0 | .NET 11.0 | 5            | 53.632 ns |  0.3873 ns |  0.3623 ns | 53.607 ns |  2.88 |    0.03 |         - |          NA |
| LibraryCore_Publish           | .NET 11.0 | .NET 11.0 | 5            | 40.150 ns |  0.4384 ns |  0.4101 ns | 40.104 ns |  2.16 |    0.03 |         - |          NA |
| LibraryCore_Publish_Interface | .NET 11.0 | .NET 11.0 | 5            | 53.738 ns |  0.5799 ns |  0.5424 ns | 53.509 ns |  2.89 |    0.03 |         - |          NA |
| SourceGen_Publish             | .NET 11.0 | .NET 11.0 | 5            | 46.973 ns |  0.4528 ns |  0.4235 ns | 47.174 ns |  2.53 |    0.03 |         - |          NA |
| SourceGen_Publish_Interface   | .NET 11.0 | .NET 11.0 | 5            | 55.116 ns |  0.4982 ns |  0.4416 ns | 55.050 ns |  2.96 |    0.03 |         - |          NA |
| Container_Publish             | .NET 10.0 | .NET 10.0 | 5            | 55.664 ns |  0.8940 ns |  0.7925 ns | 55.548 ns |  2.99 |    0.05 |         - |          NA |
| Container_Publish             | .NET 11.0 | .NET 11.0 | 5            | 56.089 ns |  0.7549 ns |  0.7061 ns | 56.008 ns |  3.02 |    0.04 |         - |          NA |

### jit-all: R1_Scope

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.24 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                          | Job       | Runtime   | Mean       | Error    | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|-------------------------------- |---------- |---------- |-----------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct_ScopeSend                | .NET 10.0 | .NET 10.0 |   164.8 ns |  4.22 ns |  3.94 ns |  1.00 |    0.00 | 0.0026 |     432 B |        1.00 |
| LibraryTable_ScopeSend          | .NET 10.0 | .NET 10.0 |   737.2 ns | 13.37 ns | 12.51 ns |  4.48 |    0.13 | 0.0119 |    1928 B |        4.46 |
| TypedTable_ScopeSend            | .NET 10.0 | .NET 10.0 |   239.1 ns |  2.89 ns |  2.70 ns |  1.45 |    0.04 | 0.0029 |     472 B |        1.09 |
| Generated_ScopeSend             | .NET 10.0 | .NET 10.0 |   228.9 ns |  4.63 ns |  4.33 ns |  1.39 |    0.04 | 0.0028 |     472 B |        1.09 |
| Generated_ScopeSend_Interface   | .NET 10.0 | .NET 10.0 |   248.9 ns |  6.05 ns |  5.36 ns |  1.51 |    0.05 | 0.0029 |     472 B |        1.09 |
| LibraryCore_ScopeSend           | .NET 10.0 | .NET 10.0 |   244.4 ns |  8.20 ns |  7.67 ns |  1.48 |    0.06 | 0.0029 |     472 B |        1.09 |
| LibraryCore_ScopeSend_Interface | .NET 10.0 | .NET 10.0 |   269.9 ns |  4.96 ns |  4.64 ns |  1.64 |    0.05 | 0.0032 |     472 B |        1.09 |
| SourceGen_ScopeSend             | .NET 10.0 | .NET 10.0 |   257.3 ns |  6.00 ns |  5.62 ns |  1.56 |    0.05 | 0.0032 |     464 B |        1.07 |
| SourceGen_ScopeSend_Interface   | .NET 10.0 | .NET 10.0 |   255.5 ns |  4.26 ns |  3.99 ns |  1.55 |    0.04 | 0.0033 |     464 B |        1.07 |
| Direct_ScopeSend                | .NET 11.0 | .NET 11.0 |   159.0 ns |  2.84 ns |  2.52 ns |  0.97 |    0.03 | 0.0031 |     432 B |        1.00 |
| LibraryTable_ScopeSend          | .NET 11.0 | .NET 11.0 |   726.1 ns | 21.00 ns | 19.64 ns |  4.41 |    0.15 | 0.0118 |    1928 B |        4.46 |
| TypedTable_ScopeSend            | .NET 11.0 | .NET 11.0 |   228.5 ns |  4.32 ns |  4.04 ns |  1.39 |    0.04 | 0.0028 |     472 B |        1.09 |
| Generated_ScopeSend             | .NET 11.0 | .NET 11.0 |   220.4 ns |  3.81 ns |  3.56 ns |  1.34 |    0.04 | 0.0027 |     472 B |        1.09 |
| Generated_ScopeSend_Interface   | .NET 11.0 | .NET 11.0 |   227.0 ns |  6.55 ns |  6.13 ns |  1.38 |    0.05 | 0.0028 |     472 B |        1.09 |
| LibraryCore_ScopeSend           | .NET 11.0 | .NET 11.0 |   220.4 ns |  2.33 ns |  2.06 ns |  1.34 |    0.03 | 0.0026 |     472 B |        1.09 |
| LibraryCore_ScopeSend_Interface | .NET 11.0 | .NET 11.0 |   235.7 ns |  3.78 ns |  3.35 ns |  1.43 |    0.04 | 0.0028 |     472 B |        1.09 |
| SourceGen_ScopeSend             | .NET 11.0 | .NET 11.0 |   234.5 ns |  4.26 ns |  3.98 ns |  1.42 |    0.04 | 0.0028 |     456 B |        1.06 |
| SourceGen_ScopeSend_Interface   | .NET 11.0 | .NET 11.0 |   226.7 ns |  1.90 ns |  1.58 ns |  1.38 |    0.03 | 0.0027 |     456 B |        1.06 |
| Container_ScopeSend             | .NET 10.0 | .NET 10.0 | 1,568.5 ns | 32.66 ns | 30.55 ns |  9.53 |    0.28 | 0.0187 |    2848 B |        6.59 |
| Container_ScopeSend             | .NET 11.0 | .NET 11.0 | 1,446.3 ns | 33.13 ns | 30.99 ns |  8.78 |    0.27 | 0.0179 |    2792 B |        6.46 |

### jit-all: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.24 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                           | Job       | Runtime   | Mean      | Error    | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------------- |---------- |---------- |----------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                      | .NET 10.0 | .NET 10.0 |  29.21 ns | 0.360 ns | 0.337 ns |  1.00 |    0.00 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                     | .NET 10.0 | .NET 10.0 |  59.14 ns | 2.411 ns | 2.255 ns |  2.02 |    0.08 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send                | .NET 10.0 | .NET 10.0 | 123.77 ns | 2.188 ns | 2.047 ns |  4.24 |    0.08 | 0.0015 |     240 B |        2.50 |
| TypedTable_Send                  | .NET 10.0 | .NET 10.0 |  71.32 ns | 1.038 ns | 0.971 ns |  2.44 |    0.04 | 0.0006 |      96 B |        1.00 |
| Generated_Send                   | .NET 10.0 | .NET 10.0 |  59.84 ns | 2.009 ns | 1.879 ns |  2.05 |    0.07 | 0.0005 |      96 B |        1.00 |
| Generated_Send_Interface         | .NET 10.0 | .NET 10.0 |  61.40 ns | 0.607 ns | 0.568 ns |  2.10 |    0.03 | 0.0005 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface   | .NET 10.0 | .NET 10.0 |  66.38 ns | 1.086 ns | 1.015 ns |  2.27 |    0.04 | 0.0005 |      96 B |        1.00 |
| LibraryCore_Send                 | .NET 10.0 | .NET 10.0 |  62.93 ns | 1.517 ns | 1.419 ns |  2.15 |    0.05 | 0.0005 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | .NET 10.0 | .NET 10.0 |  64.24 ns | 0.647 ns | 0.606 ns |  2.20 |    0.03 | 0.0005 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | .NET 10.0 | .NET 10.0 |  68.16 ns | 1.720 ns | 1.525 ns |  2.33 |    0.06 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                   | .NET 10.0 | .NET 10.0 |  65.79 ns | 0.651 ns | 0.577 ns |  2.25 |    0.03 | 0.0005 |      88 B |        0.92 |
| SourceGen_Send_Interface         | .NET 10.0 | .NET 10.0 |  75.99 ns | 0.938 ns | 0.831 ns |  2.60 |    0.04 | 0.0006 |      88 B |        0.92 |
| Direct_Send                      | .NET 11.0 | .NET 11.0 |  29.58 ns | 0.510 ns | 0.477 ns |  1.01 |    0.02 | 0.0006 |      96 B |        1.00 |
| Resolve_Send                     | .NET 11.0 | .NET 11.0 |  62.23 ns | 1.229 ns | 1.150 ns |  2.13 |    0.04 | 0.0005 |      96 B |        1.00 |
| LibraryTable_Send                | .NET 11.0 | .NET 11.0 | 116.93 ns | 1.093 ns | 1.022 ns |  4.00 |    0.06 | 0.0014 |     240 B |        2.50 |
| TypedTable_Send                  | .NET 11.0 | .NET 11.0 |  68.60 ns | 1.013 ns | 0.791 ns |  2.35 |    0.04 | 0.0005 |      96 B |        1.00 |
| Generated_Send                   | .NET 11.0 | .NET 11.0 |  53.99 ns | 0.644 ns | 0.603 ns |  1.85 |    0.03 | 0.0007 |      96 B |        1.00 |
| Generated_Send_Interface         | .NET 11.0 | .NET 11.0 |  62.26 ns | 0.436 ns | 0.341 ns |  2.13 |    0.03 | 0.0005 |      96 B |        1.00 |
| GeneratedLookup_Send_Interface   | .NET 11.0 | .NET 11.0 |  69.01 ns | 0.680 ns | 0.636 ns |  2.36 |    0.03 | 0.0005 |      96 B |        1.00 |
| LibraryCore_Send                 | .NET 11.0 | .NET 11.0 |  56.70 ns | 0.623 ns | 0.553 ns |  1.94 |    0.03 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | .NET 11.0 | .NET 11.0 |  69.13 ns | 0.626 ns | 0.586 ns |  2.37 |    0.03 | 0.0006 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | .NET 11.0 | .NET 11.0 |  64.97 ns | 0.643 ns | 0.570 ns |  2.22 |    0.03 | 0.0005 |      96 B |        1.00 |
| SourceGen_Send                   | .NET 11.0 | .NET 11.0 |  69.42 ns | 0.915 ns | 0.764 ns |  2.38 |    0.04 | 0.0006 |      80 B |        0.83 |
| SourceGen_Send_Interface         | .NET 11.0 | .NET 11.0 |  70.67 ns | 0.554 ns | 0.491 ns |  2.42 |    0.03 | 0.0006 |      80 B |        0.83 |
| Container_Send                   | .NET 10.0 | .NET 10.0 | 117.19 ns | 1.388 ns | 1.299 ns |  4.01 |    0.06 | 0.0014 |     240 B |        2.50 |
| Container_Send                   | .NET 11.0 | .NET 11.0 | 114.78 ns | 0.935 ns | 0.730 ns |  3.93 |    0.05 | 0.0014 |     240 B |        2.50 |

### jit-all: R1_Send_Pipeline

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 14.24 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  WarmupCount=6

```
| Method                     | Job       | Runtime   | BehaviorCount | Mean      | Error    | StdDev   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------- |---------- |---------- |-------------- |----------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| **Direct_Send**                | **.NET 10.0** | **.NET 10.0** | **1**             |  **31.16 ns** | **0.596 ns** | **0.529 ns** |  **1.00** |    **0.00** | **0.0006** |      **96 B** |        **1.00** |
| LibraryTable_Send          | .NET 10.0 | .NET 10.0 | 1             | 198.13 ns | 3.574 ns | 3.343 ns |  6.36 |    0.15 | 0.0023 |     352 B |        3.67 |
| TypedTable_Send            | .NET 10.0 | .NET 10.0 | 1             | 134.30 ns | 1.912 ns | 1.695 ns |  4.31 |    0.09 | 0.0011 |     208 B |        2.17 |
| Generated_Send             | .NET 10.0 | .NET 10.0 | 1             | 110.35 ns | 1.065 ns | 0.996 ns |  3.54 |    0.07 | 0.0013 |     208 B |        2.17 |
| Generated_Send_Interface   | .NET 10.0 | .NET 10.0 | 1             | 161.35 ns | 4.740 ns | 4.434 ns |  5.18 |    0.16 | 0.0012 |     208 B |        2.17 |
| LibraryCore_Send           | .NET 10.0 | .NET 10.0 | 1             | 125.14 ns | 1.548 ns | 1.372 ns |  4.02 |    0.08 | 0.0015 |     208 B |        2.17 |
| LibraryCore_Send_Interface | .NET 10.0 | .NET 10.0 | 1             | 131.20 ns | 1.334 ns | 1.183 ns |  4.21 |    0.08 | 0.0010 |     208 B |        2.17 |
| SourceGen_Send             | .NET 10.0 | .NET 10.0 | 1             | 114.92 ns | 0.841 ns | 0.787 ns |  3.69 |    0.07 | 0.0009 |     184 B |        1.92 |
| SourceGen_Send_Interface   | .NET 10.0 | .NET 10.0 | 1             | 136.67 ns | 6.506 ns | 6.086 ns |  4.39 |    0.20 | 0.0011 |     184 B |        1.92 |
| Direct_Send                | .NET 11.0 | .NET 11.0 | 1             |  27.67 ns | 0.181 ns | 0.170 ns |  0.89 |    0.02 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send          | .NET 11.0 | .NET 11.0 | 1             | 177.26 ns | 1.000 ns | 0.886 ns |  5.69 |    0.10 | 0.0021 |     344 B |        3.58 |
| TypedTable_Send            | .NET 11.0 | .NET 11.0 | 1             | 120.33 ns | 1.128 ns | 1.055 ns |  3.86 |    0.07 | 0.0014 |     200 B |        2.08 |
| Generated_Send             | .NET 11.0 | .NET 11.0 | 1             | 107.47 ns | 1.172 ns | 1.039 ns |  3.45 |    0.06 | 0.0013 |     200 B |        2.08 |
| Generated_Send_Interface   | .NET 11.0 | .NET 11.0 | 1             | 118.09 ns | 0.739 ns | 0.691 ns |  3.79 |    0.07 | 0.0014 |     200 B |        2.08 |
| LibraryCore_Send           | .NET 11.0 | .NET 11.0 | 1             | 117.07 ns | 1.245 ns | 1.164 ns |  3.76 |    0.07 | 0.0014 |     200 B |        2.08 |
| LibraryCore_Send_Interface | .NET 11.0 | .NET 11.0 | 1             | 122.91 ns | 1.604 ns | 1.501 ns |  3.95 |    0.08 | 0.0010 |     200 B |        2.08 |
| SourceGen_Send             | .NET 11.0 | .NET 11.0 | 1             | 107.89 ns | 0.908 ns | 0.849 ns |  3.46 |    0.06 | 0.0009 |     168 B |        1.75 |
| SourceGen_Send_Interface   | .NET 11.0 | .NET 11.0 | 1             | 117.35 ns | 0.757 ns | 0.709 ns |  3.77 |    0.07 | 0.0009 |     168 B |        1.75 |
| Container_Send             | .NET 10.0 | .NET 10.0 | 1             | 183.09 ns | 2.627 ns | 2.458 ns |  5.88 |    0.12 | 0.0022 |     352 B |        3.67 |
| Container_Send             | .NET 11.0 | .NET 11.0 | 1             | 172.49 ns | 2.106 ns | 1.970 ns |  5.54 |    0.11 | 0.0021 |     344 B |        3.58 |
|                            |           |           |               |           |          |          |       |         |        |           |             |
| **Direct_Send**                | **.NET 10.0** | **.NET 10.0** | **5**             |  **29.04 ns** | **0.358 ns** | **0.335 ns** |  **1.00** |    **0.00** | **0.0007** |      **96 B** |        **1.00** |
| LibraryTable_Send          | .NET 10.0 | .NET 10.0 | 5             | 251.96 ns | 2.036 ns | 1.805 ns |  8.68 |    0.11 | 0.0040 |     608 B |        6.33 |
| TypedTable_Send            | .NET 10.0 | .NET 10.0 | 5             | 198.49 ns | 3.257 ns | 3.047 ns |  6.84 |    0.13 | 0.0032 |     464 B |        4.83 |
| Generated_Send             | .NET 10.0 | .NET 10.0 | 5             | 179.43 ns | 2.949 ns | 2.615 ns |  6.18 |    0.11 | 0.0028 |     464 B |        4.83 |
| Generated_Send_Interface   | .NET 10.0 | .NET 10.0 | 5             | 190.97 ns | 2.018 ns | 1.888 ns |  6.58 |    0.10 | 0.0030 |     464 B |        4.83 |
| LibraryCore_Send           | .NET 10.0 | .NET 10.0 | 5             | 189.60 ns | 2.969 ns | 2.777 ns |  6.53 |    0.12 | 0.0031 |     464 B |        4.83 |
| LibraryCore_Send_Interface | .NET 10.0 | .NET 10.0 | 5             | 232.66 ns | 2.270 ns | 1.895 ns |  8.01 |    0.11 | 0.0027 |     464 B |        4.83 |
| SourceGen_Send             | .NET 10.0 | .NET 10.0 | 5             | 207.37 ns | 1.191 ns | 1.114 ns |  7.14 |    0.09 | 0.0034 |     568 B |        5.92 |
| SourceGen_Send_Interface   | .NET 10.0 | .NET 10.0 | 5             | 224.22 ns | 1.345 ns | 1.050 ns |  7.72 |    0.09 | 0.0035 |     568 B |        5.92 |
| Direct_Send                | .NET 11.0 | .NET 11.0 | 5             |  27.67 ns | 0.473 ns | 0.442 ns |  0.95 |    0.02 | 0.0007 |      96 B |        1.00 |
| LibraryTable_Send          | .NET 11.0 | .NET 11.0 | 5             | 246.92 ns | 2.500 ns | 2.339 ns |  8.50 |    0.12 | 0.0039 |     568 B |        5.92 |
| TypedTable_Send            | .NET 11.0 | .NET 11.0 | 5             | 191.67 ns | 1.736 ns | 1.624 ns |  6.60 |    0.09 | 0.0030 |     424 B |        4.42 |
| Generated_Send             | .NET 11.0 | .NET 11.0 | 5             | 172.79 ns | 1.228 ns | 1.149 ns |  5.95 |    0.08 | 0.0028 |     424 B |        4.42 |
| Generated_Send_Interface   | .NET 11.0 | .NET 11.0 | 5             | 183.71 ns | 1.973 ns | 1.647 ns |  6.33 |    0.09 | 0.0029 |     424 B |        4.42 |
| LibraryCore_Send           | .NET 11.0 | .NET 11.0 | 5             | 177.89 ns | 0.792 ns | 0.741 ns |  6.13 |    0.07 | 0.0028 |     424 B |        4.42 |
| LibraryCore_Send_Interface | .NET 11.0 | .NET 11.0 | 5             | 188.94 ns | 2.903 ns | 2.716 ns |  6.51 |    0.12 | 0.0030 |     424 B |        4.42 |
| SourceGen_Send             | .NET 11.0 | .NET 11.0 | 5             | 201.24 ns | 2.080 ns | 1.945 ns |  6.93 |    0.10 | 0.0032 |     520 B |        5.42 |
| SourceGen_Send_Interface   | .NET 11.0 | .NET 11.0 | 5             | 211.52 ns | 2.118 ns | 1.878 ns |  7.29 |    0.10 | 0.0034 |     520 B |        5.42 |
| Container_Send             | .NET 10.0 | .NET 10.0 | 5             | 245.45 ns | 2.659 ns | 2.488 ns |  8.45 |    0.13 | 0.0039 |     608 B |        6.33 |
| Container_Send             | .NET 11.0 | .NET 11.0 | 5             | 246.46 ns | 5.922 ns | 5.540 ns |  8.49 |    0.21 | 0.0039 |     568 B |        5.92 |

### jit-path: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 13.66 GB Available
.NET SDK 11.0.101
  [Host]    : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 10.0 : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  .NET 11.0 : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v4

IterationCount=15  IterationTime=250ms  LaunchCount=3
WarmupCount=6

```
| Method                           | Job       | Runtime   | Mean     | Error    | StdDev   | Median   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------------- |---------- |---------- |---------:|---------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                      | .NET 10.0 | .NET 10.0 | 29.15 ns | 0.341 ns | 0.641 ns | 29.27 ns |  1.00 |    0.00 | 0.0007 |      96 B |        1.00 |
| Generated_Send                   | .NET 10.0 | .NET 10.0 | 56.70 ns | 1.372 ns | 2.542 ns | 56.58 ns |  1.95 |    0.10 | 0.0007 |      96 B |        1.00 |
| Generated_Send_Interface         | .NET 10.0 | .NET 10.0 | 63.86 ns | 1.023 ns | 1.921 ns | 62.88 ns |  2.19 |    0.08 | 0.0005 |      96 B |        1.00 |
| LibraryCore_Send                 | .NET 10.0 | .NET 10.0 | 58.85 ns | 0.789 ns | 1.463 ns | 59.11 ns |  2.02 |    0.07 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | .NET 10.0 | .NET 10.0 | 68.59 ns | 0.907 ns | 1.659 ns | 68.56 ns |  2.35 |    0.08 | 0.0006 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | .NET 10.0 | .NET 10.0 | 67.88 ns | 1.855 ns | 3.485 ns | 66.54 ns |  2.33 |    0.13 | 0.0006 |      96 B |        1.00 |
| LibraryCoreAs_Send_Interface     | .NET 10.0 | .NET 10.0 | 67.71 ns | 0.956 ns | 1.773 ns | 66.83 ns |  2.32 |    0.08 | 0.0005 |      96 B |        1.00 |
| Direct_Send                      | .NET 11.0 | .NET 11.0 | 29.45 ns | 1.007 ns | 1.842 ns | 29.52 ns |  1.01 |    0.07 | 0.0007 |      96 B |        1.00 |
| Generated_Send                   | .NET 11.0 | .NET 11.0 | 54.87 ns | 1.506 ns | 2.866 ns | 53.75 ns |  1.88 |    0.11 | 0.0007 |      96 B |        1.00 |
| Generated_Send_Interface         | .NET 11.0 | .NET 11.0 | 62.95 ns | 0.586 ns | 1.072 ns | 62.76 ns |  2.16 |    0.06 | 0.0005 |      96 B |        1.00 |
| LibraryCore_Send                 | .NET 11.0 | .NET 11.0 | 58.66 ns | 1.446 ns | 2.681 ns | 57.31 ns |  2.01 |    0.10 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | .NET 11.0 | .NET 11.0 | 73.02 ns | 3.170 ns | 6.031 ns | 75.37 ns |  2.51 |    0.21 | 0.0005 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | .NET 11.0 | .NET 11.0 | 64.34 ns | 0.445 ns | 0.825 ns | 64.26 ns |  2.21 |    0.06 | 0.0005 |      96 B |        1.00 |
| LibraryCoreAs_Send_Interface     | .NET 11.0 | .NET 11.0 | 64.52 ns | 0.666 ns | 1.234 ns | 64.66 ns |  2.21 |    0.06 | 0.0005 |      96 B |        1.00 |

### aot-path: R1_Send

```

BenchmarkDotNet v0.16.0-preview.2, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
Memory: 15.71 GB Total, 12.28 GB Available
.NET SDK 11.0.101
  [Host]         : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  NativeAOT 10.0 : .NET 10.0.16, X64 NativeAOT x86-64-v4
  NativeAOT 11.0 : .NET 11.0.1, X64 NativeAOT x86-64-v4

IterationCount=15  IterationTime=250ms  LaunchCount=3
WarmupCount=6

```
| Method                           | Job            | Runtime        | Mean     | Error    | StdDev   | Median   | Ratio | RatioSD | Gen0   | Allocated | Alloc Ratio |
|--------------------------------- |--------------- |--------------- |---------:|---------:|---------:|---------:|------:|--------:|-------:|----------:|------------:|
| Direct_Send                      | NativeAOT 10.0 | NativeAOT 10.0 | 27.67 ns | 0.255 ns | 0.484 ns | 27.57 ns |  1.00 |    0.00 | 0.0006 |      96 B |        1.00 |
| Generated_Send                   | NativeAOT 10.0 | NativeAOT 10.0 | 81.28 ns | 1.688 ns | 3.170 ns | 80.22 ns |  2.94 |    0.12 | 0.0007 |      96 B |        1.00 |
| Generated_Send_Interface         | NativeAOT 10.0 | NativeAOT 10.0 | 87.20 ns | 0.298 ns | 0.559 ns | 87.12 ns |  3.15 |    0.06 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send                 | NativeAOT 10.0 | NativeAOT 10.0 | 82.37 ns | 0.424 ns | 0.795 ns | 82.35 ns |  2.98 |    0.06 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | NativeAOT 10.0 | NativeAOT 10.0 | 89.54 ns | 0.831 ns | 1.519 ns | 89.59 ns |  3.24 |    0.08 | 0.0004 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | NativeAOT 10.0 | NativeAOT 10.0 | 88.81 ns | 0.889 ns | 1.625 ns | 88.05 ns |  3.21 |    0.08 | 0.0004 |      96 B |        1.00 |
| LibraryCoreAs_Send_Interface     | NativeAOT 10.0 | NativeAOT 10.0 | 91.44 ns | 0.702 ns | 1.301 ns | 91.85 ns |  3.31 |    0.07 | 0.0007 |      96 B |        1.00 |
| Direct_Send                      | NativeAOT 11.0 | NativeAOT 11.0 | 27.63 ns | 0.249 ns | 0.449 ns | 27.66 ns |  1.00 |    0.02 | 0.0007 |      96 B |        1.00 |
| Generated_Send                   | NativeAOT 11.0 | NativeAOT 11.0 | 90.57 ns | 1.027 ns | 1.930 ns | 90.50 ns |  3.27 |    0.09 | 0.0007 |      96 B |        1.00 |
| Generated_Send_Interface         | NativeAOT 11.0 | NativeAOT 11.0 | 93.27 ns | 1.784 ns | 3.395 ns | 91.27 ns |  3.37 |    0.13 | 0.0004 |      96 B |        1.00 |
| LibraryCore_Send                 | NativeAOT 11.0 | NativeAOT 11.0 | 87.06 ns | 0.618 ns | 1.175 ns | 87.39 ns |  3.15 |    0.07 | 0.0007 |      96 B |        1.00 |
| LibraryCore_Send_Interface       | NativeAOT 11.0 | NativeAOT 11.0 | 91.86 ns | 0.594 ns | 1.086 ns | 91.55 ns |  3.32 |    0.07 | 0.0004 |      96 B |        1.00 |
| LibraryCoreInline_Send_Interface | NativeAOT 11.0 | NativeAOT 11.0 | 92.86 ns | 0.680 ns | 1.294 ns | 92.85 ns |  3.36 |    0.07 | 0.0004 |      96 B |        1.00 |
| LibraryCoreAs_Send_Interface     | NativeAOT 11.0 | NativeAOT 11.0 | 92.95 ns | 0.518 ns | 0.948 ns | 92.75 ns |  3.36 |    0.07 | 0.0004 |      96 B |        1.00 |
