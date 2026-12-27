using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// The dispatch paths the library ships. A semantic invariant has to hold on each of them,
/// so the invariant tests are theories over this enum.
/// </summary>
public enum DispatchMode
{
    /// <summary><see cref="MediatorBuilder"/>: handler instances, no container.</summary>
    Builder,

    /// <summary><c>AddMediator()</c>: handlers come from the container, wrappers are closed by reflection.</summary>
    Container,

    /// <summary><c>AddMediator(IMediatorDispatchTable)</c>: handlers come from the container, wrappers come from table entries.</summary>
    Table,

    /// <summary>
    /// <see cref="TypedDispatch"/>, the core a source-generated mediator ends in: handlers come from the
    /// container, and a <see cref="TypedCoreMediator"/> calls the core the way generated code will.
    /// </summary>
    TypedCore,

    /// <summary>
    /// A mediator that the source generator wrote: <see cref="GeneratedTestMediator"/>. Handlers come
    /// from the container, and the mediator knows every message type of this project that generated
    /// code can refer to.
    /// </summary>
    Generated,
}

/// <summary>
/// Theory data over <see cref="DispatchMode"/>.
/// </summary>
public static class DispatchModes
{
    /// <summary>Every dispatch path.</summary>
    public static TheoryData<DispatchMode> All { get; } = new()
    {
        DispatchMode.Builder,
        DispatchMode.Container,
        DispatchMode.Table,
        DispatchMode.TypedCore,
        DispatchMode.Generated,
    };

    /// <summary>The paths that resolve handlers from a container.</summary>
    public static TheoryData<DispatchMode> Containers { get; } = new()
    {
        DispatchMode.Container,
        DispatchMode.Table,
        DispatchMode.TypedCore,
        DispatchMode.Generated,
    };

    /// <summary>Every dispatch path combined with every given value.</summary>
    public static TheoryData<DispatchMode, T> AllWith<T>(params T[] values)
        => Combine(new[] { DispatchMode.Builder, DispatchMode.Container, DispatchMode.Table, DispatchMode.TypedCore, DispatchMode.Generated }, values);

    /// <summary>The container paths combined with every given value.</summary>
    public static TheoryData<DispatchMode, T> ContainersWith<T>(params T[] values)
        => Combine(new[] { DispatchMode.Container, DispatchMode.Table, DispatchMode.TypedCore, DispatchMode.Generated }, values);

    private static TheoryData<DispatchMode, T> Combine<T>(DispatchMode[] modes, T[] values)
    {
        var data = new TheoryData<DispatchMode, T>();
        foreach (var mode in modes)
        {
            foreach (var value in values)
            {
                data.Add(mode, value);
            }
        }

        return data;
    }
}

/// <summary>
/// An <see cref="IMediator"/> built on one dispatch path from path-neutral registrations,
/// so that an invariant test is written once and runs on every path.
/// </summary>
internal sealed class MediatorUnderTest : IAsyncDisposable
{
    private readonly ServiceProvider? _provider;
    private readonly IServiceScope? _scope;

    internal MediatorUnderTest(IMediator mediator, ServiceProvider? provider, IServiceScope? scope)
    {
        Mediator = mediator;
        _provider = provider;
        _scope = scope;
    }

    public IMediator Mediator { get; }

    public static MediatorUnderTest Create(DispatchMode mode, Action<Registrations> register)
    {
        var registrations = new Registrations();
        register(registrations);

        return registrations.Build(mode);
    }

    public async ValueTask DisposeAsync()
    {
        _scope?.Dispose();

        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }
}

/// <summary>
/// Handlers and behaviors for a <see cref="MediatorUnderTest"/>, as delegates. Registration order is kept
/// on every path. On the container paths each registration is a singleton instance; lifetimes have their
/// own tests.
/// </summary>
internal sealed class Registrations
{
    private readonly List<Action<MediatorBuilder>> _builderSteps = new();
    private readonly List<Action<IServiceCollection>> _containerSteps = new();
    private readonly Dictionary<Type, RequestDispatchEntry> _requestEntries = new();
    private readonly Dictionary<Type, NotificationDispatchEntry> _notificationEntries = new();
    private readonly KnownMessages _knownMessages = new();
    private INotificationPublisher? _publisher;

    /// <summary>Registers a request handler.</summary>
    public Registrations Handle<TRequest, TResponse>(Func<TRequest, CancellationToken, Task<TResponse>> handle)
        where TRequest : IRequest<TResponse>
    {
        IRequestHandler<TRequest, TResponse> handler = new DelegateRequestHandler<TRequest, TResponse>(handle);
        _builderSteps.Add(builder => builder.RegisterRequestHandler(handler));
        _containerSteps.Add(services => services.AddSingleton(handler));

        return DeclareRequest<TRequest, TResponse>();
    }

    /// <summary>Registers a pipeline behavior.</summary>
    public Registrations Wrap<TRequest, TResponse>(
        Func<TRequest, RequestHandlerDelegate<TResponse>, CancellationToken, Task<TResponse>> handle)
        where TRequest : IRequest<TResponse>
    {
        IPipelineBehavior<TRequest, TResponse> behavior = new DelegateBehavior<TRequest, TResponse>(handle);
        _builderSteps.Add(builder => builder.RegisterPipelineBehavior(behavior));
        _containerSteps.Add(services => services.AddSingleton(behavior));

        return this;
    }

    /// <summary>Registers a notification handler.</summary>
    public Registrations On<TNotification>(Func<TNotification, CancellationToken, Task> handle)
        where TNotification : INotification
    {
        INotificationHandler<TNotification> handler = new DelegateNotificationHandler<TNotification>(handle);
        _builderSteps.Add(builder => builder.RegisterNotificationHandler(handler));
        _containerSteps.Add(services => services.AddSingleton(handler));

        return DeclareNotification<TNotification>();
    }

    /// <summary>
    /// Makes a request type known to the dispatch table and to the typed-core mediator without
    /// registering a handler for it. The other paths have nothing to declare: the generated mediator
    /// knows its message types from the build.
    /// </summary>
    public Registrations DeclareRequest<TRequest, TResponse>()
        where TRequest : IRequest<TResponse>
    {
        _requestEntries[typeof(TRequest)] = MediatorDispatch.ForRequest<TRequest, TResponse>();
        _knownMessages.Request<TRequest, TResponse>();

        return this;
    }

    /// <summary>
    /// Makes a notification type known to the dispatch table and to the typed-core mediator without
    /// registering a handler for it. The other paths have nothing to declare: the generated mediator
    /// knows its message types from the build.
    /// </summary>
    public Registrations DeclareNotification<TNotification>()
        where TNotification : INotification
    {
        _notificationEntries[typeof(TNotification)] = MediatorDispatch.ForNotification<TNotification>();
        _knownMessages.Notification<TNotification>();

        return this;
    }

    /// <summary>Replaces the default notification publisher. Container paths only.</summary>
    public Registrations PublishWith(INotificationPublisher publisher)
    {
        _publisher = publisher;

        return this;
    }

    internal MediatorUnderTest Build(DispatchMode mode)
    {
        if (mode == DispatchMode.Builder)
        {
            if (_publisher is not null)
            {
                throw new NotSupportedException("Builder mode has no notification publisher setting.");
            }

            var builder = new MediatorBuilder();
            foreach (var step in _builderSteps)
            {
                step(builder);
            }

            return new MediatorUnderTest(builder.Build(), provider: null, scope: null);
        }

        var services = new ServiceCollection();
        if (_publisher is not null)
        {
            services.AddSingleton(_publisher);
        }

        foreach (var step in _containerSteps)
        {
            step(services);
        }

        if (mode == DispatchMode.Table)
        {
            services.AddMediator(new MediatorDispatchTable(_requestEntries.Values, _notificationEntries.Values));
        }
        else if (mode == DispatchMode.TypedCore)
        {
            TypedCoreMediator.AddTo(services, _knownMessages);
        }
        else if (mode == DispatchMode.Generated)
        {
            GeneratedTestMediator.AddTo(services);
        }
        else
        {
            services.AddMediator();
        }

        var provider = services.BuildServiceProvider(validateScopes: true);
        var scope = provider.CreateScope();

        return new MediatorUnderTest(scope.ServiceProvider.GetRequiredService<IMediator>(), provider, scope);
    }

    private sealed class DelegateRequestHandler<TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        private readonly Func<TRequest, CancellationToken, Task<TResponse>> _handle;

        public DelegateRequestHandler(Func<TRequest, CancellationToken, Task<TResponse>> handle)
        {
            _handle = handle;
        }

        public Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken)
            => _handle(request, cancellationToken);
    }

    private sealed class DelegateBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        private readonly Func<TRequest, RequestHandlerDelegate<TResponse>, CancellationToken, Task<TResponse>> _handle;

        public DelegateBehavior(Func<TRequest, RequestHandlerDelegate<TResponse>, CancellationToken, Task<TResponse>> handle)
        {
            _handle = handle;
        }

        public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
            => _handle(request, next, cancellationToken);
    }

    private sealed class DelegateNotificationHandler<TNotification> : INotificationHandler<TNotification>
        where TNotification : INotification
    {
        private readonly Func<TNotification, CancellationToken, Task> _handle;

        public DelegateNotificationHandler(Func<TNotification, CancellationToken, Task> handle)
        {
            _handle = handle;
        }

        public Task Handle(TNotification notification, CancellationToken cancellationToken)
            => _handle(notification, cancellationToken);
    }
}

/// <summary>
/// A configuration error is an <see cref="InvalidOperationException"/>. The reflection-based container
/// path currently delivers it wrapped in a <see cref="TargetInvocationException"/>; that wrapping is
/// pinned by <c>NotificationPublisherTests.DI_DuplicateHandlers_ThrowsAtFirstSend</c> and is not part
/// of any invariant, so the invariant tests look through it.
/// </summary>
internal static class ConfigurationError
{
    public static async Task<InvalidOperationException> From(Func<Task> dispatch)
    {
        var exception = await Record.ExceptionAsync(dispatch);
        if (exception is TargetInvocationException { InnerException: InvalidOperationException inner })
        {
            return inner;
        }

        return Assert.IsType<InvalidOperationException>(exception);
    }
}
