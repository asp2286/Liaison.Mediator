using System;

namespace Liaison.Mediator;

/// <summary>
/// Opts a request or notification type into the dispatch table produced by the
/// <c>Liaison.Mediator.SourceGenerators</c> package.
/// </summary>
/// <remarks>
/// The generator discovers message types declared in the project it runs in.
/// Message types that live in a referenced assembly, and closed constructions
/// of generic message types, are not discovered; apply this attribute once per
/// such type in the project that calls
/// <c>services.AddMediator(LiaisonMediatorDispatch.Table)</c>.
/// The attribute is read at compile time only and has no effect without the
/// generator package.
/// </remarks>
/// <example>
/// <code>
/// [assembly: LiaisonMediatorInclude(typeof(Contracts.CreateOrder))]
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class LiaisonMediatorIncludeAttribute : Attribute
{
    /// <summary>
    /// Includes <paramref name="messageType"/> in the generated dispatch table.
    /// </summary>
    /// <param name="messageType">
    /// A concrete, closed class or struct that implements
    /// <see cref="IRequest{TResponse}"/> or <see cref="INotification"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="messageType"/> is <see langword="null"/>.</exception>
    public LiaisonMediatorIncludeAttribute(Type messageType)
    {
        MessageType = messageType ?? throw new ArgumentNullException(nameof(messageType));
    }

    /// <summary>
    /// The message type to include.
    /// </summary>
    public Type MessageType { get; }
}
