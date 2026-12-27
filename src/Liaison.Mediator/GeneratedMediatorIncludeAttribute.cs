using System;

namespace Liaison.Mediator;

/// <summary>
/// Makes a request or notification type known to the mediators that the Liaison.Mediator source
/// generator writes in this project.
/// </summary>
/// <remarks>
/// A generated mediator finds the message types declared in its own project. Message types from a
/// referenced assembly, and closed constructions of generic message types, are not found; apply
/// this attribute once per such type in the project that declares the mediator. The attribute is
/// read at compile time only and has no effect without the generator.
/// </remarks>
/// <example>
/// <code>
/// [assembly: GeneratedMediatorInclude(typeof(Contracts.CreateOrder))]
/// [assembly: GeneratedMediatorInclude(typeof(Envelope&lt;OrderPlaced&gt;))]
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class GeneratedMediatorIncludeAttribute : Attribute
{
    /// <summary>
    /// Includes <paramref name="messageType"/> in the generated mediators of this project.
    /// </summary>
    /// <param name="messageType">
    /// A concrete, closed class or struct that implements <see cref="IRequest{TResponse}"/> for one
    /// response type, <see cref="INotification"/>, or both.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="messageType"/> is <see langword="null"/>.</exception>
    public GeneratedMediatorIncludeAttribute(Type messageType)
    {
        MessageType = messageType ?? throw new ArgumentNullException(nameof(messageType));
    }

    /// <summary>
    /// The message type to include.
    /// </summary>
    public Type MessageType { get; }
}
