# CLAUDE.md

Guidance for AI agents working in this repository. This file is loaded into every session, so keep it short and current. Volatile facts (versions, benchmark numbers, known gaps, research status) do not belong here; they live in `docs/roadmap.md`, `docs/adr/`, `docs/performance.md` and `benchmarks/results/`.

## Mission

Liaison.Mediator is an open-source (MIT) in-process mediator for .NET: an alternative to MediatR and the other mediator libraries. Priorities, in order. When two conflict, the earlier one wins.

1. **Correct and deterministic.** Dispatch behavior is predictable from the registration code alone.
2. **Fast.** The goal is to be among the fastest mediator implementations available, measured against the current leaders (the source-generated mediators), not only against MediatR.
3. **Minimal.** Small public API, small codebase, few concepts. Every type and every branch has to justify its existence.

## Semantics that must not change

Changing any of these is a breaking change and needs an ADR and a major version.

- **Dispatch key**: the runtime type of the message, exact match (`GetType()`), for both Send and Publish. Never the static type at the call site, never a base type or an interface. A fast path keyed by a static type must confirm that it equals the runtime type, and otherwise take the runtime-type path.
- **Send**: exactly one handler per request type. Zero or several handlers is a configuration error, never resolved by runtime cleverness (no polymorphic dispatch, no priorities).
- **Publish**: handlers run in registration order. The default publisher is sequential and fail-fast. Concurrency exists only as an explicit `INotificationPublisher` choice; the concurrent publisher invokes every handler and aggregates all failures.
- **Publish with no handlers** completes successfully. A message type that an AOT-clean dispatch path does not know at all is a different case: a missing-entry error, which throws.
- **Cancellation**: the caller's `CancellationToken` reaches every behavior and handler unchanged.
- **Exceptions**: handler and behavior exceptions propagate unchanged. The mediator never swallows them.
- **Lifetimes**: the mediator never caches resolved scoped or transient handler instances. Caching metadata, wrappers and delegates is fine.
- **Registration**: explicit by default. Assembly scanning exists only behind an explicit opt-in overload.
- **AOT**: reflection lives only in annotated paths. An AOT-clean path never falls back to reflection silently; a missing entry throws and names the type and the remedy.
- **Scope**: in-process dispatch only. No transport, retries, scheduling, validation, mapping or result types inside the library.

Each invariant should be pinned by a test. Before changing dispatch code, check that the invariants it touches have one; if a test is missing, add it first, in its own PR.

## Open decisions

Remove an entry once its ADR is accepted.

- **Pipeline behavior order.** Tests pin registration order; the roadmap lists DI-registration order as a non-goal. Do not change this behavior or document it as a contract until the owner decides.

## Open source and licensing

The repository is public and MIT-licensed. Everything committed here, and everything written in issues and PRs, is public and stays in history.

- **Clean-room implementation.** Do not copy or adapt code from other mediator libraries, whatever their license. Reading them to understand an approach is fine; the implementation here is written from scratch. If a technique comes from a specific project or article, credit it in the ADR.
- **Dependencies.** A dependency of a shipped package must be under a permissive license (MIT, Apache-2.0, BSD). Check the license of the exact version before proposing it, and state it in the PR.
- **Benchmark-only dependencies.** Competitors are referenced from `benchmarks/` only, never from `src/`. Check the license of the exact version before adding or upgrading one.
- **MediatR.** Versions before 13 are under their original permissive license. Versions 13 and later are dual-licensed and may be used here only under RPL-1.5, as research (benchmarking). Never register for a Lucky Penny license key, never accept their commercial license agreement, and never add a license key or the `MEDIATR_LICENSE_KEY` / `LUCKYPENNY_LICENSE_KEY` variables to code, CI or docs: that agreement forbids disclosing benchmark results and competitive use. Do not modify, vendor or redistribute MediatR code.
- **Vendored code.** If third-party code must be copied in, keep its license header and add an entry to `THIRD-PARTY-NOTICES.md`. Ask the owner first.
- **Nothing private in public artifacts.** No secrets, tokens, client or employer names, private repository names, or local machine paths in code, tests, docs, commit messages, PR descriptions or benchmark result files.
- **No per-file license headers** unless the repository already uses them.
- **External contributions** follow `CONTRIBUTING.md` and are accepted under the MIT license. A contributor's PR gets the same review bar as an agent's.
- **Claims about competitors** in README and docs are factual, sourced from reproducible benchmarks with pinned versions, and neutral in tone.

## Design rules

- Released public API is additive-only within a major version. Public API that exists only in `main` and has never shipped in a stable release is not frozen. Prefer `internal`. A new public type needs an answer to "what breaks if this stays internal?".
- No abstraction without a second real implementation or a seam that tests actually need. No `IThing` / `ThingService` / `ThingManager` chains.
- No new package dependencies in the core library without the owner's approval.
- A fast path costs code. It stays only while it shows a measured gain on a current runtime: at least 5% mean time or a removed allocation, with non-overlapping confidence intervals. When the gain disappears, delete the path.
- Generated code is readable and emitted in deterministic order.
- The build is zero-warning, including the trim and AOT analyzers on net8.0+. Annotations may not be weakened. Every `UnconditionalSuppressMessage` carries a justification that states the invariant it relies on.
- `netstandard2.0` must keep building and working.
- No `AllowUnsafeBlocks`, native assets or P/Invoke in shipping code until an ADR accepts them (R6 in `docs/performance.md`). Experiments live under `benchmarks/`.
- Comments state invariants and reasons, not what the next line does.

## Performance work

Rules for any change motivated by speed or allocations. The target benchmark harness (competitors, scenarios, runtimes), the known gaps and the research backlog are in `docs/performance.md`.

- **Measure first.** No performance claim and no performance-motivated change without BenchmarkDotNet results from before and after, taken on the same machine in the same session. Report mean, allocated bytes and ratio in the PR.
- **Numbers come from the reference machines.** The owner takes them there (`benchmarks/README.md`). A session that runs anywhere else, such as a cloud container or CI, does not measure and quotes no numbers of its own: it delivers the harness code, the exact commands and a pass showing that every row runs. A performance-motivated change waits for those numbers before it merges.
- **Harness before optimization.** If the harness lacks the scenario or competitor a change needs, add it first, in its own PR.
- **Compare like with like.** DI against DI, with the same handler lifetime and the same publish strategy. Builder mode against the competitor's closest equivalent, labeled as such. Never put a builder-mode number next to a competitor's DI number under one headline.
- **Always include a direct-call baseline**: the handler invoked with no mediator at all. It shows how much overhead is left to remove.
- **Hot-path targets.** Not all are met today; the gap list is in `docs/performance.md`. A PR must not add a new violation.
  - The mediator adds no allocations of its own when a handler completes synchronously.
  - No closures, LINQ, boxing or `params` arrays.
  - No async state machine on synchronous completion.
  - No `Type`-keyed dictionary lookup where the type is statically known and confirmed equal to the runtime type.
- **Honest framing**: a nanosecond-level win in a microbenchmark is not an application-level win. Say which of the two a number is.
- README benchmark tables are produced by the tooling in `benchmarks/` from result files. Never edit them by hand.

## Layout and commands

Verify against the tree before relying on this section, and update it when the structure changes.

```
src/Liaison.Mediator/               core library
src/Liaison.Mediator.SourceGenerators/      source generator: implements IMediator in a class marked [GeneratedMediator] (ADR-002)
tests/Liaison.Mediator.Tests/       unit tests; Invariants/ pins the semantics above, one class per invariant
tests/Liaison.Mediator.Tests.NetStandard/   the same tests, run against the netstandard2.0 build
tests/Liaison.Mediator.SourceGenerators.Tests/   generator tests: known types, diagnostics, generated text
tests/Benchmarks.SummaryGen.Tests/  tests of the summary tool in benchmarks/tools
tests/Benchmarks.ReadmeUpdater.Tests/   tests of the README updater in benchmarks/tools; one holds the root README to the tool's output
tests/AotSmokeTest/                 Native AOT smoke consumer (builder mode)
tests/AotSmokeTest.Generated/       Native AOT smoke consumer (generated mediator)
samples/                            ManualBuilderSample, DependencyInjectionSample
benchmarks/                         BenchmarkDotNet project, README updater, results/
docs/roadmap.md                     direction and non-goals
docs/performance.md                 benchmark harness target, known gaps, research backlog
docs/adr/                           decision records
.github/workflows/                  ci.yml (PR gate), publish.yml (tag-driven release)
```

```
dotnet build Liaison.Mediator.sln -c Release
dotnet test -c Release
dotnet pack src/Liaison.Mediator/Liaison.Mediator.csproj -c Release
dotnet publish tests/AotSmokeTest -c Release -r <rid>      # then run the native binary; exit code 0 = pass
dotnet publish tests/AotSmokeTest.Generated -c Release -r <rid>      # the same, for the generated mediator
dotnet run -c Release --project benchmarks/Liaison.Mediator.Benchmarks --framework <tfm> -- --filter "*"
```

Windows note: a local Native AOT publish can fail in ILCompiler's toolchain discovery. Run it from a Visual Studio developer (vcvars) environment with `-p:IlcUseEnvironmentalTools=true`; the output then lands under `bin\x64\`. CI on Linux is the enforced gate.

## Workflow

- **One PR, one concern.** Anything else you notice goes into the PR description under "Out of scope, observed". Do not fix it in place.
- **Do not commit, push or open a PR unless the task says so.** Otherwise leave the changes in the working tree for review.
- **No `Co-authored-by` or other agent-attribution trailers** in commit messages.
- **Bug fixes come with a test that fails on the old code.** State in the PR that you checked this.
- **Never edit an existing test to make it pass.** If a behavior-preserving change breaks a test, stop and report.
- **When a test must pin current behavior you think is wrong**, pin what the code does and flag it. Do not change the behavior inside an unrelated PR.
- **Verify version-specific facts** (SDK behavior, analyzer IDs, Roslyn and GitHub Actions APIs) against primary documentation or by running the tool, not from memory.
- **Documentation claims are code-backed.** README, roadmap and ADR statements about AOT, trimming and performance must match what the code and CI demonstrate, per mode (builder, DI, scanning).
- **Decisions get an ADR** in `docs/adr/`: context, options, decision, consequences. Fixed decisions are not reopened inside an implementation task.
- **If the task conflicts with this file or an accepted ADR, stop and ask.**

## Releases

The tag is the version: `X.Y.Z` for stable, `X.Y.Z-rc.N` for a prerelease, no `v` prefix. The publish workflow runs from the tagged commit and gates on the test suite; pushes to `main` publish nothing. Tags are pushed by the owner only. Details are in `CONTRIBUTING.md` and `.github/workflows/publish.yml`.
