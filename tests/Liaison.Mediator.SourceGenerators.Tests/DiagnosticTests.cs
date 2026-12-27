using Microsoft.CodeAnalysis;
using Xunit;

namespace Liaison.Mediator.SourceGenerators.Tests;

/// <summary>
/// What the generator reports, where, and that a type it reports on stays out of the mediator.
/// </summary>
public class DiagnosticTests
{
    private const string Mediator = """
        using Liaison.Mediator;

        namespace Sample
        {
            [GeneratedMediator]
            public partial class AppMediator
            {
            }
        }
        """;

    [Fact]
    public void AGenericMessageType_IsLeftOutWithAWarning()
    {
        var run = WithMediator("""
            using Liaison.Mediator;

            namespace Sample
            {
                public sealed class Envelope<T> : INotification { }
            }
            """);

        AssertSingle(
            run,
            "LIAISONGEN001",
            DiagnosticSeverity.Warning,
            line: 5,
            "'Sample.Envelope<T>' is a generic type, so the generated mediator does not know it. " +
            "Include each closed construction you dispatch with [assembly: GeneratedMediatorInclude(typeof(...))], " +
            "or mark the type abstract if it is only a base class.");
        Assert.Empty(run.TypedOverloads());
    }

    [Fact]
    public void AMessageTypeNestedInAGenericType_IsLeftOutWithAWarning()
    {
        var run = WithMediator("""
            using Liaison.Mediator;

            namespace Sample
            {
                public class Outer<T>
                {
                    public sealed class Inner : INotification { }
                }
            }
            """);

        AssertSingle(
            run,
            "LIAISONGEN002",
            DiagnosticSeverity.Warning,
            line: 7,
            "'Sample.Outer<T>.Inner' is nested in a generic type, so the generated mediator does not know it. " +
            "Move it out of the generic type, or include each closed construction you dispatch with " +
            "[assembly: GeneratedMediatorInclude(typeof(...))].");
        Assert.Empty(run.TypedOverloads());
    }

    [Fact]
    public void ARequestTypeWithSeveralResponseTypes_IsNotSent_ButIsStillPublished()
    {
        var run = WithMediator("""
            using Liaison.Mediator;

            namespace Sample
            {
                public sealed class Twice : IRequest<string>, IRequest<int>, INotification { }
            }
            """);

        AssertSingle(
            run,
            "LIAISONGEN003",
            DiagnosticSeverity.Warning,
            line: 5,
            "'Sample.Twice' implements IRequest<TResponse> for more than one response type (int, string), so the " +
            "generated mediator does not send it. Use one request type per response type.");
        Assert.Equal(new[] { "public Task Publish(Twice)" }, run.TypedOverloads());
        Assert.Empty(run.CompilerErrors);
    }

    [Theory]
    [InlineData("public class Outer { private sealed class Hidden : INotification { } }", "Sample.Outer.Hidden", "Sample.Outer.Hidden")]
    [InlineData("public class Outer { protected sealed class Hidden : IRequest<int> { } }", "Sample.Outer.Hidden", "Sample.Outer.Hidden")]
    [InlineData("public class Outer { private class Inner { public sealed class Hidden : INotification { } } }", "Sample.Outer.Inner.Hidden", "Sample.Outer.Inner")]
    [InlineData("file sealed class Hidden : INotification { }", "Sample.Hidden", "Sample.Hidden")]
    // A class may implement an interface over a type that is less accessible than the class itself.
    [InlineData("public class Outer { private sealed class Pong { } internal sealed class Ping : IRequest<Pong> { } }", "Sample.Outer.Ping", "Sample.Outer.Pong")]
    [InlineData("public class Outer { private sealed class Pong { } internal sealed class Ping : IRequest<Pong[]>, INotification { } }", "Sample.Outer.Ping", "Sample.Outer.Pong")]
    [InlineData("file sealed class Pong { } internal sealed class Ping : IRequest<Pong> { }", "Sample.Ping", "Sample.Pong")]
    public void AMessageTypeThatGeneratedCodeCannotReferTo_IsLeftOutWithAWarning(string declaration, string type, string hidden)
    {
        var run = WithMediator($$"""
            using Liaison.Mediator;

            namespace Sample
            {
                {{declaration}}
            }
            """);

        AssertSingle(
            run,
            "LIAISONGEN004",
            DiagnosticSeverity.Warning,
            line: 5,
            $"The generated mediator does not know '{type}' because generated code cannot refer to '{hidden}'. " +
            "A type that generated code names must be public, or internal to this project; a private, protected or file-local type cannot be named.");
        Assert.Empty(run.TypedOverloads());
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void AnIncludedConstructionOverATypeThatGeneratedCodeCannotReferTo_IsLeftOutWithAWarning()
    {
        // The attribute sits in the file that declares the file-local type, the one place that can name it.
        var run = WithMediator("""
            using Liaison.Mediator;

            [assembly: GeneratedMediatorInclude(typeof(Sample.Envelope<Sample.Hidden>))]

            namespace Sample
            {
                public sealed class Envelope<T> : INotification { }

                file sealed class Hidden { }
            }
            """);

        AssertSingle(
            run,
            "LIAISONGEN004",
            DiagnosticSeverity.Warning,
            line: 3,
            "The generated mediator does not know 'Sample.Envelope<Sample.Hidden>' because generated code cannot refer to 'Sample.Hidden'. " +
            "A type that generated code names must be public, or internal to this project; a private, protected or file-local type cannot be named.");
        Assert.Empty(run.TypedOverloads());
    }

    [Fact]
    public void AnIncludedRequestWhoseResponseTypeIsInternalToAnotherAssembly_IsLeftOutWithAWarning()
    {
        var contracts = GeneratorRun.Library("Contracts", """
            using Liaison.Mediator;

            namespace Contracts
            {
                public sealed class FindOrder : IRequest<Order> { }

                internal sealed class Order { }
            }
            """);

        var run = GeneratorRun.Of(
            new[] { Mediator, "[assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Contracts.FindOrder))]" },
            additionalReferences: new[] { contracts });

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("LIAISONGEN004", diagnostic.Id);
        Assert.Equal(
            "The generated mediator does not know 'Contracts.FindOrder' because generated code cannot refer to 'Contracts.Order'. " +
            "A type that generated code names must be public, or internal to this project; a private, protected or file-local type cannot be named.",
            diagnostic.GetMessage());
        Assert.Empty(run.TypedOverloads());
        Assert.Empty(run.CompilerErrors);
    }

    [Theory]
    [InlineData("typeof(Sample.EventBase)", "Sample.EventBase", "it is not a concrete class or struct, so it is never the runtime type of a message.")]
    [InlineData("typeof(Sample.IAudited)", "Sample.IAudited", "it is not a concrete class or struct, so it is never the runtime type of a message.")]
    [InlineData("typeof(Sample.Kind)", "Sample.Kind", "it is not a concrete class or struct, so it is never the runtime type of a message.")]
    [InlineData("typeof(int[])", "int[]", "it is not a concrete class or struct, so it is never the runtime type of a message.")]
    [InlineData("typeof(System.Collections.Generic.List<>)", "System.Collections.Generic.List<>", "it is an unbound generic type. Name the closed construction you dispatch, for example typeof(Envelope<Order>).")]
    [InlineData("typeof(string)", "string", "it implements neither IRequest<TResponse> nor INotification.")]
    [InlineData("null", "null", "a message type is required.")]
    public void AnIncludeThatCannotNameAMessageType_IsAnError(string argument, string type, string reason)
    {
        var run = WithMediator($$"""
            using Liaison.Mediator;

            [assembly: GeneratedMediatorInclude({{argument}})]

            namespace Sample
            {
                public interface IAudited : INotification { }

                public abstract class EventBase : INotification { }

                public enum Kind { None }
            }
            """);

        AssertSingle(
            run,
            "LIAISONGEN005",
            DiagnosticSeverity.Error,
            line: 3,
            $"[GeneratedMediatorInclude] cannot make '{type}' known to the generated mediator: {reason}");
        Assert.Empty(run.TypedOverloads());
    }

    [Fact]
    public void AnIncludeOfATypeThatDoesNotExist_IsLeftToTheCompiler()
    {
        var run = WithMediator("[assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Sample.Missing))]");

        Assert.Empty(run.Diagnostics);
        Assert.Contains(run.CompilerErrors, error => error.Id == "CS0234");
    }

    [Theory]
    [InlineData("public partial record AppMediator;", "it is a record. Declare a partial class.")]
    [InlineData("public partial class Outer { [GeneratedMediator] public partial class AppMediator { } }", "it is nested in another type. Declare it directly in a namespace.")]
    [InlineData("public partial class AppMediator<T> { }", "it is generic.")]
    [InlineData("public static partial class AppMediator { }", "it is static.")]
    [InlineData("public abstract partial class AppMediator { }", "it is abstract.")]
    [InlineData("file partial class AppMediator { }", "it is file-local, and the generated part lives in a file of its own.")]
    public void AClassThatCannotBeAMediator_IsAnError_AndGetsNoGeneratedPart(string declaration, string reason)
    {
        var marked = declaration.Contains("[GeneratedMediator]") ? declaration : "[GeneratedMediator] " + declaration;

        var run = GeneratorRun.Of($$"""
            using Liaison.Mediator;

            namespace Sample
            {
                {{marked}}

                public sealed class Ping : IRequest<string> { }
            }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("LIAISONGEN006", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.EndsWith(" cannot be a generated mediator: " + reason, diagnostic.GetMessage());
        Assert.Equal("AppMediator", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void AMarkedClassWithoutThePartialModifier_IsLeftToTheCompiler()
    {
        var run = GeneratorRun.Of("""
            using Liaison.Mediator;

            namespace Sample
            {
                [GeneratedMediator]
                public class AppMediator { }
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Contains(run.CompilerErrors, error => error.Id == "CS0260");
    }

    [Fact]
    public void ADiagnostic_CanBeSuppressedWhereTheTypeIsDeclared()
    {
        var run = WithMediator("""
            using Liaison.Mediator;

            namespace Sample
            {
                public class Outer
                {
            #pragma warning disable LIAISONGEN004
                    private sealed class Hidden : INotification { }
            #pragma warning restore LIAISONGEN004

                    private sealed class AlsoHidden : INotification { }
                }
            }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Contains("'Sample.Outer.AlsoHidden'", diagnostic.GetMessage());
    }

    [Fact]
    public void Diagnostics_ComeInFileAndPositionOrder_OncePerType()
    {
        var run = GeneratorRun.Of(new[]
        {
            Mediator,
            """
            using Liaison.Mediator;

            [assembly: GeneratedMediatorInclude(typeof(string))]

            namespace Sample
            {
                public sealed partial class Second<T> : INotification { }

                public sealed partial class Second<T> : System.IDisposable
                {
                    public void Dispose() { }
                }

                public sealed class Third : IRequest<int>, IRequest<long> { }
            }
            """,
            """
            using Liaison.Mediator;

            namespace Sample
            {
                public sealed class Fourth<T> : INotification { }
            }
            """,
        });

        // The include is found after every declaration, and is still reported where it stands.
        Assert.Equal(
            new[] { "Source1.cs: LIAISONGEN005", "Source1.cs: LIAISONGEN001", "Source1.cs: LIAISONGEN003", "Source2.cs: LIAISONGEN001" },
            run.Diagnostics.Select(diagnostic => $"{diagnostic.Location.GetLineSpan().Path}: {diagnostic.Id}"));
    }

    private static GeneratorRun WithMediator(string source) => GeneratorRun.Of(new[] { Mediator, source });

    private static void AssertSingle(GeneratorRun run, string id, DiagnosticSeverity severity, int line, string message)
    {
        var diagnostic = Assert.Single(run.Diagnostics);
        var position = diagnostic.Location.GetLineSpan();

        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(severity, diagnostic.Severity);
        Assert.Equal(message, diagnostic.GetMessage());
        Assert.Equal("Source1.cs", position.Path);
        Assert.Equal(line, position.StartLinePosition.Line + 1);

        // Attached to its syntax tree: #pragma warning disable only applies to such a location.
        Assert.True(diagnostic.Location.IsInSource);
    }
}
