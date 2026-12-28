# Performance: harness, known gaps, research

Living document. The rules for performance work are in `CLAUDE.md`; this file holds the parts that change: what the benchmark harness should cover, where the code and the harness fall short today, and the open research questions.

## Target benchmark harness

- **Direct-call baseline**: the handler invoked with no mediator at all.
- **Competitors**: MediatR, martinothamar/Mediator, Foundatio.Mediator, Blazing.Mediator. Versions are pinned and named next to every published number. Each time the comparison is rerun, check for newer releases and for new contenders. Licensing constraints for MediatR are in `CLAUDE.md`.
- **Two configurations per competitor**: the one its own documentation recommends for best performance, and one matched to ours (same registration mode, handler lifetime and publish strategy).
- **Scenarios**:
  - Send with 0, 1 and N pipeline behaviors
  - Publish with 1 and N handlers
  - Cold start: resolve the mediator and send once
  - Per-scope cost: new DI scope plus first Send (the shape of a web request)
  - Native AOT
- **Runtimes and hardware**: every supported modern TFM, on x64 and arm64.

## Known gaps

Reported by a repository review on 2026-12-14. Remove an item when the fixing PR merges.

Harness:

- Competitors are MediatR 12.5.0 and martinothamar/Mediator 3.0.2. Foundatio.Mediator and Blazing.Mediator are missing.
- Each competitor runs in the configuration matched to ours only. The configuration its own documentation recommends is not measured (for martinothamar/Mediator: Singleton lifetime, which needs a second benchmark assembly).
- No cold-start or Native AOT scenarios.
- Published numbers (README, `benchmarks/results/`) predate the current harness: net8.0, MediatR only, no direct-call baseline, no per-scope scenario, no generated mediator. They need a rerun on the reference machines.
- The published `Send_DI_Pipeline` rows also predate the fix that binds a behavior's `next` to its position. They show the old runner, whose allocation did not grow with the number of behaviors.
- The README tables show Liaison's container mode against MediatR only. The direct-call baseline and both generated mediators, Liaison's and the competitor's, are recorded in the result summaries but not rendered.
- The benchmark project depends on a BenchmarkDotNet preview (0.16.0-preview.2), the first version that can target .NET 11.
- The rows of Liaison's generated mediator, the typed rows of the competitor and the R2 project were added without numbers. Until they are run on the reference machines, every number for the generated path comes from a shared cloud VM: the R1 experiment (see R1 below) and the pull request that added the generator.
- The summary tool keeps a report file only if it was written within 10 minutes of the newest one, and does not say which files it left out. BenchmarkDotNet writes the report of a class when that class finishes, and `Send_DI_Pipeline` runs last with 56 cases: unless those finish within 10 minutes, the summary holds that class alone. Six report files with times 15 minutes apart gave a summary of one class. Until the tool is fixed, a summary is complete only if its `Source files` line says 6.
- In `Publish_DI`, the competitor's rows await its `ValueTask` inside an `async` method, while the Liaison and MediatR rows hand their task to BenchmarkDotNet. That wrapper is work that only the competitor's rows carry. Its size has not been measured.

Hot path:

- Both `Send` implementations are `async`.
- Request wrappers return `Task<object?>`, which boxes value-type responses and allocates.
- Builder mode with behaviors allocates closures on every call.
- Container mode and the typed core, with behaviors, allocate on every call: one state object, one delegate per behavior, and one position object per behavior beyond the fifth.
- With a publisher other than the two built-in ones, container mode and the typed core allocate on every Publish: an array of executors, and per handler a delegate and a closure.

Build and tests:

- Warnings-as-errors is enabled only in the two Native AOT smoke consumers. For the rest of the solution, the zero-warning rule is not enforced by CI.
- The netstandard2.0 build is tested on the .NET 10 runtime only. It is not run on .NET Framework, nor on the older runtimes whose applications resolve it.
- Generated code is written for C# 7.3, and a test compiles it under that language version. No project with an older compiler or on .NET Framework builds or runs a generated mediator.
- The Native AOT smoke consumers are published for net10.0 on linux-x64 and run in the PR gate. They are not published for net11.0, for another operating system or for arm64, and the release workflow does not run them.
- The generator is consumed as a project reference everywhere, the Native AOT smoke consumer included. It is not packed yet, so nothing tests it as a package.

## Research backlog

Ordered by expected payoff. Each question is closed by an experiment and an ADR, whether the result is positive or negative.

### R1. Statically typed dispatch, and the shape of the source generator (closed)

A generated mediator with one `Send` overload per request type removes the type lookup and an interface dispatch. This question and the AOT generator promised by ADR-001 are the same decision, because the project should ship one generator, not two.

Two candidate shapes:

- **Dispatch table.** The generator emits a table of closed-generic entries; the library's DI mediator looks messages up in it. AOT-clean, small generator, but it keeps the runtime-type lookup and the wrapper indirection, and it needs public table types in the library.
- **Generated mediator.** The generator emits an `IMediator` implementation in the consumer's assembly, with typed overloads plus a runtime-type switch behind the generic entry points. AOT-clean by construction and needs no new public types in the library, but the generator is larger and the pipeline and publisher logic must be reachable from generated code.

Constraints either shape must meet: handlers stay explicitly registered by the user; dispatch stays keyed by the runtime type (a typed overload must confirm `typeof(T) == message.GetType()` or fall back); no silent reflection fallback.

Experiment: prototype both under `benchmarks/`, measure Send, Publish and per-scope cost against the current DI path and against the leading source-generated competitor, on JIT and Native AOT. Outcome: ADR-002.

Closed by [ADR-002](adr/ADR-002-source-generator-shape.md): the generator emits a mediator with typed overloads, over a typed dispatch core that lives in the library. The experiment was run on 2026-12-21, on a shared cloud VM. The prototypes, their self-checks, the benchmark classes and the measurements were in `benchmarks/Liaison.Mediator.Benchmarks.R1`. That project was removed together with the dispatch-table API, as the ADR's order of work says. Commit `98466d7` has it, with both records of measurements; start with its README there.

The core has since moved into the library (`TypedDispatch`), and the layout that the ADR decided on was measured on 2026-12-24 on the same kind of machine: the core in another assembly than the mediator, and a catch at the entry of `Send`. The gain over container mode held: Send through `IMediator` 1.7 to 1.8 times faster and 96 B instead of 240 B, per scope 5.1 to 6.1 times faster. Against the spike's prototype the layout cost a median of 2 ns on the typed overload and of 5 ns through `IMediator`. The record is `benchmarks/Liaison.Mediator.Benchmarks.R1/LibraryCore/README.md` at that commit.

### R2. Lookup cost on the generic entry points

Static generic caches (`Cache<T>.Value`) versus `Dictionary<Type, …>` versus `FrozenDictionary`. A static generic cache is keyed by the static type, so it is valid only together with the runtime-type check required by the dispatch-key invariant.

The runtime-type path of the generated mediator (ADR-002) needs this answer: one type test per message type, or a frozen lookup, depending on the number of types. With two request types the R1 spike could not tell the two apart. Until it is answered, the generator emits one type test per message type.

The benchmark for it is `benchmarks/Liaison.Mediator.Benchmarks.R2`: Send through `IMediator` on a generated mediator that knows 64 request types, at five positions among them, next to the same mediator written by hand with a frozen lookup. It has not been run on a reference machine yet. Its README says how to run it, how to read the result and what the rows leave out.

### R3. `ValueTask` surface

The roadmap fixes the public surface on `Task` through 1.x. Quantify what that costs against the leaders before deciding anything for 2.0.

### R4. Pipeline composition

Compose behaviors without per-call delegate or closure allocation, for any number of behaviors, without one hand-written class per behavior count.

Constraint: a behavior's `next` stays bound to that behavior's position, so calling it again re-runs the rest of the pipeline. `RequestHandlerDelegate<TResponse>` takes no arguments, so with that signature each position needs its own delegate instance on every call.

### R5. Lifetime fast paths

Resolve singleton handlers once, without violating the no-caching rule for scoped and transient handlers. Includes the per-scope cost of rebuilding wrapper caches in the scoped DI mediator.

The generated path of ADR-002 has no per-scope caches: the handler checks run once per container. What remains there is the resolve itself, which cost 27 to 91 ns over the direct call in the R1 spike.

### R6. Low-level techniques

Two separate questions.

- **Unsafe managed code** (function pointers, `Unsafe.As`, skipping casts and bounds checks). Plausible small wins. Measure each one in isolation.
- **Native code** (C++ or assembly through P/Invoke). Working assumption: it loses. Handlers are managed code, so native code could only take over the lookup. The managed-to-native transition cannot be inlined, costs about as much as the whole dispatch it would replace, and brings per-RID native assets that complicate `netstandard2.0`, trimming, Native AOT and arm64. The experiment must show a win over the best pure-managed variant on end-to-end Send, on x64 and arm64, under JIT and under Native AOT. If it does not, record the negative result and close the question.

Until the R6 ADR is accepted, shipping code contains no `AllowUnsafeBlocks`, native assets or P/Invoke.
