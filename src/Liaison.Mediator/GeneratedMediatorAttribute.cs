using System;

namespace Liaison.Mediator;

/// <summary>
/// Asks the Liaison.Mediator source generator to implement <see cref="IMediator"/> in the partial
/// class this attribute is applied to.
/// </summary>
/// <remarks>
/// <para>
/// The generated part adds one typed <c>Send</c> or <c>Publish</c> overload per message type the
/// mediator knows, the <see cref="IMediator"/> entry points, which find a message by its runtime
/// type, and a static <c>AddTo(IServiceCollection)</c> method that registers the mediator as a
/// scoped service, under its own type and as <see cref="IMediator"/>. Handlers and pipeline
/// behaviors stay registered by the application, as with <c>AddMediator()</c>.
/// </para>
/// <para>
/// The mediator knows the concrete, non-generic request and notification types declared in the
/// project that declares the class, and the types named by
/// <see cref="GeneratedMediatorIncludeAttribute"/>. Dispatch never falls back to reflection: a
/// message of any other type fails with an error that names it.
/// </para>
/// <para>
/// The class must be a partial class declared directly in a namespace, and neither generic,
/// static, abstract nor file-local. Its name, namespace and accessibility are the application's
/// choice. The attribute is read at compile time only and has no effect without the generator.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [GeneratedMediator]
/// public partial class AppMediator
/// {
/// }
///
/// // At startup, after the handlers are registered:
/// AppMediator.AddTo(services);
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class GeneratedMediatorAttribute : Attribute
{
}
