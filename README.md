# Liaison.Mediator

[![NuGet](https://img.shields.io/nuget/v/Liaison.Mediator.svg)](https://www.nuget.org/packages/Liaison.Mediator/)
[![NuGet (prerelease)](https://img.shields.io/nuget/vpre/Liaison.Mediator.svg)](https://www.nuget.org/packages/Liaison.Mediator/)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Liaison.Mediator.svg)](https://www.nuget.org/packages/Liaison.Mediator/)

**NuGet package:** https://www.nuget.org/packages/Liaison.Mediator

Liaison.Mediator is a lightweight mediator library for .NET that keeps the familiar request/response and notification patterns of [MediatR](https://github.com/jbogard/MediatR) without requiring assembly scanning. Handlers are registered explicitly via a fluent builder so the runtime footprint stays small and configuration is fully deterministic.

## Features

- **Explicit registration (default)** – Use `MediatorBuilder` to register request and notification handlers without reflection or assembly scanning.
- **Request/response messaging** – Define requests by implementing `IRequest<TResult>` and handle them through `IRequestHandler<TRequest, TResult>` implementations.
- **Notifications** – Broadcast one-way messages by implementing `INotification` and attaching one or more `INotificationHandler<TNotification>` instances.
- **Unit result helper** – Return `Unit.Value` from commands that do not need to return data.
- **Microsoft.Extensions.DependencyInjection integration** – Wire `IMediator` into `IServiceCollection` and let DI construct handlers. An optional convenience overload can scan assemblies, but only as an opt-in helper for rapid prototyping or migration.

## Why Liaison.Mediator

- Explicit registration remains the default and recommended approach (`MediatorBuilder` or registering handlers in DI).
- No required assembly scanning; scanning is provided only as an opt-in convenience overload.
- Deterministic configuration (no hidden handler discovery).
- Keep startup predictable: builder mode uses no reflection and is CI-verified under Native AOT; DI-mode dispatch declares its runtime reflection explicitly via `[RequiresDynamicCode]`.

## When to prefer MediatR

- You want the larger ecosystem (integrations, extensions, examples, community support).
- You rely on MediatR-specific conventions or extension patterns beyond a minimal core API.
- You prefer feature completeness and established defaults over explicit wiring.

## Trade-offs / Non-goals

- `Send` requires exactly one handler per concrete request type (multiple handlers are not supported and result in an error).
- Dispatch is by exact runtime type (no polymorphic/base-type fallback for requests or notifications).
- No built-in complex ordering/priority policies for notification handlers (order is registration/container order).

## Project Direction

This project is intentionally opinionated.
Liaison.Mediator prioritizes predictable behavior over feature parity.
Future evolution and explicit non-goals are documented in the
[Project Direction](docs/roadmap.md).

## Publish semantics

- Current behavior (verified): `MediatorBuilder` publishes handlers sequentially, in the order they were registered; exceptions are fail-fast.
- Current behavior (verified): DI publish enumerates handlers from the container; `INotificationPublisher` controls sequencing (default `ForeachAwaitNotificationPublisher` is sequential/fail-fast; `TaskWhenAllNotificationPublisher` is concurrent and follows `Task.WhenAll` exception aggregation).
- Current behavior (verified): the `CancellationToken` is passed to each handler and publisher; cancellation behavior depends on the handlers/publisher.
- Current behavior (verified): 0 B/op allocations are possible for Publish when handlers are allocation-free and Liaison’s DI publish path can invoke them directly without building per-call execution wrappers.

## Compatibility

- Target frameworks: `netstandard2.0`, `net10.0`, `net11.0`. Projects on other frameworks — including `net8.0` and `net9.0`, which are out of support — resolve the `netstandard2.0` build. The trimming/AOT statements below apply to the `net10.0` and `net11.0` builds: both are analyzer-clean, and the Native AOT smoke test runs on `net10.0`.
- Nullable reference types: enabled.
- Trimming/AOT:
  - Builder mode (`MediatorBuilder`): fully annotated, trim/AOT-analyzer clean, and verified under Native AOT by a CI smoke test.
  - DI mode (`AddMediator()`): marked `[RequiresDynamicCode]` — dispatch builds closed generic wrapper types at runtime, so it is JIT-only today; source-generated registration is planned to make it AOT-clean.
  - Assembly scanning (`AddMediator(params Assembly[])`): additionally marked `[RequiresUnreferencedCode]` — trimming may remove handler types the scan would otherwise discover.
- Versioning: stable releases use semantic versions; breaking changes require a major version bump (see Release flow).

### Future: Abstractions-only package (idea)

Optional idea: an `Abstractions` package containing the core interfaces (`IMediator`, `IRequest<>`, `INotification`, etc.) for large solutions that want to share contracts without referencing the full implementation. No commitment or timeline.

## Getting started

1. Install the `Liaison.Mediator` package from NuGet.
   > Note: The GitHub “Packages” section refers to GitHub Packages.
   > Liaison.Mediator is published on NuGet.org (see the link and badges above).

2. Choose the registration style that fits your app:
   - Build an `IMediator` manually with `MediatorBuilder` for full control over handler wiring.
   - Register handlers with Microsoft.Extensions.DependencyInjection, then call `AddMediator` to let the container construct them.
3. Define your request/notification types and handlers, then start sending messages.

### Manual builder usage

```csharp
var builder = new MediatorBuilder();

builder.RegisterRequestHandler<AddTodo, Todo>(new AddTodoHandler())
       .RegisterNotificationHandler<TodoAdded>(new TodoAddedHandler());

IMediator mediator = builder.Build();

var result = await mediator.Send(new AddTodo("Write docs"));
await mediator.Publish(new TodoAdded(result.Id));
```

### Dependency injection usage

```csharp
var services = new ServiceCollection();

services.AddScoped<IRequestHandler<AddTodo, Todo>, AddTodoHandler>();
services.AddScoped<INotificationHandler<TodoAdded>, TodoAddedHandler>();

services.AddMediator();

using ServiceProvider provider = services.BuildServiceProvider();
using IServiceScope scope = provider.CreateScope();
IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

var result = await mediator.Send(new AddTodo("Write docs"));
await mediator.Publish(new TodoAdded(result.Id));
```

## Samples

Clone the repository and run the sample projects to see the mediator in action with real request and notification types.

| Sample | Demonstrates | Run it |
| --- | --- | --- |
| **ManualBuilderSample** | Building an `IMediator` instance manually and registering handlers without DI. | `dotnet run --project samples/ManualBuilderSample` |
| **DependencyInjectionSample** | Wiring handlers with `IServiceCollection` and requesting `IMediator` from the container. | `dotnet run --project samples/DependencyInjectionSample` |

Each sample writes its output to the console so you can verify handler execution.

## Release flow

- **Stable** – Tag the desired commit with the semantic version (for example `1.2.3`) and push the tag to publish the exact build.
- **Release candidates** – Tag a prerelease version such as `1.2.3-rc.1` and push the tag; any commit that contains this tag-driven workflow qualifies (any commit on `main` after its introduction, or a feature branch based on it). The tag is the version; nothing is computed from commit messages.
- Pushes to `main` do not publish packages.

## Project layout

- `src/Liaison.Mediator` – Library source, including interfaces like [`IMediator`](src/Liaison.Mediator/IMediator.cs) and the [`MediatorBuilder`](src/Liaison.Mediator/MediatorBuilder.cs).
- `tests/Liaison.Mediator.Tests` – xUnit test project with coverage for core scenarios.

<!-- BENCHMARKS:BEGIN -->
## Benchmarks

These are microbenchmarks. The handlers complete synchronously and do no work, so a number here is the cost of the dispatch around a handler, not the speed of an application. Liaison is built from the source of this repository as it was at the time of a run, not from a released package. What each scenario measures, which versions of the other libraries the harness pins and how to run it are in [benchmarks/README.md](benchmarks/README.md).

All mediators are resolved from a DI scope, with the same handler lifetime and a sequential publisher. Run dates are in UTC.

- **Liaison**: the mediator that `AddMediator()` registers.

<details open>
<summary><b>Ryzen 9 7940HS: Windows 11 Pro, x64, net8.0, run of 2026-01-24</b></summary>

Calls through `IMediator`, mean time in nanoseconds:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_DI/Send | 75.94 | 94.03 |
| Send_DI_Pipeline/Send (BehaviorCount=2) | 133.1 | 155.6 |
| Send_DI_Pipeline/Send (BehaviorCount=5) | 128.5 | 194.3 |
| Send_DI_Pipeline/Send (BehaviorCount=10) | 146.1 | 330.2 |

Calls through `IMediator`, allocated bytes:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_DI/Send | 240 | 312 |
| Send_DI_Pipeline/Send (BehaviorCount=2) | 368 | 560 |
| Send_DI_Pipeline/Send (BehaviorCount=5) | 368 | 896 |
| Send_DI_Pipeline/Send (BehaviorCount=10) | 368 | 1456 |

</details>

<details>
<summary><b>Apple M3: macOS, arm64, net8.0, run of 2026-01-24</b></summary>

Calls through `IMediator`, mean time in nanoseconds:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_DI/Send | 74.92 | 92.1 |
| Send_DI_Pipeline/Send (BehaviorCount=2) | 118.6 | 153.2 |
| Send_DI_Pipeline/Send (BehaviorCount=5) | 122.5 | 216.3 |
| Send_DI_Pipeline/Send (BehaviorCount=10) | 136 | 301.3 |

Calls through `IMediator`, allocated bytes:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_DI/Send | 240 | 312 |
| Send_DI_Pipeline/Send (BehaviorCount=2) | 368 | 560 |
| Send_DI_Pipeline/Send (BehaviorCount=5) | 368 | 896 |
| Send_DI_Pipeline/Send (BehaviorCount=10) | 368 | 1456 |

</details>

<details>
<summary><b>Raspberry Pi 5 (Cortex-A76 x4): Ubuntu 24.04.3 LTS, arm64, net8.0, run of 2026-01-24</b></summary>

Calls through `IMediator`, mean time in nanoseconds:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_DI/Send | 345.8 | 435.8 |
| Send_DI_Pipeline/Send (BehaviorCount=2) | 536.7 | 705.7 |
| Send_DI_Pipeline/Send (BehaviorCount=5) | 567 | 887.9 |
| Send_DI_Pipeline/Send (BehaviorCount=10) | 627.1 | 1222.5 |

Calls through `IMediator`, allocated bytes:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_DI/Send | 240 | 312 |
| Send_DI_Pipeline/Send (BehaviorCount=2) | 368 | 560 |
| Send_DI_Pipeline/Send (BehaviorCount=5) | 368 | 896 |
| Send_DI_Pipeline/Send (BehaviorCount=10) | 368 | 1456 |

</details>

## Builder mode

Not a like-for-like comparison. Liaison runs in builder mode, without a DI container. MediatR has no such mode, so it runs in its closest equivalent: the mediator and its handlers held as singletons in a container. Do not read these rows next to the DI rows above.

<details open>
<summary><b>Ryzen 9 7940HS: Windows 11 Pro, x64, net8.0, run of 2026-01-24</b></summary>

Calls through `IMediator`, mean time in nanoseconds:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_SingleHandler/Send | 67.52 | 86.16 |
| Publish_MultiHandler/Publish (HandlerCount=2) | 34.08 | 93.98 |
| Publish_MultiHandler/Publish (HandlerCount=5) | 42.36 | 152.5 |
| Publish_MultiHandler/Publish (HandlerCount=10) | 61.34 | 230.63 |

Calls through `IMediator`, allocated bytes:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_SingleHandler/Send | 272 | 312 |
| Publish_MultiHandler/Publish (HandlerCount=2) | 32 | 392 |
| Publish_MultiHandler/Publish (HandlerCount=5) | 32 | 776 |
| Publish_MultiHandler/Publish (HandlerCount=10) | 32 | 1416 |

</details>

<details>
<summary><b>Apple M3: macOS, arm64, net8.0, run of 2026-01-24</b></summary>

Calls through `IMediator`, mean time in nanoseconds:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_SingleHandler/Send | 57.13 | 76.91 |
| Publish_MultiHandler/Publish (HandlerCount=2) | 26.63 | 87.7 |
| Publish_MultiHandler/Publish (HandlerCount=5) | 36.96 | 162.42 |
| Publish_MultiHandler/Publish (HandlerCount=10) | 51.83 | 258.49 |

Calls through `IMediator`, allocated bytes:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_SingleHandler/Send | 272 | 312 |
| Publish_MultiHandler/Publish (HandlerCount=2) | 32 | 392 |
| Publish_MultiHandler/Publish (HandlerCount=5) | 32 | 776 |
| Publish_MultiHandler/Publish (HandlerCount=10) | 32 | 1416 |

</details>

<details>
<summary><b>Raspberry Pi 5 (Cortex-A76 x4): Ubuntu 24.04.3 LTS, arm64, net8.0, run of 2026-01-24</b></summary>

Calls through `IMediator`, mean time in nanoseconds:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_SingleHandler/Send | 286.6 | 402.9 |
| Publish_MultiHandler/Publish (HandlerCount=2) | 105.4 | 399.3 |
| Publish_MultiHandler/Publish (HandlerCount=5) | 137.5 | 711.1 |
| Publish_MultiHandler/Publish (HandlerCount=10) | 218.4 | 1173.5 |

Calls through `IMediator`, allocated bytes:

| Scenario | Liaison | MediatR |
| --- | ---: | ---: |
| Send_SingleHandler/Send | 272 | 312 |
| Publish_MultiHandler/Publish (HandlerCount=2) | 32 | 392 |
| Publish_MultiHandler/Publish (HandlerCount=5) | 32 | 776 |
| Publish_MultiHandler/Publish (HandlerCount=10) | 32 | 1416 |

</details>
<!-- BENCHMARKS:END -->

## License and ownership

This project is released under the MIT License and is developed and maintained by **INNOVATIVE INFLUENCE TECHNOLOGY, LLC**. See [LICENSE](LICENSE) for full terms.
