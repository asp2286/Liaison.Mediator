# ADR-002: Source Generator Shape

**Status:** Accepted

## Context

ADR-001 made builder mode the supported AOT surface and named a source
generator as the way to lift DI mode into it. A first design for that
generator reached `main` in #19: the generator would emit a dispatch table, and
`AddMediator(IMediatorDispatchTable)` would read it. The design had one goal,
Native AOT with the smallest change to the library. Its five public types have
not shipped in any release.

The project has since taken on a second goal: to be among the fastest
mediators. Table mode as built does not serve it. It keeps the lookup by
`Type`, the `object`-typed wrapper and `Task<object?>`, and it rebuilds its
wrapper cache in every scope. The project should also ship one generator, not
a table generator now and a different one later.

Research question R1 in `docs/performance.md` therefore asked for an experiment
before the decision: prototype both candidate shapes by hand and measure them
against the current DI paths and the source-generated competitor, on RyuJIT
and Native AOT. The prototypes, their self-checks and every measurement are in
`benchmarks/Liaison.Mediator.Benchmarks.R1` as of commit `e01e5f3`. Both
prototypes end in one typed dispatch core: resolve the handler from the scope,
run the behaviors or the publish strategy, return the handler's task.

What the experiment found:

- **Most of the gain comes from the typed core, not from the shape.** Through
  `IMediator`, a typed table and a generated mediator could not be told apart:
  of 10 measurements of Send, 6 went one way and 4 the other, median 1 ns.
- **Per Send**, the typed core was 36 to 111 ns faster than table mode in
  `main` in 10 of 10 measurements, and allocated 96 B instead of 240 B. The
  direct handler call allocates the same 96 B: the core adds none of its own.
- **Per scope** (create a scope, resolve the mediator, send once, dispose), on
  RyuJIT: 234 to 374 ns and 472 B for the prototypes, 768 to 1227 ns and
  1928 B for table mode, 1680 to 2126 ns and about 2.8 KB for container mode.
- **A typed overload**, which only a generated class can offer, saved another
  6 to 37 ns per Send in 10 of 10 measurements (median 14 ns). That path was
  within noise of resolving the handler from the scope and calling it.
- **Against the source-generated competitor** (martinothamar/Mediator 3.0.2,
  registered with the same Scoped lifetime), the typed overload was 8 to 37 ns
  faster per Send in 10 of 10 measurements, and 10 to 70 ns faster through
  five behaviors in 6 of 6. Through `IMediator`, per scope, on Publish and
  with one behavior the two were not consistently apart. The competitor
  allocated 72 to 88 B per Send against 96 B here; its handlers return
  `ValueTask`, which is question R3. The Singleton lifetime its documentation
  recommends was not measured.
- **Native AOT.** Both prototypes build with `IsAotCompatible` and no warnings,
  and pass the dispatch self-checks under Native AOT on .NET 10 and .NET 11.

These are microbenchmark numbers from one shared cloud VM whose speed drifted
between passes. A difference was counted only when it kept its sign in every
pass and on every runtime.

R1 also set three constraints for any shape: handlers stay explicitly
registered by the user, dispatch stays keyed by the runtime type, and nothing
falls back to reflection silently.

## Options considered

1. **Dispatch table, as in `main`.** The smallest generator. Rejected: it keeps
   the costs listed above, and its five public types exist for the generator
   alone.
2. **Typed dispatch table.** Table entries typed by response, ending in the
   typed core. Through `IMediator` it measures the same as option 4, with a
   smaller generator. Like option 1, it needs public table types in the
   library. Rejected: it cannot offer typed overloads, and adding them later
   would take a second generator.
3. **Generated mediator, core emitted into the consumer's assembly.** No new
   public types, and the layout the spike measured. Rejected: the pipeline and
   publish logic would exist a third time, next to builder mode and container
   mode, as a template. Container mode could not share it, it could be tested
   only through generated code, and the consumer's compiler would build it
   (projects that target .NET Framework or netstandard2.0 default to C# 7.3).
   The two implementations the library has today have already diverged once:
   the repeated-`next()` bug fixed in #26 was in one and not in the other.
4. **Generated mediator, core in the library.** Chosen: it offers typed
   overloads over one implementation of the semantics, which ordinary library
   tests cover and container mode can share. The price is about two public
   types.

## Decision

### The generator emits a mediator

Into the consumer's assembly the generator emits a class that implements
`IMediator`, and the registration that adds it to the container as the scoped
mediator. Handlers and behaviors stay registered by the user, exactly as in
container mode, and the notification publisher is chosen the same way as
there.

The class has two ways in, and both end in the same core:

- **Typed overloads**: one `Send` or `Publish` per message type the mediator
  was generated for. Only code that holds the generated class reaches them.
- **The `IMediator` entry points**, which find the message by its runtime type.
  Code that holds `IMediator` takes this path.

### The dispatch core lives in the library

The typed core becomes public API of the library: static entry points for Send
and Publish, and an opaque state object per request type, which generated code
creates once per container and passes back on every Send. That is about two
public types. They are public because generated code in another assembly
cannot reach internal members. They are infrastructure: hidden from
IntelliSense and not meant to be called by hand. The state object is opaque so
that later work on handler resolution (R5) can change what it holds without
touching generated code.

Names and signatures are fixed by the PR that adds the core. Once a stable
release ships them, they are frozen like any other public API.

### Rules of the generated path

The generated path keeps every dispatch invariant that
`tests/Liaison.Mediator.Tests/Invariants` pins. The rules below cover the
places where it has a choice, or differs from container mode on purpose.

1. **Dispatch key.** The runtime type of the message, as in every mode. An
   overload for a sealed type uses its static type directly. An overload for a
   type that can have subclasses compares `GetType()` first and sends anything
   else down the runtime-type path, where a subclass is a different message.
2. **Unknown types.** A message whose runtime type the mediator was not
   generated for is a missing-entry error, for Send and for Publish. The error
   names the type and the remedy, and nothing falls back to reflection. This
   differs from container mode on purpose: there, Publish of a type without
   handlers completes whether or not anybody knows the type. A notification
   type the mediator knows still completes when it has no handlers.
3. **Exactly one handler.** Zero or several handlers for a request type is a
   configuration error, raised as it is: the `TargetInvocationException` that
   wraps it in container mode comes from that mode's reflection. The mediator
   establishes this, and whether the type has behaviors, on the first Send of
   that type in a container, and reuses the answer. Container mode asks again
   in every scope. The assumption: registrations are fixed once the container
   is built. A container that lets a scope add handler or behavior
   registrations is not supported, because the generated path would not see
   them.
4. **Lifetimes.** Handlers are resolved from the scope on every Send and every
   Publish, and no handler instance is kept. The scoped mediator holds no
   state per message type; what is known about a request type is kept once
   per container.
5. **Failures of Send.** `Send` keeps its released behavior: a failure never
   leaves the `Send` call. A null request, a missing handler, an unknown type,
   and a handler or behavior that throws before it returns a task all arrive
   through the returned task. That task ends the way the task of an async
   method would: canceled for an `OperationCanceledException`, faulted for
   anything else. The prototypes did not do this. The core catches at its
   entry, and generated code returns a failed task for the cases it detects
   itself. No test pins this behavior today; one is added before the core.
6. **Synchronous completion.** Without behaviors, `Send` returns the handler's
   own task. The generated path adds no allocation and no async state machine
   of its own when the handler completes synchronously.
7. **Behaviors.** The generated path asks the container for the behaviors the
   way container mode does, and so runs them in the same order. Whether that
   order is a contract remains a separate open decision.
8. **Publish.** Handlers reach the publisher in registration order, and the
   publisher decides how they run, as today: sequential and fail-fast by
   default, concurrent only as an explicit choice. The mediator resolves the
   publisher on the first Publish in a scope, so a scope that never publishes
   resolves none; container mode resolves it when the scope creates the
   mediator. Where a failure of Publish surfaces follows container mode as it
   is, case by case. That behavior differs between modes and publishers
   (reported in #25), and making it uniform is not settled here.

### The dispatch-table API is removed

`IMediatorDispatchTable`, `RequestDispatchEntry`, `NotificationDispatchEntry`,
`MediatorDispatchTable`, `MediatorDispatch` and
`AddMediator(IMediatorDispatchTable)` are removed before 1.2.0. They have not
shipped in any release, so removing them breaks no promise. Shipping them
would freeze five public types whose only remaining use is a table written by
hand, with the costs described in the context. The tests of table mode are
removed with it, and the invariant tests that run against table mode run
against the generated path instead.

### Container mode stays

`AddMediator()` remains the reflection-based, JIT-only mode that ADR-001
describes. It is expected to move onto the same core, which is what leaves the
library with two implementations of the dispatch semantics instead of three.
That move is a change of its own, with its own measurements, because it
touches released behavior in two places. Configuration errors reach the caller
wrapped in `TargetInvocationException` today, which a test pins. And the
handler checks would move from once per scope to once per container.

Builder mode is not affected by this decision.

## Not decided here

These belong to the generator PR. This ADR and the project's rules constrain
each of them, but do not fix them:

- **How an application asks for its mediator, and what the class is called**:
  a fixed name, or a partial class the application declares. Nothing is
  generated unless the project asks for it.
- **Which message types the mediator knows.** The starting point: the message
  types declared in the project the generator runs in, plus explicit includes
  for types from referenced assemblies and for closed constructions of generic
  types. No referenced assembly is scanned without an explicit request.
- **The form of the runtime-type path**: one type test per message type, or a
  frozen lookup. With two request types the spike could not tell them apart.
  The answer depends on the number of types and comes from measurement (R2).
- **Packaging**: the generator in its own package, or inside the library's
  package. Either way, a generator must not be combined with a library version
  it was not built for.
- **The language version that generated code requires.** The consumer's
  compiler builds generated code. With the core in the library the generated
  part is small, so writing it for C# 7.3 is an option. This decides whether
  projects that resolve the netstandard2.0 build can use the generator. The
  core itself builds for every target of the library.

## Decided with the generator

The generator PR answered the five questions above. The answers are recorded
here so that the decision and what followed from it stay in one place.

- **Asking for the mediator.** The application declares a partial class and
  marks it with `[GeneratedMediator]`. The declaration is the request: without
  one, nothing is generated and nothing is reported. Its name, namespace and
  accessibility are the application's choice. The generated part implements
  `IMediator`, adds the typed overloads, and adds a static
  `AddTo(IServiceCollection)` that registers the mediator per scope, under its
  own type and as `IMediator`. A fixed name was not taken: it would put a type
  the application did not write into the application's code.
- **Known message types.** The concrete, non-generic message types declared in
  the project, plus the types named by
  `[assembly: GeneratedMediatorInclude(typeof(...))]`: types from referenced
  assemblies and closed constructions of generic types. No referenced assembly
  is scanned. A message type that the mediator cannot know, declared or
  included, is reported by a build warning that says why (`LIAISONGEN001` to
  `LIAISONGEN004`). An include that cannot name a message type is a build
  error (`LIAISONGEN005`).
- **Runtime-type path.** One type test per message type, in the order of the
  fully qualified type names: the form the spike measured. R2 has since
  compared it with a frozen lookup, on a mediator that knows 64 request types
  and on one reference machine. The type tests are the cheaper form up to
  position 31, and at the last position the lookup is ahead on one of the two
  runtimes. The type tests stay. More than 64 request types have not been
  measured. The record is in `docs/performance.md`, under R2. The form is
  private to generated code, so changing it later breaks nothing.
- **Packaging.** The generator gets its own package, which depends on exactly
  the library version it was built with. A project that only updates the
  library then gets no generator it did not ask for. The release workflow does
  not pack the generator yet, and until it does the project is not packable.
- **Language version.** Generated code is written for C# 7.3, without nullable
  annotations, and a test compiles it under that language version. The
  generator itself needs the compiler of Visual Studio 2022 17.8 or of the
  .NET 8 SDK (Roslyn 4.8), or a later one.

The generator's input added two public attributes to the library:
`GeneratedMediatorAttribute` and `GeneratedMediatorIncludeAttribute`.

Of the points the spike did not cover, implementation settled two:

- **Struct messages** are dispatched like any other message type. A struct is
  sealed, so its typed overload uses the static type.
- **Open-generic behaviors under Native AOT.** When dynamic code is
  unavailable, the container refuses to close an open generic registration
  over a value type. With `IPipelineBehavior<,>` registered as an open
  generic, a request whose request type or response type is a struct therefore
  fails under Native AOT. That includes every `IRequest` command, whose
  response is `Unit`. The failure is the container's exception, and it arrives
  through the task that `Send` returns. Requests whose request and response
  are both reference types are not affected. For the others, behaviors are
  registered closed. The generator does not see registrations, so it cannot
  write them; that would need a further attribute and can be added without a
  break. Observed with Microsoft.Extensions.DependencyInjection 10.0.0 on
  .NET 10 and .NET 11. The Native AOT smoke consumer of the generated path
  checks both cases on .NET 10.

Still open: more than 64 message types on the runtime-type path (R2),
singleton handlers (R5), arm64, and the reference machines for the numbers of
the spike.

## Consequences

- **Public API.** About two infrastructure types are added, and frozen once
  1.2.0 ships. Five unreleased types are removed. Attributes that the
  generator's input may need are counted in the generator PR.
- **AOT.** DI gets an AOT-clean path. It becomes a supported claim only when CI
  publishes and runs a Native AOT consumer of the generated path, as it does
  for builder mode. README and roadmap statements change then, not before.
- **Performance is not yet shown for this layout.** The spike measured the core
  in the same assembly as the mediator; the library adds an assembly boundary.
  The PR that adds the core measures the real layout on the benchmark harness,
  and with it the catch at the entry of `Send`. If the gain does not survive,
  this ADR is reopened before 1.2.0 ships.
- **One mediator per application.** It has to know every message type the
  application dispatches. Dispatch tables from several assemblies could have
  been combined at registration time; overloads cannot.
- **Typed overloads have a limited reach.** Code that cannot reference the
  generated class, such as a class library that only knows `IMediator`, takes
  the runtime-type path. It still gets the gains of the core.
- **The generator and the library are released together** and versioned as
  one.
- **Tests.** The invariant tests gain the generated path as a mode, and the
  generator's output is tested by running them against generated code.
- **Not covered by the spike**, and to be checked during implementation:
  open-generic behaviors under Native AOT, in particular with value-type
  responses such as `Unit`; struct messages; dozens of message types on the
  runtime-type path; singleton handlers (R5); arm64 and the reference
  machines.
- **Order of work.**
  1. A test that pins where a failure of `Send` surfaces.
  2. The core in the library, measured.
  3. The generator, with its diagnostics and tests.
  4. The Native AOT smoke consumer for the generated path.
  5. Removal of the dispatch-table API and of the R1 spike project.
  6. README, roadmap and samples.

  Moving container mode onto the core can follow step 2 at any point.

## Credits

A mediator class emitted into the consumer's assembly, with an overload per
message type, is the approach of martinothamar/Mediator, which the R1 spike
measured against (version 3.0.2, MIT). The implementation here is written from
scratch against this library's own code and public API.
