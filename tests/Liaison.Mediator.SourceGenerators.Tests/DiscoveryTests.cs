using Xunit;

namespace Liaison.Mediator.SourceGenerators.Tests;

/// <summary>
/// Which message types a generated mediator knows: the concrete ones its project declares and the
/// ones the project includes by name. A known type shows as a typed overload.
/// </summary>
public class DiscoveryTests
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
    public void WithoutAMarkedClass_NothingIsGeneratedAndNothingIsReported()
    {
        // Every declaration here draws a diagnostic once the project asks for a mediator.
        var run = GeneratorRun.Of("""
            using Liaison.Mediator;

            [assembly: GeneratedMediatorInclude(typeof(string))]

            namespace Sample
            {
                public sealed class Ping : IRequest<string> { }

                public sealed class Envelope<T> : INotification { }

                public class Outer
                {
                    private sealed class Hidden : INotification { }
                }
            }
            """);

        Assert.Empty(run.Sources);
        Assert.Empty(run.Diagnostics);
    }

    [Fact]
    public void AMarkedClassInAProjectWithoutMessageTypes_StillBecomesAMediator()
    {
        var run = GeneratorRun.Of(Mediator);

        Assert.Empty(run.TypedOverloads());
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.DiagnosticsInGeneratedCode);
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void ConcreteMessageTypesDeclaredInTheProject_AreKnown_WhateverTheirShape()
    {
        var run = GeneratorRun.Of(new[]
        {
            Mediator,
            """
            using Liaison.Mediator;

            namespace Sample
            {
                public sealed class Ping : IRequest<string> { }

                public class Command : IRequest { }

                public struct Measure : IRequest<long> { }

                public record Query(int Id) : IRequest<int?>;

                public readonly record struct Probe(int Id) : IRequest<string[]>;

                public class Outer
                {
                    internal sealed class Nested : IRequest<(int Count, string Name)> { }
                }

                public sealed class Pinged : INotification { }

                public struct Tick : INotification { }

                public record Happened : INotification;

                public sealed class Both : IRequest<int>, INotification { }
            }
            """,
        });

        Assert.Equal(
            new[]
            {
                "internal Task<(int Count, string Name)> Send(Outer.Nested)",
                "public Task Publish(Both)",
                "public Task Publish(Happened)",
                "public Task Publish(Pinged)",
                "public Task Publish(Tick)",
                "public Task<Unit> Send(Command)",
                "public Task<int> Send(Both)",
                "public Task<int?> Send(Query)",
                "public Task<long> Send(Measure)",
                "public Task<string> Send(Ping)",
                "public Task<string[]> Send(Probe)",
            },
            run.TypedOverloads());
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.DiagnosticsInGeneratedCode);
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void AMessageInterfaceThatComesThroughABaseTypeOrAnotherInterface_Counts()
    {
        var run = GeneratorRun.Of(new[]
        {
            Mediator,
            """
            using Liaison.Mediator;

            namespace Sample
            {
                public interface IQuery<T> : IRequest<T> { }

                public abstract class CommandBase : IRequest { }

                public sealed class FindOrder : IQuery<string> { }

                public sealed class Archive : CommandBase { }

                public class BaseEvent : INotification { }

                public sealed class DerivedEvent : BaseEvent { }
            }
            """,
        });

        Assert.Equal(
            new[]
            {
                "public Task Publish(BaseEvent)",
                "public Task Publish(DerivedEvent)",
                "public Task<Unit> Send(Archive)",
                "public Task<string> Send(FindOrder)",
            },
            run.TypedOverloads());
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void ATypeThatIsNeverTheRuntimeTypeOfAMessage_IsLeftOutWithoutADiagnostic()
    {
        var run = GeneratorRun.Of(new[]
        {
            Mediator,
            """
            using Liaison.Mediator;

            namespace Sample
            {
                public interface IAudited : INotification { }

                public abstract class EventBase : INotification { }

                public abstract class QueryBase<T> : IRequest<T> { }

                public sealed class NotAMessage : System.IDisposable
                {
                    public void Dispose() { }
                }
            }
            """,
        });

        Assert.Empty(run.TypedOverloads());
        Assert.Empty(run.Diagnostics);
    }

    [Fact]
    public void MessageTypesOfAReferencedAssembly_AreKnownOnlyWhenIncluded()
    {
        var contracts = GeneratorRun.Library("Contracts", """
            using Liaison.Mediator;

            namespace Contracts
            {
                public sealed class CreateOrder : IRequest<int> { }

                public sealed class OrderCreated : INotification { }
            }
            """);

        var notIncluded = GeneratorRun.Of(new[] { Mediator }, additionalReferences: new[] { contracts });
        var included = GeneratorRun.Of(
            new[] { Mediator, "[assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Contracts.CreateOrder))]" },
            additionalReferences: new[] { contracts });

        Assert.Empty(notIncluded.TypedOverloads());
        Assert.Equal(new[] { "public Task<int> Send(CreateOrder)" }, included.TypedOverloads());
        Assert.Empty(included.Diagnostics);
        Assert.Empty(included.CompilerErrors);
    }

    [Fact]
    public void AClosedConstructionOfAGenericType_IsKnownOnceIncluded()
    {
        var run = GeneratorRun.Of(new[]
        {
            Mediator,
            """
            using Liaison.Mediator;
            using Sample;

            [assembly: GeneratedMediatorInclude(typeof(Envelope<int>))]
            [assembly: GeneratedMediatorInclude(typeof(Get<string>))]
            [assembly: GeneratedMediatorInclude(typeof(Outer<long>.Inner))]

            namespace Sample
            {
                public sealed class Envelope<T> : INotification { }

                public sealed class Get<T> : IRequest<T> { }

                public class Outer<T>
                {
                    public sealed class Inner : IRequest<T> { }
                }
            }
            """,
        });

        Assert.Equal(
            new[]
            {
                "public Task Publish(Envelope<int>)",
                "public Task<long> Send(Outer<long>.Inner)",
                "public Task<string> Send(Get<string>)",
            },
            run.TypedOverloads());

        // The include list now states what gets dispatched, so the generic declarations no longer warn.
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.DiagnosticsInGeneratedCode);
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void ATypeThatIsDeclaredAndIncluded_OrIncludedInSeveralFiles_IsKnownOnce()
    {
        var run = GeneratorRun.Of(new[]
        {
            Mediator,
            """
            using Liaison.Mediator;

            [assembly: GeneratedMediatorInclude(typeof(Sample.Ping))]
            [assembly: GeneratedMediatorInclude(typeof(Sample.Envelope<int>))]

            namespace Sample
            {
                public sealed partial class Ping : IRequest<string> { }

                public sealed partial class Ping : System.IDisposable
                {
                    public void Dispose() { }
                }

                public sealed class Envelope<T> : INotification { }
            }
            """,
            """
            [assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Sample.Envelope<int>))]
            [assembly: Liaison.Mediator.GeneratedMediatorInclude(typeof(Sample.Envelope<string>))]
            """,
        });

        Assert.Equal(
            new[]
            {
                "public Task Publish(Envelope<int>)",
                "public Task Publish(Envelope<string>)",
                "public Task<string> Send(Ping)",
            },
            run.TypedOverloads());
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilerErrors);
    }

    [Fact]
    public void EveryMarkedClass_KnowsEveryMessageType()
    {
        var run = GeneratorRun.Of("""
            using Liaison.Mediator;

            namespace Sample
            {
                [GeneratedMediator]
                public partial class AppMediator { }

                [GeneratedMediator]
                internal sealed partial class SecondMediator { }

                public sealed class Ping : IRequest<string> { }
            }
            """);

        Assert.Equal(2, run.Sources.Length);
        Assert.Equal(new[] { "public Task<string> Send(Ping)" }, run.TypedOverloads("Sample.AppMediator"));
        Assert.Equal(new[] { "public Task<string> Send(Ping)" }, run.TypedOverloads("Sample.SecondMediator"));
        Assert.Empty(run.CompilerErrors);
    }
}
