using Microsoft.Extensions.DependencyInjection;

namespace Liaison.Mediator.Benchmarks.R2;

// The 64 request types of this project. A generated mediator tests request types in the order of
// their full names, so RequestNN is at position NN of its runtime-type path.
internal sealed class Request00 : IRequest<int>;
internal sealed class Request01 : IRequest<int>;
internal sealed class Request02 : IRequest<int>;
internal sealed class Request03 : IRequest<int>;
internal sealed class Request04 : IRequest<int>;
internal sealed class Request05 : IRequest<int>;
internal sealed class Request06 : IRequest<int>;
internal sealed class Request07 : IRequest<int>;
internal sealed class Request08 : IRequest<int>;
internal sealed class Request09 : IRequest<int>;
internal sealed class Request10 : IRequest<int>;
internal sealed class Request11 : IRequest<int>;
internal sealed class Request12 : IRequest<int>;
internal sealed class Request13 : IRequest<int>;
internal sealed class Request14 : IRequest<int>;
internal sealed class Request15 : IRequest<int>;
internal sealed class Request16 : IRequest<int>;
internal sealed class Request17 : IRequest<int>;
internal sealed class Request18 : IRequest<int>;
internal sealed class Request19 : IRequest<int>;
internal sealed class Request20 : IRequest<int>;
internal sealed class Request21 : IRequest<int>;
internal sealed class Request22 : IRequest<int>;
internal sealed class Request23 : IRequest<int>;
internal sealed class Request24 : IRequest<int>;
internal sealed class Request25 : IRequest<int>;
internal sealed class Request26 : IRequest<int>;
internal sealed class Request27 : IRequest<int>;
internal sealed class Request28 : IRequest<int>;
internal sealed class Request29 : IRequest<int>;
internal sealed class Request30 : IRequest<int>;
internal sealed class Request31 : IRequest<int>;
internal sealed class Request32 : IRequest<int>;
internal sealed class Request33 : IRequest<int>;
internal sealed class Request34 : IRequest<int>;
internal sealed class Request35 : IRequest<int>;
internal sealed class Request36 : IRequest<int>;
internal sealed class Request37 : IRequest<int>;
internal sealed class Request38 : IRequest<int>;
internal sealed class Request39 : IRequest<int>;
internal sealed class Request40 : IRequest<int>;
internal sealed class Request41 : IRequest<int>;
internal sealed class Request42 : IRequest<int>;
internal sealed class Request43 : IRequest<int>;
internal sealed class Request44 : IRequest<int>;
internal sealed class Request45 : IRequest<int>;
internal sealed class Request46 : IRequest<int>;
internal sealed class Request47 : IRequest<int>;
internal sealed class Request48 : IRequest<int>;
internal sealed class Request49 : IRequest<int>;
internal sealed class Request50 : IRequest<int>;
internal sealed class Request51 : IRequest<int>;
internal sealed class Request52 : IRequest<int>;
internal sealed class Request53 : IRequest<int>;
internal sealed class Request54 : IRequest<int>;
internal sealed class Request55 : IRequest<int>;
internal sealed class Request56 : IRequest<int>;
internal sealed class Request57 : IRequest<int>;
internal sealed class Request58 : IRequest<int>;
internal sealed class Request59 : IRequest<int>;
internal sealed class Request60 : IRequest<int>;
internal sealed class Request61 : IRequest<int>;
internal sealed class Request62 : IRequest<int>;
internal sealed class Request63 : IRequest<int>;

/// <summary>
/// The handler of every request type: it answers with the position of its request type.
/// </summary>
/// <remarks>
/// It returns one completed task, made once per handler instance. A handler call therefore allocates
/// nothing, and the Allocated column of a mediator row shows what dispatch added.
/// </remarks>
internal sealed class PositionHandler<TRequest> : IRequestHandler<TRequest, int>
    where TRequest : IRequest<int>
{
    private readonly Task<int> _position;

    public PositionHandler(int position)
    {
        _position = Task.FromResult(position);
    }

    public Task<int> Handle(TRequest request, CancellationToken cancellationToken)
    {
        return _position;
    }
}

/// <summary>
/// One request type, for code that handles all of them alike: registration and the self-check.
/// </summary>
internal abstract class RequestSlot
{
    /// <summary>The request types in the order of their names, which is the order of their positions.</summary>
    public static readonly RequestSlot[] All =
    [
        new RequestSlot<Request00>(), new RequestSlot<Request01>(), new RequestSlot<Request02>(), new RequestSlot<Request03>(),
        new RequestSlot<Request04>(), new RequestSlot<Request05>(), new RequestSlot<Request06>(), new RequestSlot<Request07>(),
        new RequestSlot<Request08>(), new RequestSlot<Request09>(), new RequestSlot<Request10>(), new RequestSlot<Request11>(),
        new RequestSlot<Request12>(), new RequestSlot<Request13>(), new RequestSlot<Request14>(), new RequestSlot<Request15>(),
        new RequestSlot<Request16>(), new RequestSlot<Request17>(), new RequestSlot<Request18>(), new RequestSlot<Request19>(),
        new RequestSlot<Request20>(), new RequestSlot<Request21>(), new RequestSlot<Request22>(), new RequestSlot<Request23>(),
        new RequestSlot<Request24>(), new RequestSlot<Request25>(), new RequestSlot<Request26>(), new RequestSlot<Request27>(),
        new RequestSlot<Request28>(), new RequestSlot<Request29>(), new RequestSlot<Request30>(), new RequestSlot<Request31>(),
        new RequestSlot<Request32>(), new RequestSlot<Request33>(), new RequestSlot<Request34>(), new RequestSlot<Request35>(),
        new RequestSlot<Request36>(), new RequestSlot<Request37>(), new RequestSlot<Request38>(), new RequestSlot<Request39>(),
        new RequestSlot<Request40>(), new RequestSlot<Request41>(), new RequestSlot<Request42>(), new RequestSlot<Request43>(),
        new RequestSlot<Request44>(), new RequestSlot<Request45>(), new RequestSlot<Request46>(), new RequestSlot<Request47>(),
        new RequestSlot<Request48>(), new RequestSlot<Request49>(), new RequestSlot<Request50>(), new RequestSlot<Request51>(),
        new RequestSlot<Request52>(), new RequestSlot<Request53>(), new RequestSlot<Request54>(), new RequestSlot<Request55>(),
        new RequestSlot<Request56>(), new RequestSlot<Request57>(), new RequestSlot<Request58>(), new RequestSlot<Request59>(),
        new RequestSlot<Request60>(), new RequestSlot<Request61>(), new RequestSlot<Request62>(), new RequestSlot<Request63>(),
    ];

    public abstract Type RequestType { get; }

    public abstract IRequest<int> CreateRequest();

    public abstract void AddHandler(IServiceCollection services, int position);
}

internal sealed class RequestSlot<TRequest> : RequestSlot
    where TRequest : IRequest<int>, new()
{
    public override Type RequestType => typeof(TRequest);

    public override IRequest<int> CreateRequest()
    {
        return new TRequest();
    }

    // Scoped, like the handlers of the main benchmark project.
    public override void AddHandler(IServiceCollection services, int position)
    {
        services.AddScoped<IRequestHandler<TRequest, int>>(_ => new PositionHandler<TRequest>(position));
    }
}
