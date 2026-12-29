using System.Globalization;
using System.Text.Json;
using Xunit;

namespace Benchmarks.SummaryGen.Tests;

/// <summary>
/// Which report files the summary tool takes. A results folder of BenchmarkDotNet keeps the reports
/// of earlier runs, and a summary must hold one run: all of it, and nothing else.
/// </summary>
public sealed class RunSelectionTests : IDisposable
{
    // A zone of the tests' own, so that they read the same on every machine: five hours ahead of
    // UTC, no daylight saving time.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("tests+05", TimeSpan.FromHours(5), "tests+05", "tests+05");

    // The run under test starts at this instant, which is 14:00:00 in the zone above.
    private static readonly DateTime Start = new(2026, 3, 10, 9, 0, 0, DateTimeKind.Utc);

    private const string ReportPrefix = "Liaison.Mediator.Benchmarks.Benchmarks.";

    // In full form, as the tool prints paths: on Windows the temporary folder can come in its short form.
    private readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "summarygen-tests-" + Guid.NewGuid().ToString("N")));

    private string ArtifactsDir => Path.Combine(_root, "BenchmarkDotNet.Artifacts");
    private string ResultsDir => Path.Combine(ArtifactsDir, "results");
    private string OutDir => Path.Combine(_root, "out");

    public RunSelectionTests() => Directory.CreateDirectory(ResultsDir);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ARun_KeepsAllItsReportsHoweverLongItLasted()
    {
        // The reports of a run are written one class at a time, as each class finishes. Here they are
        // 15 minutes apart: the last one is 75 minutes younger than the first.
        var classes = new[] { "Publish_Builder", "Publish_DI", "Scope_Send", "Send_Builder", "Send_DI", "Send_DI_Pipeline" };
        AddLog("BenchmarkRun", Start, lastWrite: Start.AddMinutes(77));
        for (var i = 0; i < classes.Length; i++)
        {
            AddReport(classes[i], Start.AddMinutes(1 + (15 * i)));
        }

        var run = RunTool();

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(classes.Select(name => $"{ReportPrefix}{name}-report.csv"), SourceFiles());
        Assert.Contains("Latest run: BenchmarkRun-20260310-140000.log, started 2026-03-10 14:00:00 +05:00.", run.Output);
        Assert.Contains("Reports of this run: 6", run.Output);
        Assert.Contains($"  2026-03-10 14:01:00 +05:00  {ReportPrefix}Publish_Builder-report.csv", run.Output);
        Assert.Contains($"  2026-03-10 15:16:00 +05:00  {ReportPrefix}Send_DI_Pipeline-report.csv", run.Output);
        Assert.Contains("Reports left out, written before the run started: 0", run.Output);
    }

    [Fact]
    public void AReportWrittenBeforeTheRunStarted_IsLeftOutAndNamed()
    {
        // Two classes of an earlier run that the latest run did not include. One of them was written
        // five minutes before the latest run started, the other a day before.
        AddLog("BenchmarkRun", Start, lastWrite: Start.AddMinutes(5));
        AddReport("Send_DI", Start.AddMinutes(2));
        AddReport("Publish_DI", Start.AddMinutes(4));
        AddReport("Scope_Send", Start.AddMinutes(-5));
        AddReport("Send_Builder", Start.AddDays(-1));

        var run = RunTool();

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(new[] { $"{ReportPrefix}Publish_DI-report.csv", $"{ReportPrefix}Send_DI-report.csv" }, SourceFiles());
        Assert.Contains("Reports of this run: 2", run.Output);
        Assert.Contains(
            "Reports left out, written before the run started: 2" + Environment.NewLine +
            $"  2026-03-10 13:55:00 +05:00  {ReportPrefix}Scope_Send-report.csv" + Environment.NewLine +
            $"  2026-03-09 14:00:00 +05:00  {ReportPrefix}Send_Builder-report.csv" + Environment.NewLine,
            run.Output);
    }

    [Fact]
    public void TheLogWrittenLast_NamesTheRun()
    {
        // An earlier run of one class, whose log carries the name of that class, and then a run of
        // several classes. In the order of their names the earlier log comes last.
        AddLog(ReportPrefix + "Send_DI", Start.AddHours(-3), lastWrite: Start.AddHours(-2));
        AddReport("Send_DI", Start.AddHours(-2).AddMinutes(-10));
        AddLog("BenchmarkRun", Start, lastWrite: Start.AddMinutes(5));
        AddReport("Publish_DI", Start.AddMinutes(4));

        var run = RunTool();

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(new[] { $"{ReportPrefix}Publish_DI-report.csv" }, SourceFiles());
        Assert.Contains("Latest run: BenchmarkRun-20260310-140000.log, started 2026-03-10 14:00:00 +05:00.", run.Output);
        Assert.Contains($"  2026-03-10 11:50:00 +05:00  {ReportPrefix}Send_DI-report.csv", run.Output);
    }

    [Fact]
    public void WithoutTheLogOfARun_TheToolRefusesAndSaysWhereItLooked()
    {
        AddReport("Send_DI", Start.AddMinutes(2));
        // Neither is the log of a run: one has no start time in its name, the digits of the other are not a time.
        File.WriteAllText(Path.Combine(ArtifactsDir, "notes.log"), string.Empty);
        File.WriteAllText(Path.Combine(ArtifactsDir, "notes-20261340-256199.log"), string.Empty);

        var run = RunTool();

        Assert.Equal(1, run.ExitCode);
        Assert.Contains($"No BenchmarkDotNet log found in '{ArtifactsDir}'.", run.Error);
        Assert.Contains("<title>-yyyyMMdd-HHmmss.log", run.Error);
        Assert.False(Directory.Exists(OutDir));
    }

    [Fact]
    public void ARunThatWroteNoReport_IsNotReplacedByTheRunBeforeIt()
    {
        AddLog("BenchmarkRun", Start.AddDays(-1), lastWrite: Start.AddDays(-1).AddMinutes(30));
        AddReport("Send_DI", Start.AddDays(-1).AddMinutes(20));
        // The latest run was stopped before its first class finished.
        AddLog("BenchmarkRun", Start, lastWrite: Start.AddMinutes(1));

        var run = RunTool();

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("was written since the latest run started ('BenchmarkRun-20260310-140000.log', 2026-03-10 14:00:00 +05:00).", run.Error);
        Assert.Contains("Reports of this run: 0", run.Output);
        Assert.Contains($"  2026-03-09 14:20:00 +05:00  {ReportPrefix}Send_DI-report.csv", run.Output);
        Assert.False(Directory.Exists(OutDir));
    }

    [Fact]
    public void TheTimeInTheNameOfTheLog_IsLocalTime_AndAnotherClockIsRefused()
    {
        // The name says 14:00:00. In the zone of the run that is 09:00 UTC, half an hour before the
        // log was last written. Read two hours further west it is 11:00 UTC, after the last write.
        AddLog("BenchmarkRun", Start, lastWrite: Start.AddMinutes(30));
        AddReport("Send_DI", Start.AddMinutes(10));
        var elsewhere = TimeZoneInfo.CreateCustomTimeZone("tests+03", TimeSpan.FromHours(3), "tests+03", "tests+03");

        var here = RunTool();
        var there = RunTool(elsewhere, outDir: Path.Combine(_root, "out-elsewhere"));

        Assert.Equal(0, here.ExitCode);
        Assert.Equal(new[] { $"{ReportPrefix}Send_DI-report.csv" }, SourceFiles());

        Assert.Equal(1, there.ExitCode);
        Assert.Contains("The log 'BenchmarkRun-20260310-140000.log' does not fit the clock of this machine", there.Error);
        Assert.Contains("which in the time zone 'tests+03' is after the log was last written (2026-03-10 12:30:00 +03:00)", there.Error);
        Assert.False(Directory.Exists(Path.Combine(_root, "out-elsewhere")));
    }

    private void AddLog(string title, DateTime start, DateTime lastWrite)
    {
        // BenchmarkDotNet names the log after the local time at which the run started.
        var localStart = TimeZoneInfo.ConvertTimeFromUtc(start, Zone);
        var path = Path.Combine(ArtifactsDir, $"{title}-{localStart.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.log");
        File.WriteAllText(path, "// ***** BenchmarkRunner: Start   *****" + Environment.NewLine);
        File.SetLastWriteTimeUtc(path, lastWrite);
    }

    private void AddReport(string className, DateTime written)
    {
        // BenchmarkDotNet writes a class's report in several formats at once. The values are made up:
        // these tests are about which files are read, not about what they hold.
        var csv = Path.Combine(ResultsDir, $"{ReportPrefix}{className}-report.csv");
        File.WriteAllLines(csv, new[]
        {
            "Method,Job,Runtime,Mean,Allocated",
            "Liaison_Send,.NET 10.0,.NET 10.0,1.000 ns,0 B",
            "MediatR_Send,.NET 10.0,.NET 10.0,2.000 ns,0 B",
        });
        File.SetLastWriteTimeUtc(csv, written);

        var markdown = Path.Combine(ResultsDir, $"{ReportPrefix}{className}-report-github.md");
        File.WriteAllLines(markdown, new[]
        {
            "| Method       | Job       | Runtime   | Mean     | Allocated |",
            "|------------- |---------- |---------- |---------:|----------:|",
            "| Liaison_Send | .NET 10.0 | .NET 10.0 | 1.000 ns |       0 B |",
            "| MediatR_Send | .NET 10.0 | .NET 10.0 | 2.000 ns |       0 B |",
        });
        File.SetLastWriteTimeUtc(markdown, written);
    }

    private (int ExitCode, string Output, string Error) RunTool(TimeZoneInfo? zone = null, string? outDir = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = SummaryGenTool.Run(
            new[]
            {
                "--resultsDir", ResultsDir,
                "--outDir", outDir ?? OutDir,
                "--machine", "Test machine",
                "--os", "Test OS",
                "--arch", "x64",
                "--runtime", "net10.0",
            },
            output,
            error,
            zone ?? Zone);
        return (exitCode, output.ToString(), error.ToString());
    }

    private string[] SourceFiles()
    {
        using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(OutDir, "latest.summary.json")));
        return summary.RootElement.GetProperty("Source").GetProperty("Reports").EnumerateArray()
            .Select(report => report.GetProperty("FileName").GetString()!)
            .ToArray();
    }
}
