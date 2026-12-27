namespace Liaison.Mediator.Tests.Invariants;

/// <summary>
/// The mediator of <see cref="DispatchMode.Generated"/>. The source generator writes the other part
/// of this class while the test project builds, so the tests run against real generated code.
/// </summary>
/// <remarks>
/// It knows every message type of this project that generated code can refer to, which are the
/// internal ones, and the constructions that the project includes by name. A message type that a
/// test keeps private is a type this mediator does not know.
/// </remarks>
[GeneratedMediator]
internal sealed partial class GeneratedTestMediator
{
}

/// <summary>
/// Never dispatched, and not known to the generated mediator: a ref struct cannot be a type argument
/// of the dispatch methods. If the generator wrote code for it, this project would stop compiling.
/// </summary>
internal ref struct NeverDispatched : INotification
{
}
