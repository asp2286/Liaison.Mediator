using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Liaison.Mediator.SourceGenerators.Tests;

/// <summary>
/// The text of the generated part: what it looks like, that it is the same on every run, and that
/// the compiler of any consumer accepts it without a word.
/// </summary>
public class OutputTests
{
    // One message type of every shape the emitter tells apart: an open class, a sealed class and a struct.
    private const string Orders = """
        using Liaison.Mediator;

        namespace Sample.Orders
        {
            [GeneratedMediator]
            public partial class OrdersMediator
            {
            }

            public class CancelOrder : IRequest
            {
            }

            public sealed class PlaceOrder : IRequest<int>
            {
            }

            public class OrderEvent : INotification
            {
            }

            public sealed class OrderPlaced : INotification
            {
            }

            public struct Tick : INotification
            {
            }
        }
        """;

    [Fact]
    public void TheGeneratedPart_ReadsAsWritten()
    {
        var run = GeneratorRun.Of(Orders);

        var source = Assert.Single(run.Sources);
        Assert.Equal("Sample.Orders.OrdersMediator.g.cs", source.HintName);
        AssertMatchesSnapshot("OrdersMediator.g.cs.txt", source.SourceText.ToString());
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.DiagnosticsInGeneratedCode);
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void TheGeneratedPart_HasTheSameLineEndingsOnEveryMachine()
    {
        Assert.DoesNotContain('\r', GeneratorRun.Of(Orders).SingleSource);
    }

    [Fact]
    public void TheGeneratedPart_DoesNotDependOnTheOrderOfDeclarationsOrFiles()
    {
        const string Mediator = "namespace Sample { [Liaison.Mediator.GeneratedMediator] public partial class AppMediator { } }";
        const string First = "namespace Sample { public sealed class Alpha : Liaison.Mediator.IRequest<int> { } public class Beta : Liaison.Mediator.INotification { } }";
        const string Second = "namespace Sample { public struct Gamma : Liaison.Mediator.IRequest<string> { } public sealed class Delta : Liaison.Mediator.INotification { } }";
        const string Includes = """
            [assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Sample.Wrapped<int>))]
            [assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Sample.Wrapped<string>))]
            namespace Sample { public sealed class Wrapped<T> : Liaison.Mediator.INotification { } }
            """;
        const string IncludesReversed = """
            [assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Sample.Wrapped<string>))]
            [assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Sample.Wrapped<int>))]
            namespace Sample { public sealed class Wrapped<T> : Liaison.Mediator.INotification { } }
            """;

        var oneOrder = GeneratorRun.Of(new[] { Mediator, First, Second, Includes }).SingleSource;
        var another = GeneratorRun.Of(new[] { IncludesReversed, Second, First, Mediator }).SingleSource;

        Assert.Equal(oneOrder, another);
    }

    [Fact]
    public void TheGeneratedPart_CompilesAsCSharp73()
    {
        // The default language version of a project that targets .NET Framework or netstandard2.0.
        var run = GeneratorRun.Of(
            new[]
            {
                """
                using Liaison.Mediator;
                using Sample.Legacy;

                [assembly: GeneratedMediatorInclude(typeof(Envelope<Order>))]
                [assembly: GeneratedMediatorInclude(typeof(Lookup<int>))]

                namespace Sample.Legacy
                {
                    [GeneratedMediator]
                    public partial class LegacyMediator
                    {
                    }

                    public class Order
                    {
                    }

                    public class OpenQuery : IRequest<Order[]>
                    {
                    }

                    public sealed class SealedQuery : IRequest<int?>
                    {
                    }

                    public struct ValueQuery : IRequest<(int Count, string Name)>
                    {
                    }

                    internal sealed class Command : IRequest
                    {
                    }

                    public sealed class Lookup<T> : IRequest<T>
                    {
                    }

                    public class OpenEvent : INotification
                    {
                    }

                    public sealed class SealedEvent : INotification
                    {
                    }

                    public struct ValueEvent : INotification
                    {
                    }

                    public sealed class Envelope<T> : INotification
                    {
                    }

                    public class Outer
                    {
                        public sealed class @event : INotification
                        {
                        }
                    }
                }

                public sealed class InTheGlobalNamespace : Liaison.Mediator.IRequest<string>
                {
                }
                """,
            },
            LanguageVersion.CSharp7_3,
            NullableContextOptions.Disable);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.DiagnosticsInGeneratedCode);
        Assert.Empty(run.CompilerErrors);
        Assert.Equal(
            new[]
            {
                "internal Task<Unit> Send(Command)",
                "public Task Publish(Envelope<Order>)",
                "public Task Publish(OpenEvent)",
                "public Task Publish(Outer.event)",
                "public Task Publish(SealedEvent)",
                "public Task Publish(ValueEvent)",
                "public Task<(int Count, string Name)> Send(ValueQuery)",
                "public Task<Order[]> Send(OpenQuery)",
                "public Task<int> Send(Lookup<int>)",
                "public Task<int?> Send(SealedQuery)",
                "public Task<string> Send(InTheGlobalNamespace)",
            },
            run.TypedOverloads("Sample.Legacy.LegacyMediator"));
    }

    [Fact]
    public void TheGeneratedPart_AddsNoWarningToAProjectWithNullableAndDocumentationChecksOn()
    {
        var run = GeneratorRun.Of("""
            using System;
            using Liaison.Mediator;

            namespace Sample
            {
                /// <summary>The mediator of this application.</summary>
                [GeneratedMediator]
                public partial class AppMediator
                {
                }

                /// <summary>A request with a nullable response.</summary>
                public sealed class Find : IRequest<string?>
                {
                }

                /// <summary>Still dispatched while callers move away from it.</summary>
                [Obsolete("Use Find.")]
                public sealed class OldFind : IRequest<string>
                {
                }

                /// <summary>Obsolete without a message.</summary>
                [Obsolete]
                public class OldEvent : INotification
                {
                }
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.DiagnosticsInGeneratedCode);
        Assert.Empty(run.CompilerErrors);
        Assert.Equal(3, run.TypedOverloads().Length);
    }

    [Theory]
    [InlineData("public", "public sealed class Ping : IRequest<string> { }", "public Task<string> Send(Ping)")]
    [InlineData("public", "internal sealed class Ping : IRequest<string> { }", "internal Task<string> Send(Ping)")]
    [InlineData("public", "public class Outer { internal sealed class Ping : INotification { } }", "internal Task Publish(Outer.Ping)")]
    [InlineData("public", "internal class Outer { public sealed class Ping : INotification { } }", "internal Task Publish(Outer.Ping)")]
    [InlineData("internal", "public sealed class Ping : IRequest<string> { }", "public Task<string> Send(Ping)")]
    [InlineData("public", "public sealed class Ping : IRequest<Pong> { } internal sealed class Pong { }", "internal Task<Pong> Send(Ping)")]
    [InlineData("public", "public sealed class Ping : IRequest<Pong[]> { } internal sealed class Pong { }", "internal Task<Pong[]> Send(Ping)")]
    [InlineData("public", "public sealed class Ping : IRequest<System.Collections.Generic.List<Pong>> { } internal sealed class Pong { }", "internal Task<List<Pong>> Send(Ping)")]
    public void ATypedOverload_IsPublicOnlyWhenEveryTypeInItsSignatureIs(string mediatorAccess, string declaration, string overload)
    {
        var run = GeneratorRun.Of($$"""
            using Liaison.Mediator;

            namespace Sample
            {
                [GeneratedMediator]
                {{mediatorAccess}} partial class AppMediator { }

                {{declaration}}
            }
            """);

        Assert.Equal(new[] { overload }, run.TypedOverloads());

        // A public overload over an internal type would be an inconsistent-accessibility error.
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void ATypeThatIsBothARequestAndANotification_GetsEachOverloadAsPublicAsItsOwnSignatureAllows()
    {
        var run = GeneratorRun.Of("""
            using Liaison.Mediator;

            namespace Sample
            {
                [GeneratedMediator]
                public partial class AppMediator { }

                public sealed class Ping : IRequest<Pong>, INotification { }

                internal sealed class Pong { }
            }
            """);

        Assert.Equal(new[] { "internal Task<Pong> Send(Ping)", "public Task Publish(Ping)" }, run.TypedOverloads());
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void AMediator_CanLiveInTheGlobalNamespace_AndCarryAKeywordAsItsName()
    {
        var run = GeneratorRun.Of("""
            using Liaison.Mediator;

            [GeneratedMediator]
            public partial class @event
            {
            }

            namespace @namespace.@class
            {
                [GeneratedMediator]
                public partial class Mediator
                {
                }

                public sealed class Ping : IRequest<string> { }
            }
            """);

        Assert.Equal(new[] { "event.g.cs", "namespace.class.Mediator.g.cs" }, run.Sources.Select(source => source.HintName).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(new[] { "public Task<string> Send(Ping)" }, run.TypedOverloads("event"));
        Assert.Equal(new[] { "public Task<string> Send(Ping)" }, run.TypedOverloads("namespace.class.Mediator"));
        Assert.Empty(run.DiagnosticsInGeneratedCode);
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void AMediator_ImplementsIMediator_AndOffersItsRegistration()
    {
        var run = GeneratorRun.Of(Orders);

        var mediator = run.Output.GetTypeByMetadataName("Sample.Orders.OrdersMediator")!;
        var registration = Assert.Single(mediator.GetMembers("AddTo").OfType<IMethodSymbol>());

        Assert.Contains(mediator.AllInterfaces, type => type.ToDisplayString() == "Liaison.Mediator.IMediator");
        Assert.True(registration.IsStatic);
        Assert.Equal(Accessibility.Public, registration.DeclaredAccessibility);
        Assert.Equal(
            "Microsoft.Extensions.DependencyInjection.IServiceCollection AddTo(Microsoft.Extensions.DependencyInjection.IServiceCollection)",
            $"{registration.ReturnType} {registration.Name}({registration.Parameters.Single().Type})");

        // Only the registration creates a mediator: the container is never asked to construct one.
        Assert.All(mediator.InstanceConstructors, constructor => Assert.Equal(Accessibility.Private, constructor.DeclaredAccessibility));
    }

    private static void AssertMatchesSnapshot(string name, string actual)
    {
        var expected = Snapshot(name);
        if (expected != actual)
        {
            // After a deliberate change of the generated text: review this file, which lands next to
            // the test assembly, and copy it over the snapshot in Snapshots/.
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, name + ".actual"), actual);
        }

        Assert.Equal(expected, actual);
    }

    private static string Snapshot(string name)
    {
        var resource = "Snapshots/" + name;

        using var stream = typeof(OutputTests).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The snapshot '{resource}' is not embedded in the test assembly.");
        using var reader = new StreamReader(stream);

        // A checkout may turn the line endings of the snapshot file into CRLF; the generator never writes one.
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }
}
