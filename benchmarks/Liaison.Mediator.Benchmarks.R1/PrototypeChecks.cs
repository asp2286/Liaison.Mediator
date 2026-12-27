using System.Reflection;
using Liaison.Mediator.Benchmarks.R1.LibraryCore;
using Liaison.Mediator.Benchmarks.R1.Messages;
using Liaison.Mediator.Benchmarks.R1.Prototypes;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R1;

/// <summary>
/// Self-checks for the prototypes: a prototype that breaks a dispatch invariant must not be measured.
/// </summary>
/// <remarks>
/// <para>
/// Every check runs against the library's own modes as well. They are the control: a check that
/// fails there is a wrong check. Where the modes are meant to differ, the check says so.
/// </para>
/// <para>
/// The mediator over the library's typed core is checked here too. The library's tests cover that
/// core on the JIT; under Native AOT these checks are what runs it.
/// </para>
/// </remarks>
internal static class PrototypeChecks
{
    private static readonly CheckedShape[] s_shapes =
    [
        new("container mode (library)", Shapes.AddContainerMode, KnowsItsMessageTypes: false, SendFailsThroughTheTask: true, WrapsConfigurationErrors: true),
        new("table mode (library)", Shapes.AddLibraryTable, KnowsItsMessageTypes: true, SendFailsThroughTheTask: true),
        new("typed table (prototype)", Shapes.AddTypedTable, KnowsItsMessageTypes: true, SendFailsThroughTheTask: false),
        new("generated mediator (prototype)", Shapes.AddGenerated, KnowsItsMessageTypes: true, SendFailsThroughTheTask: false),
        new("generated mediator, lookup (prototype)", Shapes.AddGeneratedLookup, KnowsItsMessageTypes: true, SendFailsThroughTheTask: false),
        new("generated mediator (library core)", Shapes.AddLibraryCore, KnowsItsMessageTypes: true, SendFailsThroughTheTask: true),
        new("generated mediator, inline cast (library core)", Shapes.AddLibraryCoreInline, KnowsItsMessageTypes: true, SendFailsThroughTheTask: true),
        new("generated mediator, cast and helper (library core)", Shapes.AddLibraryCoreAs, KnowsItsMessageTypes: true, SendFailsThroughTheTask: true),
    ];

    /// <summary>
    /// Runs every check and reports each failure. Returns the number of failed checks.
    /// </summary>
    public static int Run(TextWriter output)
    {
        var run = new CheckRun(output);
        foreach (var shape in s_shapes)
        {
            if (!shape.KnowsItsMessageTypes && !Shapes.ContainerModeAvailable)
            {
                output.WriteLine($"skipped: {shape.Name} needs dynamic code");
                continue;
            }

            run.Shape = shape.Name;
            CheckThroughInterface(run, shape);
        }

        run.Shape = "generated mediator, typed overloads (prototype)";
        CheckTypedOverloads(
            run,
            Shapes.AddGenerated,
            static scope => new PrototypeOverloads(scope.ServiceProvider.GetRequiredService<GeneratedMediator>()),
            sendFailsThroughTheTask: false);

        run.Shape = "generated mediator, typed overloads (library core)";
        CheckTypedOverloads(
            run,
            Shapes.AddLibraryCore,
            static scope => new LibraryCoreOverloads(scope.ServiceProvider.GetRequiredService<LibraryCoreMediator>()),
            sendFailsThroughTheTask: true);

        output.WriteLine($"{run.Passed} checks passed, {run.Failed} failed.");
        return run.Failed;
    }

    /// <summary>
    /// Runs every check and throws if one fails. Returns the report, on one line, for the log.
    /// </summary>
    public static string RunOrThrow()
    {
        var output = new StringWriter();
        if (Run(output) != 0)
        {
            throw new InvalidOperationException("Prototype self-checks failed:" + Environment.NewLine + output);
        }

        return output.ToString().ReplaceLineEndings(" ").Trim();
    }

    private static void CheckThroughInterface(CheckRun run, CheckedShape shape)
    {
        run.Check("Send returns the handler's response", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            var response = await Mediator(scope).Send(new Ping(1));
            Expect(response == new Pong(2), $"response was {response}");
        });

        run.Check("Send without a handler is a configuration error", async () =>
        {
            using var provider = Build(shape, static _ => { });
            using var scope = provider.CreateScope();
            var error = await ConfigurationError(shape, () => Mediator(scope).Send(new Ping(1)));
            Expect(error.Message == $"No handler registered for request type '{typeof(Ping).FullName}'.", error.Message);
        });

        run.Check("Send with two handlers is a configuration error", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddTracingPingHandler(services);
                AddTracingPingHandler(services);
            });
            using var scope = provider.CreateScope();
            var error = await ConfigurationError(shape, () => Mediator(scope).Send(new Ping(1)));
            Expect(error.Message == $"Multiple handlers registered for request type '{typeof(Ping).FullName}'.", error.Message);
        });

        run.Check("behaviors run in registration order around the handler", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddTracingPingHandler(services);
                AddBehavior(services, "a");
                AddBehavior(services, "b");
                AddBehavior(services, "c");
            });
            using var scope = provider.CreateScope();
            await Mediator(scope).Send(new Ping(1));
            ExpectEvents(provider, "a>", "b>", "c>", "handler", "<c", "<b", "<a");
        });

        run.Check("a single behavior wraps the handler", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddTracingPingHandler(services);
                AddBehavior(services, "a", calls: 2);
            });
            using var scope = provider.CreateScope();
            await Mediator(scope).Send(new Ping(1));
            ExpectEvents(provider, "a>", "handler", "handler", "<a");
        });

        run.Check("calling next again reruns the rest of the pipeline", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddTracingPingHandler(services);
                AddBehavior(services, "a", calls: 2);
                AddBehavior(services, "b");
                AddBehavior(services, "c");
            });
            using var scope = provider.CreateScope();
            await Mediator(scope).Send(new Ping(1));
            ExpectEvents(provider, "a>", "b>", "c>", "handler", "<c", "<b", "b>", "c>", "handler", "<c", "<b", "<a");
        });

        run.Check("a pipeline longer than five behaviors keeps its order", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddTracingPingHandler(services);
                foreach (var name in new[] { "a", "b", "c", "d", "e", "f", "g" })
                {
                    AddBehavior(services, name);
                }
            });
            using var scope = provider.CreateScope();
            await Mediator(scope).Send(new Ping(1));
            ExpectEvents(provider,
                "a>", "b>", "c>", "d>", "e>", "f>", "g>", "handler", "<g", "<f", "<e", "<d", "<c", "<b", "<a");
        });

        run.Check("the caller's token reaches every behavior and the handler", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddTracingPingHandler(services);
                AddBehavior(services, "a");
                AddBehavior(services, "b");
            });
            using var scope = provider.CreateScope();
            using var source = new CancellationTokenSource();
            await Mediator(scope).Send(new Ping(1), source.Token);
            var tokens = provider.GetRequiredService<Trace>().Tokens;
            Expect(tokens.Count == 3, $"{tokens.Count} tokens seen");
            Expect(tokens.TrueForAll(token => token == source.Token), "a token differs from the caller's");
        });

        run.Check("the caller's token reaches a handler that has no behaviors", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            using var source = new CancellationTokenSource();
            await Mediator(scope).Send(new Ping(1), source.Token);
            var tokens = provider.GetRequiredService<Trace>().Tokens;
            Expect(tokens.Count == 1 && tokens[0] == source.Token, "the handler saw a different token");
        });

        run.Check("a handler's exception propagates unchanged", async () =>
        {
            var failure = new InvalidTimeZoneException("from the handler");
            using var provider = Build(shape, services =>
                services.AddScoped<IRequestHandler<Ping, Pong>>(_ => new FailingPingHandler(failure)));
            using var scope = provider.CreateScope();
            var error = await Throws<InvalidTimeZoneException>(() => Mediator(scope).Send(new Ping(1)));
            Expect(ReferenceEquals(error, failure), "a different exception instance arrived");
        });

        run.Check("a transient handler is resolved for every Send", async () =>
        {
            using var provider = Build(shape, static services =>
                services.AddTransient<IRequestHandler<Ping, Pong>>(
                    static inner => new TracingPingHandler(inner.GetRequiredService<Trace>())));
            using var scope = provider.CreateScope();
            var mediator = Mediator(scope);
            await mediator.Send(new Ping(1));
            await mediator.Send(new Ping(1));
            var instances = provider.GetRequiredService<Trace>().Instances;
            Expect(instances.Count == 2 && !ReferenceEquals(instances[0], instances[1]), "the handler instance was reused");
        });

        run.Check("a scoped handler is one instance per scope", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using (var first = provider.CreateScope())
            {
                var mediator = Mediator(first);
                await mediator.Send(new Ping(1));
                await mediator.Send(new Ping(1));
            }

            using (var second = provider.CreateScope())
            {
                await Mediator(second).Send(new Ping(1));
            }

            var instances = provider.GetRequiredService<Trace>().Instances;
            Expect(instances.Count == 3, $"{instances.Count} handler calls seen");
            Expect(ReferenceEquals(instances[0], instances[1]), "two instances within one scope");
            Expect(!ReferenceEquals(instances[1], instances[2]), "one instance across two scopes");
        });

        run.Check("a request typed as its interface dispatches on the runtime type", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            IRequest<Pong> request = new Ping(1);
            var response = await Mediator(scope).Send(request);
            Expect(response == new Pong(2), $"response was {response}");
        });

        run.Check("a covariant call site gets the handler's response", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            var response = await Mediator(scope).Send<object>(new Ping(1));
            Expect(response is Pong { Value: 2 }, $"response was {response}");
        });

        run.Check("a subclass of a request type is a different message", async () =>
        {
            using var provider = Build(shape, AddOpenRequestHandler);
            using var scope = provider.CreateScope();
            var mediator = Mediator(scope);
            var response = await mediator.Send(new OpenRequest(1));
            Expect(response == new Pong(2), $"response was {response}");

            var error = await ConfigurationError(shape, () => mediator.Send(new DerivedOpenRequest(1)));
            Expect(error.Message.Contains(typeof(DerivedOpenRequest).FullName!), error.Message);
            ExpectEvents(provider, "handler");
        });

        run.Check("an unknown request type is an error that names the type", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            var error = await ConfigurationError(shape, () => Mediator(scope).Send(new UnknownRequest(1)));
            Expect(error.Message.Contains(typeof(UnknownRequest).FullName!), error.Message);
        });

        run.Check("Publish runs handlers in registration order", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddNotificationHandler(services, "a");
                AddNotificationHandler(services, "b");
                AddNotificationHandler(services, "c");
            });
            using var scope = provider.CreateScope();
            await Mediator(scope).Publish(new PingNotification(1));
            ExpectEvents(provider, "a", "b", "c");
        });

        run.Check("the default publisher stops at the first failure", async () =>
        {
            var failure = new InvalidTimeZoneException("from handler b");
            using var provider = Build(shape, services =>
            {
                AddNotificationHandler(services, "a");
                AddNotificationHandler(services, "b", failure);
                AddNotificationHandler(services, "c");
            });
            using var scope = provider.CreateScope();
            var error = await Throws<InvalidTimeZoneException>(() => Mediator(scope).Publish(new PingNotification(1)));
            Expect(ReferenceEquals(error, failure), "a different exception instance arrived");
            ExpectEvents(provider, "a", "b");
        });

        run.Check("Publish without handlers completes", async () =>
        {
            using var provider = Build(shape, static _ => { });
            using var scope = provider.CreateScope();
            await Mediator(scope).Publish(new PingNotification(1));
        });

        run.Check("the caller's token reaches every notification handler", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddNotificationHandler(services, "a");
                AddNotificationHandler(services, "b");
            });
            using var scope = provider.CreateScope();
            using var source = new CancellationTokenSource();
            await Mediator(scope).Publish(new PingNotification(1), source.Token);
            var tokens = provider.GetRequiredService<Trace>().Tokens;
            Expect(tokens.Count == 2 && tokens.TrueForAll(token => token == source.Token), "a token differs from the caller's");
        });

        run.Check("the concurrent publisher runs every handler and aggregates the failures", async () =>
        {
            var first = new InvalidTimeZoneException("from handler a");
            var third = new InvalidTimeZoneException("from handler c");
            using var provider = Build(shape, services =>
            {
                services.AddSingleton<INotificationPublisher, TaskWhenAllNotificationPublisher>();
                AddNotificationHandler(services, "a", first);
                AddNotificationHandler(services, "b");
                AddNotificationHandler(services, "c", third);
            });
            using var scope = provider.CreateScope();
            var task = Mediator(scope).Publish(new PingNotification(1));
            await Throws<InvalidTimeZoneException>(() => task);
            ExpectEvents(provider, "a", "b", "c");
            var failures = task.Exception!.InnerExceptions;
            Expect(failures.Count == 2 && ReferenceEquals(failures[0], first) && ReferenceEquals(failures[1], third),
                $"{failures.Count} failures aggregated");
        });

        run.Check("a custom publisher receives the handlers and decides how they run", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                services.AddSingleton<INotificationPublisher, BackwardsPublisher>();
                AddNotificationHandler(services, "a");
                AddNotificationHandler(services, "b");
                AddNotificationHandler(services, "c");
            });
            using var scope = provider.CreateScope();
            await Mediator(scope).Publish(new PingNotification(1));
            ExpectEvents(provider, "c", "b", "a");
        });

        run.Check("a notification typed as its interface dispatches on the runtime type", async () =>
        {
            using var provider = Build(shape, static services => AddNotificationHandler(services, "a"));
            using var scope = provider.CreateScope();
            INotification notification = new PingNotification(1);
            await Mediator(scope).Publish(notification);
            ExpectEvents(provider, "a");
        });

        // The modes are meant to differ here. Container mode asks the container and finds no handlers,
        // which is a successful Publish. A path that is AOT-clean because it was told its message types
        // in advance treats a type it was not told about as a missing entry.
        run.Check(
            shape.KnowsItsMessageTypes
                ? "an unknown notification type is a missing entry"
                : "an unknown notification type has no handlers and completes",
            async () =>
            {
                using var provider = Build(shape, static _ => { });
                using var scope = provider.CreateScope();
                var mediator = Mediator(scope);
                INotification untyped = new UnknownNotification(1);
                if (!shape.KnowsItsMessageTypes)
                {
                    await mediator.Publish(new UnknownNotification(1));
                    await mediator.Publish(untyped);
                    return;
                }

                var typedError = await Throws<InvalidOperationException>(() => mediator.Publish(new UnknownNotification(1)));
                Expect(typedError.Message.Contains(typeof(UnknownNotification).FullName!), typedError.Message);
                var untypedError = await Throws<InvalidOperationException>(() => mediator.Publish(untyped));
                Expect(untypedError.Message.Contains(typeof(UnknownNotification).FullName!), untypedError.Message);
            });

        run.Check("null messages are rejected", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            var mediator = Mediator(scope);
            await Throws<ArgumentNullException>(() => mediator.Send<Pong>(null!));
            await Throws<ArgumentNullException>(() => mediator.Publish<PingNotification>(null!));
        });

        // The shapes differ here, and this check pins what each one does.
        // The library's Send is an async method, so whatever is thrown inside it arrives through the
        // task it returns. The prototypes hand back the handler's task without a state machine of
        // their own, so what is thrown before a task exists leaves the Send call itself. A caller
        // that awaits the call directly sees no difference; one that starts several sends and awaits
        // them together does. ADR-002 settled it for the generated path: a failure of Send never
        // leaves the call. The library's typed core catches at its entry, and the mediator over it
        // returns a failed task for what it detects itself.
        run.Check(
            shape.SendFailsThroughTheTask
                ? "what Send throws before a task exists arrives through the task"
                : "what Send throws before a task exists leaves the Send call",
            async () =>
            {
                var atTheCall = !shape.SendFailsThroughTheTask;

                using (var provider = Build(shape, static services =>
                    services.AddScoped<IRequestHandler<Ping, Pong>>(static _ => new ThrowingPingHandler())))
                using (var scope = provider.CreateScope())
                {
                    var mediator = Mediator(scope);
                    Expect(await FailsAtTheCall(() => mediator.Send(new Ping(1))) == atTheCall, "a handler that throws");
                }

                using (var provider = Build(shape, static services =>
                {
                    AddTracingPingHandler(services);
                    services.AddScoped<IPipelineBehavior<Ping, Pong>>(static _ => new ThrowingBehavior());
                }))
                using (var scope = provider.CreateScope())
                {
                    var mediator = Mediator(scope);
                    Expect(await FailsAtTheCall(() => mediator.Send(new Ping(1))) == atTheCall, "a behavior that throws");
                }

                using (var provider = Build(shape, static _ => { }))
                using (var scope = provider.CreateScope())
                {
                    var mediator = Mediator(scope);
                    Expect(await FailsAtTheCall(() => mediator.Send(new Ping(1))) == atTheCall, "a request without a handler");
                    Expect(await FailsAtTheCall(() => mediator.Send(new UnknownRequest(1))) == atTheCall, "an unknown request type");
                    Expect(await FailsAtTheCall(() => mediator.Send<Pong>(null!)) == atTheCall, "a null request");
                }
            });
    }

    private static void CheckTypedOverloads(
        CheckRun run,
        Func<IServiceCollection, IServiceCollection> add,
        Func<IServiceScope, TypedOverloads> overloads,
        bool sendFailsThroughTheTask)
    {
        var shape = new CheckedShape("generated mediator", add, KnowsItsMessageTypes: true, sendFailsThroughTheTask);

        run.Check("Send returns the handler's response", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            var response = await overloads(scope).Send(new Ping(1));
            Expect(response == new Pong(2), $"response was {response}");
        });

        run.Check("Send without a handler is a configuration error", async () =>
        {
            using var provider = Build(shape, static _ => { });
            using var scope = provider.CreateScope();
            var error = await Throws<InvalidOperationException>(() => overloads(scope).Send(new Ping(1)));
            Expect(error.Message == $"No handler registered for request type '{typeof(Ping).FullName}'.", error.Message);
        });

        run.Check("calling next again reruns the rest of the pipeline", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddTracingPingHandler(services);
                AddBehavior(services, "a", calls: 2);
                AddBehavior(services, "b");
            });
            using var scope = provider.CreateScope();
            await overloads(scope).Send(new Ping(1));
            ExpectEvents(provider, "a>", "b>", "handler", "<b", "b>", "handler", "<b", "<a");
        });

        run.Check("a subclass passed to a typed overload is a different message", async () =>
        {
            using var provider = Build(shape, AddOpenRequestHandler);
            using var scope = provider.CreateScope();
            var mediator = overloads(scope);
            var response = await mediator.Send(new OpenRequest(1));
            Expect(response == new Pong(2), $"response was {response}");

            OpenRequest derived = new DerivedOpenRequest(1);
            var error = await Throws<InvalidOperationException>(() => mediator.Send(derived));
            Expect(error.Message.Contains(typeof(DerivedOpenRequest).FullName!), error.Message);
            ExpectEvents(provider, "handler");
        });

        run.Check("Publish runs handlers in registration order", async () =>
        {
            using var provider = Build(shape, static services =>
            {
                AddNotificationHandler(services, "a");
                AddNotificationHandler(services, "b");
            });
            using var scope = provider.CreateScope();
            await overloads(scope).Publish(new PingNotification(1));
            ExpectEvents(provider, "a", "b");
        });

        run.Check("null messages are rejected", async () =>
        {
            using var provider = Build(shape, AddTracingPingHandler);
            using var scope = provider.CreateScope();
            var mediator = overloads(scope);
            await Throws<ArgumentNullException>(() => mediator.Send((Ping)null!));
            await Throws<ArgumentNullException>(() => mediator.Send((OpenRequest)null!));
            await Throws<ArgumentNullException>(() => mediator.Publish((PingNotification)null!));
        });

        run.Check(
            sendFailsThroughTheTask
                ? "what Send throws before a task exists arrives through the task"
                : "what Send throws before a task exists leaves the Send call",
            async () =>
            {
                var atTheCall = !sendFailsThroughTheTask;

                using var provider = Build(shape, static services =>
                    services.AddScoped<IRequestHandler<Ping, Pong>>(static _ => new ThrowingPingHandler()));
                using var scope = provider.CreateScope();
                var mediator = overloads(scope);
                Expect(await FailsAtTheCall(() => mediator.Send(new Ping(1))) == atTheCall, "a handler that throws");
                Expect(await FailsAtTheCall(() => mediator.Send((Ping)null!)) == atTheCall, "a null request");
                Expect(await FailsAtTheCall(() => mediator.Send((OpenRequest)null!)) == atTheCall, "a null request of an open type");
                Expect(await FailsAtTheCall(() => mediator.Send(new DerivedOpenRequest(1))) == atTheCall, "a subclass the mediator does not know");
            });
    }

    private static ServiceProvider Build(CheckedShape shape, Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        services.AddSingleton(static _ => new Trace());
        configure(services);
        shape.Add(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static IMediator Mediator(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IMediator>();

    private static void AddTracingPingHandler(IServiceCollection services)
        => services.AddScoped<IRequestHandler<Ping, Pong>>(
            static provider => new TracingPingHandler(provider.GetRequiredService<Trace>()));

    private static void AddOpenRequestHandler(IServiceCollection services)
        => services.AddScoped<IRequestHandler<OpenRequest, Pong>>(
            static provider => new TracingOpenRequestHandler(provider.GetRequiredService<Trace>()));

    private static void AddBehavior(IServiceCollection services, string name, int calls = 1)
        => services.AddScoped<IPipelineBehavior<Ping, Pong>>(
            provider => new TracingBehavior(provider.GetRequiredService<Trace>(), name, calls));

    private static void AddNotificationHandler(IServiceCollection services, string name, Exception? failure = null)
        => services.AddScoped<INotificationHandler<PingNotification>>(
            provider => new TracingNotificationHandler(provider.GetRequiredService<Trace>(), name, failure));

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new CheckFailedException(message);
        }
    }

    private static void ExpectEvents(ServiceProvider provider, params string[] expected)
    {
        var actual = provider.GetRequiredService<Trace>().Events;
        Expect(actual.SequenceEqual(expected), $"events were [{string.Join(", ", actual)}], expected [{string.Join(", ", expected)}]");
    }

    private static async Task<TException> Throws<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException expected)
        {
            return expected;
        }

        throw new CheckFailedException($"no {typeof(TException).Name} was thrown");
    }

    // True when the failure left the dispatch call itself, false when the call returned a task that failed.
    private static async Task<bool> FailsAtTheCall(Func<Task> dispatch)
    {
        Task task;
        try
        {
            task = dispatch();
        }
        catch (Exception)
        {
            return true;
        }

        try
        {
            await task;
        }
        catch (Exception)
        {
            return false;
        }

        throw new CheckFailedException("nothing was thrown");
    }

    // Container mode creates its wrapper through reflection, so the configuration error it raises
    // arrives inside a TargetInvocationException. The other modes raise it as it is.
    private static async Task<InvalidOperationException> ConfigurationError(CheckedShape shape, Func<Task> action)
    {
        if (!shape.WrapsConfigurationErrors)
        {
            return await Throws<InvalidOperationException>(action);
        }

        var wrapper = await Throws<TargetInvocationException>(action);
        Expect(wrapper.InnerException is InvalidOperationException, $"inner exception was {wrapper.InnerException?.GetType().Name}");
        return (InvalidOperationException)wrapper.InnerException!;
    }

    private sealed record CheckedShape(
        string Name,
        Func<IServiceCollection, IServiceCollection> Add,
        bool KnowsItsMessageTypes,
        bool SendFailsThroughTheTask,
        bool WrapsConfigurationErrors = false);

    // The typed overloads of a generated mediator. Each mediator is a class of its own, so the
    // checks reach the overloads through this.
    private abstract class TypedOverloads
    {
        public abstract Task<Pong> Send(OpenRequest request);

        public abstract Task<Pong> Send(Ping request);

        public abstract Task Publish(PingNotification notification);
    }

    private sealed class PrototypeOverloads(GeneratedMediator mediator) : TypedOverloads
    {
        public override Task<Pong> Send(OpenRequest request) => mediator.Send(request);

        public override Task<Pong> Send(Ping request) => mediator.Send(request);

        public override Task Publish(PingNotification notification) => mediator.Publish(notification);
    }

    private sealed class LibraryCoreOverloads(LibraryCoreMediator mediator) : TypedOverloads
    {
        public override Task<Pong> Send(OpenRequest request) => mediator.Send(request);

        public override Task<Pong> Send(Ping request) => mediator.Send(request);

        public override Task Publish(PingNotification notification) => mediator.Publish(notification);
    }

    private sealed class CheckRun(TextWriter output)
    {
        public string Shape { get; set; } = string.Empty;

        public int Passed { get; private set; }

        public int Failed { get; private set; }

        public void Check(string name, Func<Task> check)
        {
            try
            {
                check().GetAwaiter().GetResult();
                Passed++;
            }
            catch (Exception exception)
            {
                Failed++;
                output.WriteLine($"FAILED: {Shape}: {name}: {exception.GetType().Name}: {exception.Message}");
            }
        }
    }

    private sealed class CheckFailedException(string message) : Exception(message);

    private sealed class Trace
    {
        public List<string> Events { get; } = [];

        public List<object> Instances { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];
    }

    private sealed class TracingPingHandler(Trace trace) : IRequestHandler<Ping, Pong>
    {
        public Task<Pong> Handle(Ping request, CancellationToken cancellationToken)
        {
            trace.Events.Add("handler");
            trace.Instances.Add(this);
            trace.Tokens.Add(cancellationToken);
            return Task.FromResult(new Pong(request.Value + 1));
        }
    }

    private sealed class TracingOpenRequestHandler(Trace trace) : IRequestHandler<OpenRequest, Pong>
    {
        public Task<Pong> Handle(OpenRequest request, CancellationToken cancellationToken)
        {
            trace.Events.Add("handler");
            return Task.FromResult(new Pong(request.Value + 1));
        }
    }

    private sealed class FailingPingHandler(Exception failure) : IRequestHandler<Ping, Pong>
    {
        public Task<Pong> Handle(Ping request, CancellationToken cancellationToken)
            => Task.FromException<Pong>(failure);
    }

    // Throws before it has a task to return, unlike FailingPingHandler.
    private sealed class ThrowingPingHandler : IRequestHandler<Ping, Pong>
    {
        public Task<Pong> Handle(Ping request, CancellationToken cancellationToken)
            => throw new InvalidTimeZoneException("from the handler");
    }

    private sealed class ThrowingBehavior : IPipelineBehavior<Ping, Pong>
    {
        public Task<Pong> Handle(Ping request, RequestHandlerDelegate<Pong> next, CancellationToken cancellationToken)
            => throw new InvalidTimeZoneException("from the behavior");
    }

    private sealed class TracingBehavior(Trace trace, string name, int calls) : IPipelineBehavior<Ping, Pong>
    {
        public async Task<Pong> Handle(Ping request, RequestHandlerDelegate<Pong> next, CancellationToken cancellationToken)
        {
            trace.Events.Add(name + ">");
            trace.Tokens.Add(cancellationToken);
            Pong response = null!;
            for (var call = 0; call < calls; call++)
            {
                response = await next();
            }

            trace.Events.Add("<" + name);
            return response;
        }
    }

    private sealed class TracingNotificationHandler(Trace trace, string name, Exception? failure)
        : INotificationHandler<PingNotification>
    {
        public Task Handle(PingNotification notification, CancellationToken cancellationToken)
        {
            trace.Events.Add(name);
            trace.Tokens.Add(cancellationToken);
            return failure is null ? Task.CompletedTask : Task.FromException(failure);
        }
    }

    private sealed class BackwardsPublisher : INotificationPublisher
    {
        public async Task Publish(
            IEnumerable<NotificationHandlerExecutor> handlerExecutors,
            INotification notification,
            CancellationToken cancellationToken)
        {
            foreach (var executor in handlerExecutors.Reverse())
            {
                await executor.HandlerCallback(notification, cancellationToken);
            }
        }
    }
}
