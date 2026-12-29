using Xunit;

namespace Benchmarks.ReadmeUpdater.Tests;

/// <summary>
/// The benchmark tables of the root README are written by the tool from the committed summaries, and
/// never by hand. This holds the three together: a summary committed without running the tool, a
/// table edited by hand, or a change of the tool without its output, each fails here.
/// </summary>
public sealed class RootReadmeTests
{
    [Fact]
    public void TheRootReadme_IsWhatTheToolWritesFromTheCommittedSummaries()
    {
        var repository = RepositoryRoot();
        var readme = Path.Combine(repository, "README.md");

        // The tool runs on a copy, with the arguments that benchmarks/README.md gives for it.
        var copy = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "readme-updater-tests-" + Guid.NewGuid().ToString("N") + ".md"));
        File.Copy(readme, copy);
        try
        {
            using var error = new StringWriter();
            var exitCode = ReadmeUpdaterTool.Run(
                new[]
                {
                    "--readme", copy,
                    "--ryzen", Path.Combine(repository, "benchmarks", "results", "ryzen-win11", "latest.summary.json"),
                    "--apple", Path.Combine(repository, "benchmarks", "results", "apple-m3-macos", "latest.summary.json"),
                    "--rpi", Path.Combine(repository, "benchmarks", "results", "rpi5-linux", "latest.summary.json"),
                },
                error);

            Assert.True(exitCode == 0, error.ToString());
            Assert.Equal(string.Empty, error.ToString());
            Assert.True(
                File.ReadAllBytes(readme).AsSpan().SequenceEqual(File.ReadAllBytes(copy)),
                "README.md is not what the README updater writes from the summaries in benchmarks/results. " +
                "Run the tool as benchmarks/README.md says (\"Update root README.md\") and commit the result.");
        }
        finally
        {
            File.Delete(copy);
        }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Liaison.Mediator.sln")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"No Liaison.Mediator.sln above '{AppContext.BaseDirectory}'.");
    }
}
