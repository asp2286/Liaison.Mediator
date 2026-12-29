using System.Globalization;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Benchmarks.ReadmeUpdater.Tests;

/// <summary>
/// What the README updater writes between the markers of a README. The block is the comparison with
/// other libraries that the project publishes, so its rules are pinned here: every row of the
/// harness has a column, a table holds one way of calling a mediator, builder mode keeps a headline
/// of its own, and a machine is shown under the runtime and the date of its own run. The values in
/// these tests are made up.
/// </summary>
public sealed class ReadmeBlockTests : IDisposable
{
    private const string BeginMarker = "<!-- BENCHMARKS:BEGIN -->";
    private const string EndMarker = "<!-- BENCHMARKS:END -->";

    private const string TextBefore = "# Title\n\nText before the block.\n\n";
    private const string TextAfter = "\n\n## License\n\nText after the block.\n";

    // The two ways of calling a mediator. A table holds one of them, and the line above it says which.
    private const string ThroughTheInterface = "Calls through `IMediator`";
    private const string TypedCalls = "Typed calls";

    private static readonly string[] InterfaceColumns =
    {
        "Direct call",
        "Liaison",
        "MediatR",
        "Liaison generated",
        "Mediator (martinothamar)",
    };

    private static readonly string[] TypedColumns =
    {
        "Direct call",
        "Liaison generated",
        "Mediator (martinothamar)",
    };

    // In full form, as the tools print paths: on Windows the temporary folder can come in its short form.
    private readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "readme-updater-tests-" + Guid.NewGuid().ToString("N")));

    private string ReadmePath => Path.Combine(_root, "README.md");

    public ReadmeBlockTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void EveryRowOfARun_ReachesTheReadmeInItsOwnColumn()
    {
        // The two tools in turn, as after a real run: the reports of BenchmarkDotNet go through the
        // summary tool, and its summary through the updater. A row that the updater did not read from
        // the summary would only be a missing column, so this is where the two are held together.
        var runStart = new DateTime(2026, 3, 10, 9, 0, 0, DateTimeKind.Utc);
        var artifactsDir = Path.Combine(_root, "BenchmarkDotNet.Artifacts");
        var resultsDir = Path.Combine(artifactsDir, "results");
        Directory.CreateDirectory(resultsDir);

        var log = Path.Combine(artifactsDir, $"BenchmarkRun-{runStart.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.log");
        File.WriteAllText(log, "// ***** BenchmarkRunner: Start   *****" + Environment.NewLine);
        File.SetLastWriteTimeUtc(log, runStart.AddMinutes(10));

        AddReport(
            resultsDir,
            "Send_DI",
            runStart.AddMinutes(2),
            "Method,Runtime,WarmupCount,Mean,Allocated",
            "Direct_Send,.NET 10.0,Default,1.5 ns,0 B",
            "Liaison_Send,.NET 10.0,Default,2.5 ns,24 B",
            "MediatR_Send,.NET 10.0,Default,3.5 ns,48 B",
            "LiaisonGen_Send,.NET 10.0,Default,4.5 ns,72 B",
            "SourceGen_Send,.NET 10.0,Default,5.5 ns,96 B",
            "LiaisonGenTyped_Send,.NET 10.0,Default,6.5 ns,120 B",
            "SourceGenTyped_Send,.NET 10.0,Default,7.5 ns,144 B",
            "Liaison_Send,.NET 11.0,Default,991 ns,992 B");
        AddReport(
            resultsDir,
            "Publish_Builder",
            runStart.AddMinutes(4),
            "Method,Runtime,WarmupCount,HandlerCount,Mean,Allocated",
            "Direct_Publish,.NET 10.0,Default,2,10.5 ns,0 B",
            "Liaison_Publish,.NET 10.0,Default,2,11.5 ns,32 B",
            "MediatR_Publish,.NET 10.0,Default,2,12.5 ns,392 B");

        var summaryDir = Path.Combine(_root, "summary");
        using (var output = new StringWriter())
        using (var summaryError = new StringWriter())
        {
            var summaryExitCode = SummaryGenTool.Run(
                new[]
                {
                    "--resultsDir", resultsDir,
                    "--outDir", summaryDir,
                    "--machine", "Test machine",
                    "--os", "Test OS",
                    "--arch", "x64",
                    "--runtime", "net10.0",
                },
                output,
                summaryError,
                TimeZoneInfo.Utc);
            Assert.True(summaryExitCode == 0, summaryError.ToString());
        }

        WriteReadme();
        var run = RunTool(Path.Combine(summaryDir, "latest.summary.json"));

        Assert.True(run.ExitCode == 0, run.Error);
        var tables = Tables(Block());
        Assert.Equal(6, tables.Count);

        // A call through an interface and a call through the overload of a generated class are not
        // like for like, so the two never share a table. The direct call is the floor under both.
        var diTime = tables[0];
        Assert.Equal("Benchmarks", diTime.Section);
        Assert.StartsWith(ThroughTheInterface, diTime.Caption, StringComparison.Ordinal);
        Assert.Equal(InterfaceColumns, diTime.Columns);
        Assert.Equal(new[] { "1.5", "2.5", "3.5", "4.5", "5.5" }, diTime.Row("Send_DI/Send"));

        var diAllocated = tables[1];
        Assert.Equal("Benchmarks", diAllocated.Section);
        Assert.StartsWith(ThroughTheInterface, diAllocated.Caption, StringComparison.Ordinal);
        Assert.Equal(InterfaceColumns, diAllocated.Columns);
        Assert.Equal(new[] { "0", "24", "48", "72", "96" }, diAllocated.Row("Send_DI/Send"));

        var typedTime = tables[2];
        Assert.Equal("Benchmarks", typedTime.Section);
        Assert.StartsWith(TypedCalls, typedTime.Caption, StringComparison.Ordinal);
        Assert.Equal(TypedColumns, typedTime.Columns);
        Assert.Equal(new[] { "1.5", "6.5", "7.5" }, typedTime.Row("Send_DI/Send"));

        var typedAllocated = tables[3];
        Assert.Equal("Benchmarks", typedAllocated.Section);
        Assert.StartsWith(TypedCalls, typedAllocated.Caption, StringComparison.Ordinal);
        Assert.Equal(TypedColumns, typedAllocated.Columns);
        Assert.Equal(new[] { "0", "120", "144" }, typedAllocated.Row("Send_DI/Send"));

        var builderTime = tables[4];
        Assert.Equal("Builder mode", builderTime.Section);
        Assert.StartsWith(ThroughTheInterface, builderTime.Caption, StringComparison.Ordinal);
        Assert.Equal(new[] { "Direct call", "Liaison", "MediatR" }, builderTime.Columns);
        Assert.Equal(new[] { "10.5", "11.5", "12.5" }, builderTime.Row("Publish_Builder/Publish (HandlerCount=2)"));

        var builderAllocated = tables[5];
        Assert.Equal("Builder mode", builderAllocated.Section);
        Assert.StartsWith(ThroughTheInterface, builderAllocated.Caption, StringComparison.Ordinal);
        Assert.Equal(new[] { "0", "32", "392" }, builderAllocated.Row("Publish_Builder/Publish (HandlerCount=2)"));

        // The summary holds one runtime; the rows of the other one stay out of the README.
        Assert.DoesNotContain("991", Block());
        Assert.DoesNotContain("992", Block());
    }

    [Fact]
    public void ATable_NamesItsUnitAndTheNumbersCarryNone()
    {
        WriteReadme();
        var summary = WriteSummary(
            "ryzen.json",
            Scenario("Send_DI/Send", ("Liaison", 1234.5678, 2048), ("MediatR", 0.4, 0)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        var tables = Tables(Block());
        Assert.Contains("nanoseconds", tables[0].Caption);
        Assert.Equal(new[] { "1234.57", "0.4" }, tables[0].Row("Send_DI/Send"));
        Assert.Contains("bytes", tables[1].Caption);
        Assert.Equal(new[] { "2048", "0" }, tables[1].Row("Send_DI/Send"));
    }

    [Fact]
    public void TheBlock_SaysThatItsNumbersAreMicrobenchmarks()
    {
        WriteReadme();
        var summary = WriteSummary("ryzen.json", Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Contains("microbenchmarks", Block(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ASummaryWithoutSomeRows_ShowsTheColumnsItHas()
    {
        // The shape of the summaries written before the direct call and the generated mediators were
        // measured: two measurements per scenario, and the two ratios that the updater no longer reads.
        WriteReadme();
        var path = Path.Combine(_root, "old.json");
        File.WriteAllText(path, """
            {
              "SchemaVersion": 1,
              "GeneratedAtUtc": "2026-01-24T16:03:01+00:00",
              "Machine": { "Name": "Old machine", "Os": "Old OS", "Arch": "x64", "Runtime": "net8.0" },
              "Source": { "RunTimestampUtc": "2026-01-24T15:56:58+00:00", "Reports": [] },
              "Scenarios": [
                {
                  "Label": "Send_DI/Send",
                  "Liaison": { "MeanNs": 75.5, "AllocatedBytes": 240 },
                  "MediatR": { "MeanNs": 94.5, "AllocatedBytes": 312 },
                  "Speedup": 1.25,
                  "AllocReductionPct": 23.1
                }
              ]
            }
            """);

        var run = RunTool(path);

        Assert.True(run.ExitCode == 0, run.Error);
        var tables = Tables(Block());
        Assert.Equal(2, tables.Count);
        Assert.All(tables, table => Assert.Equal(new[] { "Liaison", "MediatR" }, table.Columns));
        Assert.Equal(new[] { "75.5", "94.5" }, tables[0].Row("Send_DI/Send"));
        Assert.Equal(new[] { "240", "312" }, tables[1].Row("Send_DI/Send"));

        // Nothing explains or stands in for a column or a table that is not shown.
        Assert.DoesNotContain("Direct call", Block());
        Assert.DoesNotContain("Liaison generated", Block());
        Assert.DoesNotContain("martinothamar", Block());
        Assert.DoesNotContain(TypedCalls, Block());
        Assert.DoesNotContain("N/A", Block());
    }

    [Fact]
    public void AColumnThatIsShown_IsExplainedOnce()
    {
        // Once for the block, however many machines and tables show the column.
        WriteReadme();
        var scenario = Scenario(
            "Send_DI/Send",
            ("Direct", 1, 0),
            ("Liaison", 2, 0),
            ("MediatR", 3, 0),
            ("LiaisonGen", 4, 0),
            ("SourceGen", 5, 0),
            ("LiaisonGenTyped", 6, 0),
            ("SourceGenTyped", 7, 0));
        var first = WriteSummary("first.json", new Machine("First machine", "First OS", "x64", "net10.0", RunTimestampUtc: "2026-03-10T09:00:00+00:00"), scenario);
        var second = WriteSummary("second.json", new Machine("Second machine", "Second OS", "arm64", "net10.0", RunTimestampUtc: "2026-03-11T09:00:00+00:00"), scenario);

        var run = RunTool(first, "--apple", second);

        Assert.True(run.ExitCode == 0, run.Error);
        var block = Block();
        Assert.Equal(1, Count(block, "- **Direct call**:"));
        Assert.Equal(1, Count(block, "- **Liaison**:"));
        Assert.Equal(1, Count(block, "- **Liaison generated**:"));
        Assert.Equal(1, Count(block, "- **Mediator (martinothamar)**:"));
        Assert.Equal(1, Count(block, "- **Typed calls**:"));
    }

    [Fact]
    public void AMeasurementMissingFromAShownColumn_IsNotAvailable()
    {
        WriteReadme();
        var summary = WriteSummary(
            "ryzen.json",
            Scenario("Send_DI/Send", ("Liaison", 2, 24), ("MediatR", 3, 48)),
            Scenario("Scope_Send/ScopeSend", ("Liaison", 20, 240)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        var tables = Tables(Block());
        Assert.Equal(new[] { "20", "N/A" }, tables[0].Row("Scope_Send/ScopeSend"));
        Assert.Equal(new[] { "240", "N/A" }, tables[1].Row("Scope_Send/ScopeSend"));
        Assert.Equal(new[] { "2", "3" }, tables[0].Row("Send_DI/Send"));
    }

    [Fact]
    public void BuilderMode_HasAHeadlineOfItsOwn()
    {
        // Builder-mode numbers are not like for like with the DI numbers, so the two never stand
        // under one headline. Send_SingleHandler and Publish_MultiHandler are the names that the
        // builder classes had in older result files.
        WriteReadme();
        var summary = WriteSummary(
            "ryzen.json",
            Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)),
            Scenario("Send_Builder/Send", ("Liaison", 3, 0), ("MediatR", 4, 0)),
            Scenario("Publish_DI/Publish (HandlerCount=2)", ("Liaison", 5, 0), ("MediatR", 6, 0)),
            Scenario("Publish_Builder/Publish (HandlerCount=2)", ("Liaison", 7, 0), ("MediatR", 8, 0)),
            Scenario("Scope_Send/ScopeSend", ("Liaison", 9, 0), ("MediatR", 10, 0)),
            Scenario("Send_SingleHandler/Send", ("Liaison", 11, 0), ("MediatR", 12, 0)),
            Scenario("Publish_MultiHandler/Publish (HandlerCount=2)", ("Liaison", 13, 0), ("MediatR", 14, 0)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        var block = Block();
        var tables = Tables(block);
        Assert.Equal(new[] { "Benchmarks", "Benchmarks", "Builder mode", "Builder mode" }, tables.Select(table => table.Section));

        var diLabels = new[] { "Send_DI/Send", "Publish_DI/Publish (HandlerCount=2)", "Scope_Send/ScopeSend" };
        var builderLabels = new[]
        {
            "Send_Builder/Send",
            "Send_SingleHandler/Send",
            "Publish_Builder/Publish (HandlerCount=2)",
            "Publish_MultiHandler/Publish (HandlerCount=2)",
        };
        Assert.Equal(diLabels, tables[0].Labels);
        Assert.Equal(diLabels, tables[1].Labels);
        Assert.Equal(builderLabels, tables[2].Labels);
        Assert.Equal(builderLabels, tables[3].Labels);

        // The section says what it is before its first number.
        var builderSection = block[block.IndexOf("## Builder mode", StringComparison.Ordinal)..];
        Assert.True(
            builderSection.IndexOf("Not a like-for-like comparison", StringComparison.Ordinal) is var label && label >= 0 &&
            label < builderSection.IndexOf('|'),
            builderSection);
    }

    [Fact]
    public void WithoutBuilderScenarios_ThereIsNoBuilderSection()
    {
        WriteReadme();
        var summary = WriteSummary("ryzen.json", Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.DoesNotContain("Builder mode", Block());
    }

    [Fact]
    public void AMachine_StandsUnderItsOwnRuntimeAndRunDate()
    {
        // The summaries of two machines can come from different runs, of different runtimes and
        // different harness versions. Each machine is rendered from its own summary alone.
        WriteReadme();
        var first = WriteSummary(
            "first.json",
            new Machine("First machine", "First OS", "x64", "net10.0", RunTimestampUtc: "2026-03-10T23:30:00-05:00"),
            Scenario("Send_DI/Send", ("Direct", 1, 0), ("Liaison", 2, 24), ("MediatR", 3, 48)),
            Scenario("Scope_Send/ScopeSend", ("Direct", 4, 0), ("Liaison", 5, 24), ("MediatR", 6, 48)));
        var second = WriteSummary(
            "second.json",
            new Machine("Second machine", "Second OS", "arm64", "net8.0", RunTimestampUtc: "2026-01-24T15:27:23+00:00"),
            Scenario("Send_DI/Send", ("Liaison", 70, 700), ("MediatR", 80, 800)));

        var run = RunTool(first, "--apple", second);

        Assert.True(run.ExitCode == 0, run.Error);
        var tables = Tables(Block());
        Assert.Equal(4, tables.Count);

        // The date of a run is its date in UTC: 23:30 at five hours behind UTC is the next day.
        foreach (var table in tables.Take(2))
        {
            Assert.Equal("First machine: First OS, x64, net10.0, run of 2026-03-11", table.Machine);
            Assert.Equal(new[] { "Direct call", "Liaison", "MediatR" }, table.Columns);
            Assert.Equal(new[] { "Send_DI/Send", "Scope_Send/ScopeSend" }, table.Labels);
        }

        foreach (var table in tables.Skip(2))
        {
            Assert.Equal("Second machine: Second OS, arm64, net8.0, run of 2026-01-24", table.Machine);
            Assert.Equal(new[] { "Liaison", "MediatR" }, table.Columns);
            Assert.Equal(new[] { "Send_DI/Send" }, table.Labels);
        }

        Assert.Equal(new[] { "1", "2", "3" }, tables[0].Row("Send_DI/Send"));
        Assert.Equal(new[] { "70", "80" }, tables[2].Row("Send_DI/Send"));
        Assert.Equal(new[] { "700", "800" }, tables[3].Row("Send_DI/Send"));

        // A direct call with no typed call measured next to it makes no table of typed calls.
        Assert.DoesNotContain(TypedCalls, Block());
    }

    [Fact]
    public void TheFirstMachine_IsUnfoldedAndTheOthersAreFolded()
    {
        // Every machine has the same tables, so three machines are three times the length of one.
        // The page opens on the first machine; each of the others is one line until a reader unfolds
        // it. The same holds under the builder headline.
        WriteReadme();
        var scenarios = new[]
        {
            Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)),
            Scenario("Send_Builder/Send", ("Liaison", 3, 0), ("MediatR", 4, 0)),
        };
        var first = WriteSummary("first.json", new Machine("First machine", "First OS", "x64", "net10.0", RunTimestampUtc: "2026-03-10T09:00:00+00:00"), scenarios);
        var second = WriteSummary("second.json", new Machine("Second machine", "Second OS", "arm64", "net10.0", RunTimestampUtc: "2026-03-11T09:00:00+00:00"), scenarios);
        var third = WriteSummary("third.json", new Machine("Third machine", "Third OS", "arm64", "net10.0", RunTimestampUtc: "2026-03-12T09:00:00+00:00"), scenarios);

        var run = RunTool(first, "--apple", second, "--rpi", third);

        Assert.True(run.ExitCode == 0, run.Error);
        var tables = Tables(Block());
        Assert.Equal(12, tables.Count);
        Assert.Equal(
            new[]
            {
                ("Benchmarks", "First machine: First OS, x64, net10.0, run of 2026-03-10", true),
                ("Benchmarks", "Second machine: Second OS, arm64, net10.0, run of 2026-03-11", false),
                ("Benchmarks", "Third machine: Third OS, arm64, net10.0, run of 2026-03-12", false),
                ("Builder mode", "First machine: First OS, x64, net10.0, run of 2026-03-10", true),
                ("Builder mode", "Second machine: Second OS, arm64, net10.0, run of 2026-03-11", false),
                ("Builder mode", "Third machine: Third OS, arm64, net10.0, run of 2026-03-12", false),
            },
            tables.Select(table => (table.Section, table.Machine, table.Unfolded)).Distinct());
    }

    [Fact]
    public void TheLineOfAMachine_IsWrittenAsHtmlText()
    {
        // The line stands inside an HTML element, where Markdown escapes nothing for it.
        WriteReadme();
        var summary = WriteSummary(
            "ryzen.json",
            new Machine("R&D <box>", "Test OS", "x64", "net10.0", RunTimestampUtc: "2026-03-10T09:00:00+00:00"),
            Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Contains("<summary><b>R&amp;D &lt;box&gt;: Test OS, x64, net10.0, run of 2026-03-10</b></summary>", Block());
    }

    [Fact]
    public void AMissingOptionalSummary_LeavesThatMachineOut()
    {
        WriteReadme();
        var summary = WriteSummary("ryzen.json", Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)));
        var missing = Path.Combine(_root, "no-such.json");

        var run = RunTool(summary, "--apple", missing);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("--apple", run.Error);
        Assert.Contains(missing, run.Error);
        Assert.Equal(
            new[] { "Test machine: Test OS, x64, net10.0, run of 2026-03-10" },
            Tables(Block()).Select(table => table.Machine).Distinct());
    }

    [Fact]
    public void Scenarios_AreSendThenPublishThenTheRest_WithParametersInNumericOrder()
    {
        WriteReadme();
        var summary = WriteSummary(
            "ryzen.json",
            Scenario("Scope_Send/ScopeSend", ("Liaison", 1, 0)),
            Scenario("Publish_DI/Publish (HandlerCount=10)", ("Liaison", 1, 0)),
            Scenario("Send_DI_Pipeline/Send (BehaviorCount=10)", ("Liaison", 1, 0)),
            Scenario("Publish_DI/Publish (HandlerCount=2)", ("Liaison", 1, 0)),
            Scenario("Send_DI_Pipeline/Send (BehaviorCount=2)", ("Liaison", 1, 0)),
            Scenario("Send_DI/Send", ("Liaison", 1, 0)),
            Scenario("Send_DI_Pipeline/Send (BehaviorCount=5)", ("Liaison", 1, 0)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(
            new[]
            {
                "Send_DI/Send",
                "Send_DI_Pipeline/Send (BehaviorCount=2)",
                "Send_DI_Pipeline/Send (BehaviorCount=5)",
                "Send_DI_Pipeline/Send (BehaviorCount=10)",
                "Publish_DI/Publish (HandlerCount=2)",
                "Publish_DI/Publish (HandlerCount=10)",
                "Scope_Send/ScopeSend",
            },
            Tables(Block())[0].Labels);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void OnlyTheBlockIsRewritten_InTheLineEndingsOfTheReadme(string newline)
    {
        WriteReadme(newline);
        var summary = WriteSummary("ryzen.json", Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)));

        var run = RunTool(summary);

        Assert.True(run.ExitCode == 0, run.Error);
        var readme = File.ReadAllText(ReadmePath);
        Assert.StartsWith(TextBefore.Replace("\n", newline) + BeginMarker + newline, readme, StringComparison.Ordinal);
        Assert.EndsWith(newline + EndMarker + TextAfter.Replace("\n", newline), readme, StringComparison.Ordinal);
        Assert.DoesNotContain("old block", readme);
        Assert.Contains("| Send_DI/Send | 1 | 2 |", readme);

        // No line of the block ends in another way than the lines around it.
        Assert.Equal(Count(readme, "\n"), Count(readme, newline));
        if (newline == "\n")
        {
            Assert.DoesNotContain("\r", readme);
        }
    }

    [Fact]
    public void ASecondRun_WritesNothing()
    {
        WriteReadme();
        var summary = WriteSummary("ryzen.json", Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)));
        Assert.Equal(0, RunTool(summary).ExitCode);
        var afterFirst = File.ReadAllBytes(ReadmePath);
        var stamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(ReadmePath, stamp);

        var second = RunTool(summary);

        Assert.True(second.ExitCode == 0, second.Error);
        Assert.Equal(afterFirst, File.ReadAllBytes(ReadmePath));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(ReadmePath));
    }

    [Fact]
    public void WithoutTheRequiredSummary_TheReadmeIsLeftAsItWas()
    {
        WriteReadme();
        var before = File.ReadAllBytes(ReadmePath);
        var missing = Path.Combine(_root, "no-such.json");

        var run = RunTool(missing);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(missing, run.Error);
        Assert.Equal(before, File.ReadAllBytes(ReadmePath));
    }

    [Fact]
    public void ASummaryThatLacksAPart_IsRefusedByName()
    {
        WriteReadme();
        var before = File.ReadAllBytes(ReadmePath);
        var path = Path.Combine(_root, "incomplete.json");
        File.WriteAllText(path, """{ "SchemaVersion": 1, "Scenarios": [] }""");

        var run = RunTool(path);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(path, run.Error);
        Assert.Equal(before, File.ReadAllBytes(ReadmePath));
    }

    [Fact]
    public void AReadmeWithoutTheMarkers_IsLeftAsItWas()
    {
        File.WriteAllText(ReadmePath, TextBefore + "no markers here" + TextAfter);
        var before = File.ReadAllBytes(ReadmePath);
        var summary = WriteSummary("ryzen.json", Scenario("Send_DI/Send", ("Liaison", 1, 0), ("MediatR", 2, 0)));

        var run = RunTool(summary);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(BeginMarker, run.Error);
        Assert.Equal(before, File.ReadAllBytes(ReadmePath));
    }

    private sealed record Machine(string Name, string Os, string Arch, string Runtime, string RunTimestampUtc);

    private sealed record ScenarioData(string Label, (string Row, double MeanNs, long AllocatedBytes)[] Measurements);

    private static ScenarioData Scenario(string label, params (string Row, double MeanNs, long AllocatedBytes)[] measurements)
        => new(label, measurements);

    private string WriteSummary(string fileName, params ScenarioData[] scenarios)
        => WriteSummary(fileName, new Machine("Test machine", "Test OS", "x64", "net10.0", RunTimestampUtc: "2026-03-10T09:00:00+00:00"), scenarios);

    // A summary with the property names that the summary tool writes; a row that was not measured has no property.
    private string WriteSummary(string fileName, Machine machine, params ScenarioData[] scenarios)
    {
        var summary = new Dictionary<string, object?>
        {
            ["SchemaVersion"] = 1,
            ["GeneratedAtUtc"] = "2026-03-10T10:00:00+00:00",
            ["Machine"] = new Dictionary<string, object?>
            {
                ["Name"] = machine.Name,
                ["Os"] = machine.Os,
                ["Arch"] = machine.Arch,
                ["Runtime"] = machine.Runtime,
            },
            ["Source"] = new Dictionary<string, object?>
            {
                ["RunTimestampUtc"] = machine.RunTimestampUtc,
                ["Reports"] = Array.Empty<object>(),
            },
            ["Scenarios"] = scenarios
                .Select(scenario =>
                {
                    var entry = new Dictionary<string, object?> { ["Label"] = scenario.Label };
                    foreach (var (row, meanNs, allocatedBytes) in scenario.Measurements)
                    {
                        entry[row] = new Dictionary<string, object?> { ["MeanNs"] = meanNs, ["AllocatedBytes"] = allocatedBytes };
                    }

                    return entry;
                })
                .ToArray(),
        };

        var path = Path.Combine(_root, fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    private static void AddReport(string resultsDir, string className, DateTime written, params string[] lines)
    {
        var csv = Path.Combine(resultsDir, $"Liaison.Mediator.Benchmarks.Benchmarks.{className}-report.csv");
        File.WriteAllLines(csv, lines);
        File.SetLastWriteTimeUtc(csv, written);
    }

    private void WriteReadme(string newline = "\n")
        => File.WriteAllText(ReadmePath, (TextBefore + BeginMarker + "\nold block\n" + EndMarker + TextAfter).Replace("\n", newline));

    private (int ExitCode, string Error) RunTool(string ryzenSummary, params string[] moreArguments)
    {
        using var error = new StringWriter();
        var arguments = new List<string> { "--readme", ReadmePath, "--ryzen", ryzenSummary };
        arguments.AddRange(moreArguments);
        var exitCode = ReadmeUpdaterTool.Run(arguments.ToArray(), error);
        return (exitCode, error.ToString());
    }

    // The text between the markers, with line feeds only.
    private string Block()
    {
        var readme = File.ReadAllText(ReadmePath).Replace("\r\n", "\n");
        var begin = readme.IndexOf(BeginMarker, StringComparison.Ordinal) + BeginMarker.Length;
        var end = readme.IndexOf(EndMarker, StringComparison.Ordinal);
        return readme[begin..end];
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    // A table of the block: the headline it stands under, the line of its machine and whether that
    // machine is unfolded, the line of text before the table, the titles of its columns after
    // "Scenario", and its rows.
    private sealed record Table(string Section, string Machine, bool Unfolded, string Caption, string[] Columns, IReadOnlyList<string[]> Rows)
    {
        public string[] Labels => Rows.Select(row => row[0]).ToArray();

        public string[] Row(string label) => Rows.Single(row => row[0] == label)[1..];
    }

    // Reads the tables, and holds the block to its structure on the way: a machine is one foldable
    // element that is closed before the next one opens, and a table stands inside a machine.
    private static List<Table> Tables(string block)
    {
        const string SummaryStart = "<summary><b>";
        const string SummaryEnd = "</b></summary>";

        var tables = new List<Table>();
        var section = string.Empty;
        string? machine = null;
        var unfolded = false;
        var caption = string.Empty;

        var lines = block.Split('\n');
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Assert.Null(machine);
                section = line[3..];
                i++;
            }
            else if (line is "<details>" or "<details open>")
            {
                Assert.Null(machine);
                unfolded = line == "<details open>";

                var summary = lines[i + 1];
                Assert.StartsWith(SummaryStart, summary, StringComparison.Ordinal);
                Assert.EndsWith(SummaryEnd, summary, StringComparison.Ordinal);
                machine = WebUtility.HtmlDecode(summary[SummaryStart.Length..^SummaryEnd.Length]);

                // Markdown is read again only after an empty line.
                Assert.Equal(string.Empty, lines[i + 2]);
                i += 3;
            }
            else if (line == "</details>")
            {
                Assert.NotNull(machine);
                Assert.Equal(string.Empty, lines[i - 1]);
                machine = null;
                i++;
            }
            else if (line.StartsWith('|'))
            {
                Assert.NotNull(machine);
                Assert.Equal(string.Empty, lines[i - 1]);

                var header = Cells(line);
                Assert.Equal("Scenario", header[0]);

                // The alignment row: one cell per column.
                Assert.Equal(header.Length, Cells(lines[i + 1]).Length);

                var rows = new List<string[]>();
                for (i += 2; i < lines.Length && lines[i].StartsWith('|'); i++)
                {
                    var cells = Cells(lines[i]);
                    Assert.Equal(header.Length, cells.Length);
                    rows.Add(cells);
                }

                tables.Add(new Table(section, machine, unfolded, caption, header[1..], rows));
            }
            else
            {
                if (line.Length > 0)
                {
                    caption = line;
                }

                i++;
            }
        }

        Assert.Null(machine);
        return tables;
    }

    private static string[] Cells(string line)
        => line.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
}
