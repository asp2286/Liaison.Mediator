using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace Liaison.Mediator.Tests;

/// <summary>
/// The test projects exist to run the same tests against different builds of the library.
/// This test fails when a project ends up with another build than the one it declares,
/// which would otherwise leave that build untested without any test failing.
/// </summary>
public class LibraryAssetTests
{
    [Fact]
    public void TheLibraryBuildUnderTest_IsTheOneTheTestProjectDeclares()
    {
        var declared = typeof(LibraryAssetTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(static attribute => attribute.Key == "ExpectedLibraryTargetFramework")
            .Value;

        var actual = typeof(IMediator).Assembly
            .GetCustomAttribute<TargetFrameworkAttribute>()?
            .FrameworkName;

        Assert.Equal(declared, actual);
    }
}
