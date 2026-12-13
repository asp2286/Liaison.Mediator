# Liaison.Mediator.SourceGenerators

Compile-time dispatch for [Liaison.Mediator](https://www.nuget.org/packages/Liaison.Mediator) in dependency-injection mode.

`services.AddMediator()` finds the handler for a message by building generic types at runtime, which Native AOT cannot do. This package generates that lookup at build time instead, so DI-mode `Send` and `Publish` run under Native AOT and trimming with no reflection and no IL warnings.

## Installation

```bash
dotnet add package Liaison.Mediator
dotnet add package Liaison.Mediator.SourceGenerators
```

Both packages are published together and share a version number. Requires the .NET 8 SDK (or Visual Studio 2022 17.8) or later.

## Usage

Handlers are registered exactly as before. The only change is the argument to `AddMediator`:

```csharp
using Liaison.Mediator;
using Liaison.Mediator.Generated;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();

services.AddScoped<IRequestHandler<Ping, string>, PingHandler>();
services.AddScoped<INotificationHandler<Pinged>, PingedHandler>();
services.AddMediator(LiaisonMediatorDispatch.Table);
```

`LiaisonMediatorDispatch` is generated into the project that references this package. Its table has one entry for every non-abstract class, record or struct in that project that implements `IRequest<TResponse>`, `IRequest` or `INotification`.

## Message types from other assemblies

Only types declared in the project itself are discovered. Opt in a message type from a referenced assembly, or a closed construction of a generic message type, with an assembly-level attribute:

```csharp
[assembly: LiaisonMediatorInclude(typeof(Contracts.CreateOrder))]
[assembly: LiaisonMediatorInclude(typeof(Envelope<OrderShipped>))]
```

Dispatching a type that has no entry throws `InvalidOperationException` naming the type. The table never falls back to reflection.

## Diagnostics

| ID | Severity | Meaning |
| --- | --- | --- |
| `LIAISONGEN001` | Warning | A generic message type has no single closed type, so it gets no entry. Include the closed constructions you dispatch, or mark the type `abstract` if it is only a base class. |
| `LIAISONGEN002` | Warning | A message type nested in a generic type gets no entry. Move it out, or include its closed constructions. |
| `LIAISONGEN003` | Warning | A type implements `IRequest<TResponse>` for several response types, so no request entry is generated. Use one request type per response type. |
| `LIAISONGEN004` | Warning | A message type, or its response type, is private, protected or file-local and cannot be referenced from generated code. Make it `internal` or `public`. |
| `LIAISONGEN005` | Error | `[LiaisonMediatorInclude]` names a type that cannot be dispatched: an interface, an abstract class, an unbound generic, or a type that is not a message. |

Full documentation: https://github.com/asp2286/Liaison.Mediator
