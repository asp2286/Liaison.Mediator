using AotSmokeTest.Generated;
using Liaison.Mediator;
using Microsoft.Extensions.DependencyInjection;

// The mediator knows a construction of a generic message type only when the application includes it.
[assembly: GeneratedMediatorInclude(typeof(Lookup<int>))]
[assembly: GeneratedMediatorInclude(typeof(Envelope<int>))]

// Exercises a source-generated mediator on the default container under Native AOT: the typed
// overloads of the generated class, the runtime-type path behind IMediator, and the error for a
// message type the mediator does not know. Any IL or generator warning fails the publish
// (TreatWarningsAsErrors); any behavioral mismatch exits non-zero so CI fails the run.
var failures = 0;

void Fail(string what)
{
    failures++;
    Console.Error.WriteLine($"FAILED: {what}");
}

void Check<T>(T actual, T expected, string what)
{
    if (!EqualityComparer<T>.Default.Equals(actual, expected))
    {
        Fail($"{what}. Expected '{expected}', got '{actual}'.");
    }
}

void CheckError(Exception? exception, string what, params string[] mentions)
{
    if (exception is not InvalidOperationException || !mentions.All(exception.Message.Contains))
    {
        Fail($"{what}. Got: {exception?.ToString() ?? "no exception"}");
    }
}

// Closed registrations only, and the sequential publisher that AddTo registers by default.
{
    var journal = new Journal();
    var services = new ServiceCollection();
    services.AddSingleton(journal);
    services.AddScoped<IRequestHandler<Ping, Pong>, PingHandler>();
    services.AddScoped<IRequestHandler<OpenRequest, string>, OpenRequestHandler>();
    services.AddScoped<IRequestHandler<SubclassRequest, string>, SubclassRequestHandler>();
    services.AddScoped<IRequestHandler<Measure, int>, MeasureHandler>();
    services.AddScoped<IPipelineBehavior<Measure, int>, Doubling>();
    services.AddScoped<IPipelineBehavior<Measure, int>, Doubling>();
    services.AddScoped<IRequestHandler<Command, Unit>, CommandHandler>();
    services.AddScoped<IPipelineBehavior<Command, Unit>, CommandBehavior>();
    services.AddScoped<IRequestHandler<Lookup<int>, int>, IntLookupHandler>();
    services.AddScoped<INotificationHandler<Pinged>, FirstPingedHandler>();
    services.AddScoped<INotificationHandler<Pinged>, SecondPingedHandler>();
    services.AddScoped<INotificationHandler<Ticked>, TickedHandler>();
    services.AddScoped<INotificationHandler<OpenNotification>, OpenNotificationHandler>();
    services.AddScoped<INotificationHandler<SubclassNotification>, SubclassNotificationHandler>();
    services.AddScoped<INotificationHandler<Envelope<int>>, IntEnvelopeHandler>();
    AppMediator.AddTo(services);

    using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    using var scope = provider.CreateScope();
    var mediator = scope.ServiceProvider.GetRequiredService<AppMediator>();
    var asInterface = scope.ServiceProvider.GetRequiredService<IMediator>();
    Check(asInterface is AppMediator, true, "AddTo registers the generated mediator as IMediator");

    // Send through the typed overloads of the generated class.
    Check((await mediator.Send(new Ping("typed"))).Message, "typed-pong", "A typed Send returns the handler's response");
    Check(await mediator.Send(new OpenRequest()), "open", "A typed Send of an open type reaches its handler");
    OpenRequest declaredAsOpenRequest = new SubclassRequest();
    Check(await mediator.Send(declaredAsOpenRequest), "subclass", "A typed Send dispatches a subclass by its runtime type");
    Check(await mediator.Send(new Measure(10)), 44, "A value-type request runs through its two closed behaviors");
    await mediator.Send(new Command());
    Check(journal.Take(), "behavior command", "A command runs through its closed behavior");
    Check(await mediator.Send(new Lookup<int>(7)), 7, "An included construction of a generic request reaches its handler");

    // Send through IMediator. The call site does not name the message type, so dispatch goes by
    // the runtime type.
    Check((await asInterface.Send(new Ping("interface"))).Message, "interface-pong", "IMediator.Send returns the handler's response");
    IRequest<object> covariant = new Ping("covariant");
    Check(await asInterface.Send(covariant) is Pong { Message: "covariant-pong" }, true, "IMediator.Send converts the response for a covariant call site");
    IRequest<int> boxed = new Measure(1);
    Check(await asInterface.Send(boxed), 8, "IMediator.Send unboxes a value-type request");
    IRequest<string> declaredAsInterface = new SubclassRequest();
    Check(await asInterface.Send(declaredAsInterface), "subclass", "IMediator.Send dispatches by the runtime type");
    await asInterface.Send(new Command());
    Check(journal.Take(), "behavior command", "IMediator.Send handles a command");
    Check(await asInterface.Send(new Lookup<int>(8)), 8, "IMediator.Send reaches an included construction of a generic request");

    // A construction that is not included is a type the mediator does not know. That is an
    // error which names the type and the remedy, never a fallback to reflection.
    CheckError(
        mediator.Send(new Lookup<long>(1)).Exception?.InnerException,
        "Send of an unknown request type fails its task, naming the type and the remedy",
        "Lookup", "Int64", "GeneratedMediatorInclude");

    // Publish through the typed overloads.
    await mediator.Publish(new Pinged("a"));
    Check(journal.Take(), "first:a second:a", "A typed Publish runs the handlers in registration order");
    await mediator.Publish(new Ticked(3));
    Check(journal.Take(), "ticked:3", "A typed Publish of a value type reaches its handler");
    await mediator.Publish(new OpenNotification());
    Check(journal.Take(), "open", "A typed Publish of an open type reaches its handler");
    OpenNotification declaredAsOpenNotification = new SubclassNotification();
    await mediator.Publish(declaredAsOpenNotification);
    Check(journal.Take(), "subclass", "A typed Publish dispatches a subclass by its runtime type");
    await mediator.Publish(new Envelope<int>(5));
    Check(journal.Take(), "envelope:5", "An included construction of a generic notification reaches its handler");

    // A known type without handlers: Publish completes.
    await mediator.Publish(new Unheard());

    // Publish through IMediator. The static type of the call site is the dispatch key only when
    // it is the runtime type.
    await asInterface.Publish(new Pinged("b"));
    Check(journal.Take(), "first:b second:b", "IMediator.Publish runs the handlers in registration order");
    await asInterface.Publish(new Ticked(4));
    Check(journal.Take(), "ticked:4", "IMediator.Publish of a value type reaches its handler");
    await asInterface.Publish<INotification>(new Ticked(5));
    Check(journal.Take(), "ticked:5", "IMediator.Publish dispatches a boxed value type by its runtime type");
    await asInterface.Publish<OpenNotification>(new SubclassNotification());
    Check(journal.Take(), "subclass", "IMediator.Publish dispatches a subclass by its runtime type");
    await asInterface.Publish<INotification>(new Envelope<int>(6));
    Check(journal.Take(), "envelope:6", "IMediator.Publish reaches an included construction of a generic notification");

    // Here the static type is the runtime type, and the mediator still does not know it. Taking
    // it for a type without handlers would lose the notification silently.
    Exception? unknownNotification = null;
    try
    {
        await mediator.Publish(new Envelope<long>(1));
    }
    catch (Exception exception)
    {
        unknownNotification = exception;
    }

    CheckError(
        unknownNotification,
        "Publish of an unknown notification type throws, naming the type and the remedy",
        "Envelope", "Int64", "GeneratedMediatorInclude");
}

// A publisher registered before AddTo takes the place of the sequential default.
{
    var journal = new Journal();
    var services = new ServiceCollection();
    services.AddSingleton(journal);
    services.AddSingleton<INotificationPublisher, ReversingPublisher>();
    services.AddScoped<INotificationHandler<Pinged>, FirstPingedHandler>();
    services.AddScoped<INotificationHandler<Pinged>, SecondPingedHandler>();
    services.AddScoped<INotificationHandler<Ticked>, TickedHandler>();
    AppMediator.AddTo(services);

    using var provider = services.BuildServiceProvider(validateScopes: true);
    using var scope = provider.CreateScope();
    var mediator = scope.ServiceProvider.GetRequiredService<AppMediator>();

    await mediator.Publish(new Pinged("c"));
    Check(journal.Take(), "second:c first:c", "The registered publisher decides how the handlers run");
    await mediator.Publish(new Ticked(1));
    Check(journal.Take(), "ticked:1", "The registered publisher runs the handler of a value type");
}

// A behavior registered as an open generic. Where dynamic code is unavailable, the container
// closes an open generic registration over reference types only (ADR-002).
{
    var journal = new Journal();
    var services = new ServiceCollection();
    services.AddSingleton(journal);
    services.AddScoped<IRequestHandler<Ping, Pong>, PingHandler>();
    services.AddScoped<IRequestHandler<Command, Unit>, CommandHandler>();
    services.AddScoped(typeof(IPipelineBehavior<,>), typeof(Recording<,>));
    AppMediator.AddTo(services);

    using var provider = services.BuildServiceProvider(validateScopes: true);
    using var scope = provider.CreateScope();
    var mediator = scope.ServiceProvider.GetRequiredService<AppMediator>();

    Check((await mediator.Send(new Ping("open"))).Message, "open-pong", "A request with an open generic behavior returns the handler's response");
    Check(journal.Take(), "recording", "An open generic behavior runs for a request whose request and response are reference types");

    // Unit is a value type. The container's refusal reaches the caller through the task of Send.
    // If the container starts to accept this registration, this check fails, and the limit
    // recorded in ADR-002 is out of date.
    CheckError(
        mediator.Send(new Command()).Exception?.InnerException,
        "The container refuses an open generic behavior for a response that is a value type",
        "IPipelineBehavior");
    Check(journal.Take(), "", "A request whose behaviors the container refused does not reach its handler");
}

if (failures != 0)
{
    Console.Error.WriteLine($"AOT smoke test of the generated mediator failed: {failures} check(s).");
    return 1;
}

Console.WriteLine("AOT smoke test of the generated mediator passed.");
return 0;
