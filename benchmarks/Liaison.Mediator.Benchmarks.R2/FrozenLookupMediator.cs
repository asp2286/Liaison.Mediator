using System.Collections.Frozen;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Liaison.Mediator.Benchmarks.R2;

/// <summary>
/// The mediator of this project with the other form of the runtime-type path: one lookup of the request
/// type in a frozen dictionary and a switch on the index found, instead of one type test per request type.
/// </summary>
/// <remarks>
/// <para>Written by hand, because the generator emits the type tests only. It stands in for what the
/// generator would emit in this form. Apart from <see cref="SendByRuntimeType"/> it follows the generated
/// class: one state object per request type, shared by the scopes of a container, and the same call into
/// the library's dispatch core for each request type.</para>
/// <para>It sends only. The project has no notification types.</para>
/// </remarks>
internal sealed class FrozenLookupMediator : IMediator
{
    private static readonly FrozenDictionary<Type, int> s_requestIndexes = CreateRequestIndexes();

    private readonly IServiceProvider _services;
    private readonly DispatchState _state;

    private FrozenLookupMediator(IServiceProvider services, DispatchState state)
    {
        _services = services;
        _state = state;
    }

    /// <summary>
    /// Registers this mediator as the scoped <c>IMediator</c>, the way the generated registration does.
    /// </summary>
    public static IServiceCollection AddTo(IServiceCollection services)
    {
        services.TryAddSingleton<DispatchState>(static _ => new DispatchState());
        services.TryAddScoped<IMediator>(static provider =>
            new FrozenLookupMediator(provider, provider.GetRequiredService<DispatchState>()));
        return services;
    }

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        // A failure of Send arrives through the returned task, never from the call.
        if (request == null)
        {
            return Task.FromException<TResponse>(new ArgumentNullException(nameof(request)));
        }

        return SendByRuntimeType(request, cancellationToken);
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        throw new NotSupportedException("This mediator sends only.");
    }

    // One lookup, then one case per request type. The runtime type is the dispatch key.
    private Task<TResponse> SendByRuntimeType<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
    {
        Type requestType = request.GetType();

        if (s_requestIndexes.TryGetValue(requestType, out int index))
        {
            switch (index)
            {
                case 0:
                    return TypedDispatch.SendAs<Request00, int, TResponse>(_services, _state.Request00, request, cancellationToken);
                case 1:
                    return TypedDispatch.SendAs<Request01, int, TResponse>(_services, _state.Request01, request, cancellationToken);
                case 2:
                    return TypedDispatch.SendAs<Request02, int, TResponse>(_services, _state.Request02, request, cancellationToken);
                case 3:
                    return TypedDispatch.SendAs<Request03, int, TResponse>(_services, _state.Request03, request, cancellationToken);
                case 4:
                    return TypedDispatch.SendAs<Request04, int, TResponse>(_services, _state.Request04, request, cancellationToken);
                case 5:
                    return TypedDispatch.SendAs<Request05, int, TResponse>(_services, _state.Request05, request, cancellationToken);
                case 6:
                    return TypedDispatch.SendAs<Request06, int, TResponse>(_services, _state.Request06, request, cancellationToken);
                case 7:
                    return TypedDispatch.SendAs<Request07, int, TResponse>(_services, _state.Request07, request, cancellationToken);
                case 8:
                    return TypedDispatch.SendAs<Request08, int, TResponse>(_services, _state.Request08, request, cancellationToken);
                case 9:
                    return TypedDispatch.SendAs<Request09, int, TResponse>(_services, _state.Request09, request, cancellationToken);
                case 10:
                    return TypedDispatch.SendAs<Request10, int, TResponse>(_services, _state.Request10, request, cancellationToken);
                case 11:
                    return TypedDispatch.SendAs<Request11, int, TResponse>(_services, _state.Request11, request, cancellationToken);
                case 12:
                    return TypedDispatch.SendAs<Request12, int, TResponse>(_services, _state.Request12, request, cancellationToken);
                case 13:
                    return TypedDispatch.SendAs<Request13, int, TResponse>(_services, _state.Request13, request, cancellationToken);
                case 14:
                    return TypedDispatch.SendAs<Request14, int, TResponse>(_services, _state.Request14, request, cancellationToken);
                case 15:
                    return TypedDispatch.SendAs<Request15, int, TResponse>(_services, _state.Request15, request, cancellationToken);
                case 16:
                    return TypedDispatch.SendAs<Request16, int, TResponse>(_services, _state.Request16, request, cancellationToken);
                case 17:
                    return TypedDispatch.SendAs<Request17, int, TResponse>(_services, _state.Request17, request, cancellationToken);
                case 18:
                    return TypedDispatch.SendAs<Request18, int, TResponse>(_services, _state.Request18, request, cancellationToken);
                case 19:
                    return TypedDispatch.SendAs<Request19, int, TResponse>(_services, _state.Request19, request, cancellationToken);
                case 20:
                    return TypedDispatch.SendAs<Request20, int, TResponse>(_services, _state.Request20, request, cancellationToken);
                case 21:
                    return TypedDispatch.SendAs<Request21, int, TResponse>(_services, _state.Request21, request, cancellationToken);
                case 22:
                    return TypedDispatch.SendAs<Request22, int, TResponse>(_services, _state.Request22, request, cancellationToken);
                case 23:
                    return TypedDispatch.SendAs<Request23, int, TResponse>(_services, _state.Request23, request, cancellationToken);
                case 24:
                    return TypedDispatch.SendAs<Request24, int, TResponse>(_services, _state.Request24, request, cancellationToken);
                case 25:
                    return TypedDispatch.SendAs<Request25, int, TResponse>(_services, _state.Request25, request, cancellationToken);
                case 26:
                    return TypedDispatch.SendAs<Request26, int, TResponse>(_services, _state.Request26, request, cancellationToken);
                case 27:
                    return TypedDispatch.SendAs<Request27, int, TResponse>(_services, _state.Request27, request, cancellationToken);
                case 28:
                    return TypedDispatch.SendAs<Request28, int, TResponse>(_services, _state.Request28, request, cancellationToken);
                case 29:
                    return TypedDispatch.SendAs<Request29, int, TResponse>(_services, _state.Request29, request, cancellationToken);
                case 30:
                    return TypedDispatch.SendAs<Request30, int, TResponse>(_services, _state.Request30, request, cancellationToken);
                case 31:
                    return TypedDispatch.SendAs<Request31, int, TResponse>(_services, _state.Request31, request, cancellationToken);
                case 32:
                    return TypedDispatch.SendAs<Request32, int, TResponse>(_services, _state.Request32, request, cancellationToken);
                case 33:
                    return TypedDispatch.SendAs<Request33, int, TResponse>(_services, _state.Request33, request, cancellationToken);
                case 34:
                    return TypedDispatch.SendAs<Request34, int, TResponse>(_services, _state.Request34, request, cancellationToken);
                case 35:
                    return TypedDispatch.SendAs<Request35, int, TResponse>(_services, _state.Request35, request, cancellationToken);
                case 36:
                    return TypedDispatch.SendAs<Request36, int, TResponse>(_services, _state.Request36, request, cancellationToken);
                case 37:
                    return TypedDispatch.SendAs<Request37, int, TResponse>(_services, _state.Request37, request, cancellationToken);
                case 38:
                    return TypedDispatch.SendAs<Request38, int, TResponse>(_services, _state.Request38, request, cancellationToken);
                case 39:
                    return TypedDispatch.SendAs<Request39, int, TResponse>(_services, _state.Request39, request, cancellationToken);
                case 40:
                    return TypedDispatch.SendAs<Request40, int, TResponse>(_services, _state.Request40, request, cancellationToken);
                case 41:
                    return TypedDispatch.SendAs<Request41, int, TResponse>(_services, _state.Request41, request, cancellationToken);
                case 42:
                    return TypedDispatch.SendAs<Request42, int, TResponse>(_services, _state.Request42, request, cancellationToken);
                case 43:
                    return TypedDispatch.SendAs<Request43, int, TResponse>(_services, _state.Request43, request, cancellationToken);
                case 44:
                    return TypedDispatch.SendAs<Request44, int, TResponse>(_services, _state.Request44, request, cancellationToken);
                case 45:
                    return TypedDispatch.SendAs<Request45, int, TResponse>(_services, _state.Request45, request, cancellationToken);
                case 46:
                    return TypedDispatch.SendAs<Request46, int, TResponse>(_services, _state.Request46, request, cancellationToken);
                case 47:
                    return TypedDispatch.SendAs<Request47, int, TResponse>(_services, _state.Request47, request, cancellationToken);
                case 48:
                    return TypedDispatch.SendAs<Request48, int, TResponse>(_services, _state.Request48, request, cancellationToken);
                case 49:
                    return TypedDispatch.SendAs<Request49, int, TResponse>(_services, _state.Request49, request, cancellationToken);
                case 50:
                    return TypedDispatch.SendAs<Request50, int, TResponse>(_services, _state.Request50, request, cancellationToken);
                case 51:
                    return TypedDispatch.SendAs<Request51, int, TResponse>(_services, _state.Request51, request, cancellationToken);
                case 52:
                    return TypedDispatch.SendAs<Request52, int, TResponse>(_services, _state.Request52, request, cancellationToken);
                case 53:
                    return TypedDispatch.SendAs<Request53, int, TResponse>(_services, _state.Request53, request, cancellationToken);
                case 54:
                    return TypedDispatch.SendAs<Request54, int, TResponse>(_services, _state.Request54, request, cancellationToken);
                case 55:
                    return TypedDispatch.SendAs<Request55, int, TResponse>(_services, _state.Request55, request, cancellationToken);
                case 56:
                    return TypedDispatch.SendAs<Request56, int, TResponse>(_services, _state.Request56, request, cancellationToken);
                case 57:
                    return TypedDispatch.SendAs<Request57, int, TResponse>(_services, _state.Request57, request, cancellationToken);
                case 58:
                    return TypedDispatch.SendAs<Request58, int, TResponse>(_services, _state.Request58, request, cancellationToken);
                case 59:
                    return TypedDispatch.SendAs<Request59, int, TResponse>(_services, _state.Request59, request, cancellationToken);
                case 60:
                    return TypedDispatch.SendAs<Request60, int, TResponse>(_services, _state.Request60, request, cancellationToken);
                case 61:
                    return TypedDispatch.SendAs<Request61, int, TResponse>(_services, _state.Request61, request, cancellationToken);
                case 62:
                    return TypedDispatch.SendAs<Request62, int, TResponse>(_services, _state.Request62, request, cancellationToken);
                case 63:
                    return TypedDispatch.SendAs<Request63, int, TResponse>(_services, _state.Request63, request, cancellationToken);
            }
        }

        return Task.FromException<TResponse>(
            new InvalidOperationException($"Request type '{requestType.FullName}' is not known to this mediator."));
    }

    // The index of a request type is its position in RequestSlot.All, and the case of that number
    // above names the same type. The self-check of the benchmark fails if the two ever disagree.
    private static FrozenDictionary<Type, int> CreateRequestIndexes()
    {
        var indexes = new Dictionary<Type, int>();
        for (var position = 0; position < RequestSlot.All.Length; position++)
        {
            indexes.Add(RequestSlot.All[position].RequestType, position);
        }

        return indexes.ToFrozenDictionary();
    }

    // What one container knows about each request type: one instance per container, shared by its scopes.
    private sealed class DispatchState
    {
        public readonly RequestDispatchState<Request00, int> Request00 = new();
        public readonly RequestDispatchState<Request01, int> Request01 = new();
        public readonly RequestDispatchState<Request02, int> Request02 = new();
        public readonly RequestDispatchState<Request03, int> Request03 = new();
        public readonly RequestDispatchState<Request04, int> Request04 = new();
        public readonly RequestDispatchState<Request05, int> Request05 = new();
        public readonly RequestDispatchState<Request06, int> Request06 = new();
        public readonly RequestDispatchState<Request07, int> Request07 = new();
        public readonly RequestDispatchState<Request08, int> Request08 = new();
        public readonly RequestDispatchState<Request09, int> Request09 = new();
        public readonly RequestDispatchState<Request10, int> Request10 = new();
        public readonly RequestDispatchState<Request11, int> Request11 = new();
        public readonly RequestDispatchState<Request12, int> Request12 = new();
        public readonly RequestDispatchState<Request13, int> Request13 = new();
        public readonly RequestDispatchState<Request14, int> Request14 = new();
        public readonly RequestDispatchState<Request15, int> Request15 = new();
        public readonly RequestDispatchState<Request16, int> Request16 = new();
        public readonly RequestDispatchState<Request17, int> Request17 = new();
        public readonly RequestDispatchState<Request18, int> Request18 = new();
        public readonly RequestDispatchState<Request19, int> Request19 = new();
        public readonly RequestDispatchState<Request20, int> Request20 = new();
        public readonly RequestDispatchState<Request21, int> Request21 = new();
        public readonly RequestDispatchState<Request22, int> Request22 = new();
        public readonly RequestDispatchState<Request23, int> Request23 = new();
        public readonly RequestDispatchState<Request24, int> Request24 = new();
        public readonly RequestDispatchState<Request25, int> Request25 = new();
        public readonly RequestDispatchState<Request26, int> Request26 = new();
        public readonly RequestDispatchState<Request27, int> Request27 = new();
        public readonly RequestDispatchState<Request28, int> Request28 = new();
        public readonly RequestDispatchState<Request29, int> Request29 = new();
        public readonly RequestDispatchState<Request30, int> Request30 = new();
        public readonly RequestDispatchState<Request31, int> Request31 = new();
        public readonly RequestDispatchState<Request32, int> Request32 = new();
        public readonly RequestDispatchState<Request33, int> Request33 = new();
        public readonly RequestDispatchState<Request34, int> Request34 = new();
        public readonly RequestDispatchState<Request35, int> Request35 = new();
        public readonly RequestDispatchState<Request36, int> Request36 = new();
        public readonly RequestDispatchState<Request37, int> Request37 = new();
        public readonly RequestDispatchState<Request38, int> Request38 = new();
        public readonly RequestDispatchState<Request39, int> Request39 = new();
        public readonly RequestDispatchState<Request40, int> Request40 = new();
        public readonly RequestDispatchState<Request41, int> Request41 = new();
        public readonly RequestDispatchState<Request42, int> Request42 = new();
        public readonly RequestDispatchState<Request43, int> Request43 = new();
        public readonly RequestDispatchState<Request44, int> Request44 = new();
        public readonly RequestDispatchState<Request45, int> Request45 = new();
        public readonly RequestDispatchState<Request46, int> Request46 = new();
        public readonly RequestDispatchState<Request47, int> Request47 = new();
        public readonly RequestDispatchState<Request48, int> Request48 = new();
        public readonly RequestDispatchState<Request49, int> Request49 = new();
        public readonly RequestDispatchState<Request50, int> Request50 = new();
        public readonly RequestDispatchState<Request51, int> Request51 = new();
        public readonly RequestDispatchState<Request52, int> Request52 = new();
        public readonly RequestDispatchState<Request53, int> Request53 = new();
        public readonly RequestDispatchState<Request54, int> Request54 = new();
        public readonly RequestDispatchState<Request55, int> Request55 = new();
        public readonly RequestDispatchState<Request56, int> Request56 = new();
        public readonly RequestDispatchState<Request57, int> Request57 = new();
        public readonly RequestDispatchState<Request58, int> Request58 = new();
        public readonly RequestDispatchState<Request59, int> Request59 = new();
        public readonly RequestDispatchState<Request60, int> Request60 = new();
        public readonly RequestDispatchState<Request61, int> Request61 = new();
        public readonly RequestDispatchState<Request62, int> Request62 = new();
        public readonly RequestDispatchState<Request63, int> Request63 = new();
    }
}
