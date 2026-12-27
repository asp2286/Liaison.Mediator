using System;
using System.ComponentModel;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator;

/// <summary>
/// What one container knows about one request type. A source-generated mediator creates one
/// instance per request type and per container, and passes it to <see cref="TypedDispatch"/> on
/// every Send. It is infrastructure and is not meant to be used from application code.
/// </summary>
/// <remarks>
/// Whether the request type has exactly one handler, and whether it has pipeline behaviors, is
/// established on the first Send and reused by every scope of the container. This assumes that the
/// registrations are fixed once the container is built. A container that lets a scope add handler
/// or behavior registrations of its own is not supported.
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TResponse">The response type of its handler.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class RequestDispatchState<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private const int NotEstablished = 0;
    private const int WithoutBehaviors = 1;
    private const int WithBehaviors = 2;

    // One word, and every racing thread writes the same value: a reader can never see the handler
    // rule as enforced without the matching answer about behaviors.
    private int _established;

    /// <summary>
    /// Creates the state of one request type in one container.
    /// </summary>
    public RequestDispatchState()
    {
    }

    internal bool HasBehaviors(IServiceProvider services)
    {
        var established = _established;
        if (established == NotEstablished)
        {
            established = Establish(services);
        }

        return established == WithBehaviors;
    }

    // Nothing is recorded when this throws, so a container that is configured wrongly fails
    // every Send the same way.
    private int Establish(IServiceProvider services)
    {
        // Zero or several handlers is a configuration error, never resolved by picking one.
        var handlers = services.GetServices<IRequestHandler<TRequest, TResponse>>().Count();
        if (handlers == 0)
        {
            throw new InvalidOperationException($"No handler registered for request type '{typeof(TRequest).FullName}'.");
        }

        if (handlers > 1)
        {
            throw new InvalidOperationException($"Multiple handlers registered for request type '{typeof(TRequest).FullName}'.");
        }

        var established = services.GetServices<IPipelineBehavior<TRequest, TResponse>>().Any()
            ? WithBehaviors
            : WithoutBehaviors;
        _established = established;

        return established;
    }
}
