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

None recorded yet. The project was added without numbers: measurements are taken on the reference
machines listed in [`benchmarks/README.md`](../README.md), not in a cloud session. One machine is
enough for this question. The tables of that run belong here, and the decision in
`docs/performance.md`.
