using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

return SummaryGenTool.Run(args, Console.Out, Console.Error, TimeZoneInfo.Local);

static class SummaryGenTool
{
    private const string Usage = """
Benchmarks.SummaryGen

Usage:
  Benchmarks.SummaryGen --resultsDir "<path>" --outDir "<path>" --machine "<name>" --os "<os>" --arch "<arch>" --runtime "<runtime>"

Example:
  dotnet run --project benchmarks/tools/Benchmarks.SummaryGen -- \
    --resultsDir "BenchmarkDotNet.Artifacts/results" \
    --outDir "benchmarks/results/apple-m3-macos" \
    --machine "Apple M3" \
    --os "macOS" \
    --arch "arm64" \
    --runtime "net8.0"

The summary holds the latest run: the reports written since the newest BenchmarkDotNet log
next to the results directory says its run started.
""";

    // The writers and the time zone are parameters so that a test can run the tool on a folder it
    // built, under a time zone of its choice. The tool itself passes the console and the local zone.
    public static int Run(string[] args, TextWriter output, TextWriter error, TimeZoneInfo runTimeZone)
    {
        try
        {
            var options = Options.Parse(args);
            var results = BenchmarkResults.Load(options.ResultsDir, options.TargetRuntimeVersion, runTimeZone, output);
            var summary = Summary.FromResults(options, results);
            SummaryWriter.Write(summary, options.OutDir);
            output.WriteLine($"Summary written to '{options.OutDir}'.");
            return 0;
        }
        catch (Exception ex)
        {
            error.WriteLine(ex.Message);
            error.WriteLine();
            error.WriteLine(Usage);
            return 1;
        }
    }
}

sealed record Options(
    string ResultsDir,
    string OutDir,
    string Machine,
    string Os,
    string Arch,
    string Runtime,
    string TargetRuntimeVersion)
{
    public static Options Parse(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("-h", StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Missing required arguments.");
        }

        string? resultsDir = null;
        string? outDir = null;
        string? machine = null;
        string? os = null;
        string? arch = null;
        string? runtime = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Unexpected argument '{arg}'.");
            }

            if (i == args.Length - 1)
            {
                throw new InvalidOperationException($"Missing value for '{arg}'.");
            }

            var value = args[++i];
            switch (arg)
            {
                case "--resultsDir":
                    resultsDir = value;
                    break;
                case "--outDir":
                    outDir = value;
                    break;
                case "--machine":
                    machine = value;
                    break;
                case "--os":
                    os = value;
                    break;
                case "--arch":
                    arch = value;
                    break;
                case "--runtime":
                    runtime = value;
                    break;
                default:
                    throw new InvalidOperationException($"Unknown option '{arg}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(resultsDir) ||
            string.IsNullOrWhiteSpace(outDir) ||
            string.IsNullOrWhiteSpace(machine) ||
            string.IsNullOrWhiteSpace(os) ||
            string.IsNullOrWhiteSpace(arch) ||
            string.IsNullOrWhiteSpace(runtime))
        {
            throw new InvalidOperationException("Missing required arguments.");
        }

        var targetRuntimeVersion = RuntimeVersion.Extract(runtime);

        return new Options(
            ResultsDir: resultsDir,
            OutDir: outDir,
            Machine: machine,
            Os: os,
            Arch: arch,
            Runtime: runtime,
            TargetRuntimeVersion: targetRuntimeVersion);
    }
}

static class RuntimeVersion
{
    private static readonly Regex VersionRegex = new(@"(?<v>\d+\.\d+)", RegexOptions.Compiled);

    public static string Extract(string runtime)
    {
        if (string.IsNullOrWhiteSpace(runtime))
        {
            throw new InvalidOperationException("Runtime is required.");
        }

        var match = VersionRegex.Match(runtime);
        if (!match.Success)
        {
            throw new InvalidOperationException($"Unable to infer runtime version from '{runtime}'. Expected something like 'net8.0'.");
        }

        return match.Groups["v"].Value;
    }

    public static string? TryExtract(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var match = VersionRegex.Match(value);
        return match.Success ? match.Groups["v"].Value : null;
    }
}

enum ResultsFormat
{
    Json,
    Csv,
    Markdown,
}

sealed record BenchmarkRow(
    string BenchmarkType,
    string Method,
    Provider Provider,
    string ScenarioMethod,
    IReadOnlyDictionary<string, string> Parameters,
    string? Job,
    string? RuntimeVersion,
    double MeanNs,
    long AllocatedBytes)
{
    public string ScenarioKey => ScenarioLabel.Build(BenchmarkType, ScenarioMethod, Parameters);
}

enum Provider
{
    Liaison,
    MediatR,
    Direct,
    SourceGen,
    LiaisonGen,
    LiaisonGenTyped,
    SourceGenTyped,
    Other,
}

static class ScenarioLabel
{
    public static string Build(string benchmarkType, string scenarioMethod, IReadOnlyDictionary<string, string> parameters)
    {
        var label = $"{benchmarkType}/{scenarioMethod}";
        if (parameters.Count == 0)
        {
            return label;
        }

        var joined = string.Join(
            ", ",
            parameters
                .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
                .ThenBy(kvp => kvp.Value, StringComparer.OrdinalIgnoreCase)
                .Select(kvp => $"{kvp.Key}={kvp.Value}"));
        return $"{label} ({joined})";
    }
}

sealed record SourceReport(string Format, string FileName);

sealed record BenchmarkResults(
    DateTimeOffset RunTimestampUtc,
    IReadOnlyList<SourceReport> Sources,
    IReadOnlyList<BenchmarkRow> Rows)
{
    private const string ReportMarker = "-report";

    public static BenchmarkResults Load(string resultsDir, string targetRuntimeVersion, TimeZoneInfo runTimeZone, TextWriter output)
    {
        if (!Directory.Exists(resultsDir))
        {
            throw new InvalidOperationException($"Results directory not found: '{resultsDir}'.");
        }

        var candidates = EnumerateReportFiles(resultsDir);
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException($"No BenchmarkDotNet report files found under '{resultsDir}'.");
        }

        var run = RunLog.FindLatest(resultsDir, runTimeZone);

        // A results folder keeps the reports of earlier runs: BenchmarkDotNet replaces the report of a
        // class only when a run includes that class. A summary must not mix runs, so only the reports
        // written since the latest run started go into it, however long that run lasted.
        var selectedFiles = OnePerClass(candidates.Where(fi => fi.LastWriteTimeUtc >= run.StartUtc));
        var selectedClasses = selectedFiles.Select(fi => fi.BaseName).ToHashSet(StringComparer.Ordinal);
        var leftOutFiles = OnePerClass(candidates.Where(fi => !selectedClasses.Contains(fi.BaseName)));

        var runStart = RunLog.Show(run.StartUtc, runTimeZone);
        output.WriteLine($"Latest run: {run.FileName}, started {runStart}.");
        output.WriteLine($"Reports of this run: {selectedFiles.Count}");
        WriteFiles(output, selectedFiles, runTimeZone);
        output.WriteLine($"Reports left out, written before the run started: {leftOutFiles.Count}");
        WriteFiles(output, leftOutFiles, runTimeZone);

        if (selectedFiles.Count == 0)
        {
            throw new InvalidOperationException(
                $"No report file under '{resultsDir}' was written since the latest run started ('{run.FileName}', {runStart}). " +
                "That run wrote no report: it failed or was stopped. Run the benchmarks again, or delete that log to summarize the run before it.");
        }

        var runTimestampUtc = selectedFiles.Max(fi => fi.LastWriteTimeUtc);

        var rows = new List<BenchmarkRow>();
        foreach (var file in selectedFiles)
        {
            rows.AddRange(file.Format switch
            {
                ResultsFormat.Json => JsonReportParser.Parse(file.FullPath),
                ResultsFormat.Csv => CsvReportParser.Parse(file.FullPath),
                ResultsFormat.Markdown => MarkdownReportParser.Parse(file.FullPath),
                _ => throw new InvalidOperationException($"Unsupported format '{file.Format}'."),
            });
        }

        if (rows.Any(row => !string.IsNullOrWhiteSpace(row.RuntimeVersion)))
        {
            rows = rows
                .Where(row => string.Equals(row.RuntimeVersion, targetRuntimeVersion, StringComparison.Ordinal))
                .ToList();
        }

        var sources = selectedFiles
            .Select(file => new SourceReport(file.Format.ToString(), file.FileName))
            .ToList();

        return new BenchmarkResults(runTimestampUtc, sources, rows);
    }

    private static List<ReportFile> OnePerClass(IEnumerable<ReportFile> files)
        => files
            .GroupBy(fi => fi.BaseName, StringComparer.Ordinal)
            .Select(group => group
                .OrderBy(fi => FormatPriority(fi.Format))
                .ThenByDescending(fi => fi.LastWriteTimeUtc)
                .ThenBy(fi => fi.FileName, StringComparer.Ordinal)
                .First())
            .OrderBy(fi => fi.FileName, StringComparer.Ordinal)
            .ToList();

    private static void WriteFiles(TextWriter output, List<ReportFile> files, TimeZoneInfo runTimeZone)
    {
        foreach (var file in files)
        {
            output.WriteLine($"  {RunLog.Show(file.LastWriteTimeUtc, runTimeZone)}  {file.FileName}");
        }
    }

    private static int FormatPriority(ResultsFormat format)
        => format switch
        {
            ResultsFormat.Json => 0,
            ResultsFormat.Csv => 1,
            ResultsFormat.Markdown => 2,
            _ => 10,
        };

    private static List<ReportFile> EnumerateReportFiles(string resultsDir)
    {
        var list = new List<ReportFile>();

        foreach (var path in Directory.EnumerateFiles(resultsDir, "*-report*.json", SearchOption.TopDirectoryOnly))
        {
            list.Add(ReportFile.FromPath(path, ResultsFormat.Json));
        }

        foreach (var path in Directory.EnumerateFiles(resultsDir, "*-report*.csv", SearchOption.TopDirectoryOnly))
        {
            list.Add(ReportFile.FromPath(path, ResultsFormat.Csv));
        }

        foreach (var path in Directory.EnumerateFiles(resultsDir, "*-report*.md", SearchOption.TopDirectoryOnly))
        {
            list.Add(ReportFile.FromPath(path, ResultsFormat.Markdown));
        }

        return list;
    }

    private static string BaseNameFromFileName(string fileNameWithoutExtension)
    {
        var idx = fileNameWithoutExtension.IndexOf(ReportMarker, StringComparison.OrdinalIgnoreCase);
        return idx <= 0 ? fileNameWithoutExtension : fileNameWithoutExtension[..idx];
    }

    private sealed record ReportFile(
        string FullPath,
        string FileName,
        string BaseName,
        ResultsFormat Format,
        DateTimeOffset LastWriteTimeUtc)
    {
        public static ReportFile FromPath(string fullPath, ResultsFormat format)
        {
            var fileName = Path.GetFileName(fullPath);
            var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fullPath);
            var baseName = BaseNameFromFileName(fileNameWithoutExtension);
            var lastWriteTimeUtc = new DateTimeOffset(File.GetLastWriteTimeUtc(fullPath), TimeSpan.Zero);
            return new ReportFile(fullPath, fileName, baseName, format, lastWriteTimeUtc);
        }
    }
}

// The log that BenchmarkDotNet writes for one run, next to the results folder.
sealed record RunLog(string FileName, DateTimeOffset StartUtc)
{
    // BenchmarkDotNet names the log "<title>-yyyyMMdd-HHmmss.log" after the local time at which the run
    // started. The title is the benchmark class, or "BenchmarkRun" for a run of several classes.
    // Observed with BenchmarkDotNet 0.16.0-preview.2.
    private static readonly Regex StartInName = new(@"-(?<start>\d{8}-\d{6})\.log$", RegexOptions.CultureInvariant);

    public static RunLog FindLatest(string resultsDir, TimeZoneInfo runTimeZone)
    {
        var artifactsDir = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(resultsDir)))
            ?? throw new InvalidOperationException($"Results directory '{resultsDir}' has no parent directory that could hold the log of a run.");

        // The latest run is the one whose log was written last. Last-write times are absolute, so
        // this choice does not depend on a time zone, unlike the times in the names.
        var latest = Directory.EnumerateFiles(artifactsDir, "*.log", SearchOption.TopDirectoryOnly)
            .Select(path => (Path: path, LocalStart: StartFromName(Path.GetFileName(path))))
            .Where(log => log.LocalStart is not null)
            .Select(log => (
                log.Path,
                LocalStart: log.LocalStart!.Value,
                LastWriteUtc: new DateTimeOffset(File.GetLastWriteTimeUtc(log.Path), TimeSpan.Zero)))
            .OrderByDescending(log => log.LastWriteUtc)
            .ThenByDescending(log => log.LocalStart)
            .ThenBy(log => log.Path, StringComparer.Ordinal)
            .FirstOrDefault();

        if (latest.Path is null)
        {
            throw new InvalidOperationException(
                $"No BenchmarkDotNet log found in '{artifactsDir}'. A run leaves '<title>-yyyyMMdd-HHmmss.log' next to its results folder, " +
                "and the time in that name is how this tool tells the reports of the latest run from older ones. " +
                "Pass the 'results' folder of a BenchmarkDotNet artifacts folder as --resultsDir, or run the benchmarks again.");
        }

        var fileName = Path.GetFileName(latest.Path);

        // The name carries a local time without its zone. Read in another zone than the one the run was
        // taken in, it moves the start by hours, and the summary would silently gain or lose reports.
        // A log cannot have been written before its run started, so a start after the last write gives
        // such a reading away. The opposite shift does not show, and neither does a start in the hour
        // that is repeated when daylight saving time ends, which is read as the later of the two.
        var startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(latest.LocalStart, runTimeZone), TimeSpan.Zero);
        if (startUtc > latest.LastWriteUtc)
        {
            throw new InvalidOperationException(
                $"The log '{fileName}' does not fit the clock of this machine: its name puts the start of the run at " +
                $"{Show(startUtc, runTimeZone)}, which in the time zone '{runTimeZone.Id}' is after the log was last written " +
                $"({Show(latest.LastWriteUtc, runTimeZone)}). The time in the name is the local time of the machine that ran " +
                "the benchmarks. Generate the summary on that machine, in the same time zone.");
        }

        return new RunLog(fileName, startUtc);
    }

    // Every time the tool prints is in the zone the name of the log is read in, so that the times of
    // the reports can be held against that name. It carries its offset: in the hour that the end of
    // daylight saving time repeats, the time of day alone does not say which of two instants came first.
    public static string Show(DateTimeOffset instant, TimeZoneInfo runTimeZone)
        => TimeZoneInfo.ConvertTime(instant, runTimeZone).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);

    private static DateTime? StartFromName(string fileName)
    {
        var match = StartInName.Match(fileName);
        return match.Success &&
               DateTime.TryParseExact(match.Groups["start"].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localStart)
            ? localStart
            : null;
    }
}

static class ProviderParser
{
    public static (Provider Provider, string ScenarioMethod) Parse(string method)
    {
        if (method.StartsWith("Liaison_", StringComparison.OrdinalIgnoreCase))
        {
            return (Provider.Liaison, method["Liaison_".Length..]);
        }

        if (method.StartsWith("MediatR_", StringComparison.OrdinalIgnoreCase))
        {
            return (Provider.MediatR, method["MediatR_".Length..]);
        }

        if (method.StartsWith("Direct_", StringComparison.OrdinalIgnoreCase))
        {
            return (Provider.Direct, method["Direct_".Length..]);
        }

        if (method.StartsWith("SourceGen_", StringComparison.OrdinalIgnoreCase))
        {
            return (Provider.SourceGen, method["SourceGen_".Length..]);
        }

        // A prefix ends at its underscore, so "LiaisonGen_" does not match a "LiaisonGenTyped_" method.
        if (method.StartsWith("LiaisonGen_", StringComparison.OrdinalIgnoreCase))
        {
            return (Provider.LiaisonGen, method["LiaisonGen_".Length..]);
        }

        if (method.StartsWith("LiaisonGenTyped_", StringComparison.OrdinalIgnoreCase))
        {
            return (Provider.LiaisonGenTyped, method["LiaisonGenTyped_".Length..]);
        }

        if (method.StartsWith("SourceGenTyped_", StringComparison.OrdinalIgnoreCase))
        {
            return (Provider.SourceGenTyped, method["SourceGenTyped_".Length..]);
        }

        return (Provider.Other, method);
    }
}

static class JsonReportParser
{
    public static IReadOnlyList<BenchmarkRow> Parse(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        using var document = JsonDocument.Parse(stream);

        if (!document.RootElement.TryGetProperty("Benchmarks", out var benchmarksElement) ||
            benchmarksElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"JSON file '{filePath}' does not look like a BenchmarkDotNet JSON report.");
        }

        var rows = new List<BenchmarkRow>();
        foreach (var benchmark in benchmarksElement.EnumerateArray())
        {
            var benchmarkType = benchmark.GetProperty("Type").GetString() ?? "Unknown";
            var method = benchmark.GetProperty("Method").GetString() ?? "Unknown";
            var displayInfo = benchmark.GetProperty("DisplayInfo").GetString();
            var jobName = ParseJobName(displayInfo);
            var runtimeVersion = ParseRuntimeVersion(displayInfo);

            var (provider, scenarioMethod) = ProviderParser.Parse(method);
            var parameters = ParseParameters(benchmark);

            var meanNs = benchmark.GetProperty("Statistics").GetProperty("Mean").GetDouble();
            var allocatedBytes = benchmark.GetProperty("Memory").GetProperty("BytesAllocatedPerOperation").GetInt64();

            rows.Add(new BenchmarkRow(
                BenchmarkType: benchmarkType,
                Method: method,
                Provider: provider,
                ScenarioMethod: scenarioMethod,
                Parameters: parameters,
                Job: jobName,
                RuntimeVersion: runtimeVersion,
                MeanNs: meanNs,
                AllocatedBytes: allocatedBytes));
        }

        return SelectPreferredJobs(rows);
    }

    private static IReadOnlyDictionary<string, string> ParseParameters(JsonElement benchmark)
    {
        if (!benchmark.TryGetProperty("Parameters", out var parametersElement))
        {
            return new Dictionary<string, string>();
        }

        var raw = parametersElement.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new Dictionary<string, string>();
        }

        // BenchmarkDotNet exports parameters as a formatted string (e.g. "HandlerCount=10").
        var dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = part.IndexOf('=', StringComparison.Ordinal);
            if (idx <= 0 || idx == part.Length - 1)
            {
                continue;
            }

            dictionary[part[..idx].Trim()] = part[(idx + 1)..].Trim();
        }

        return dictionary;
    }

    private static string? ParseJobName(string? displayInfo)
    {
        if (string.IsNullOrWhiteSpace(displayInfo))
        {
            return null;
        }

        // Example: "Send_DI.Liaison_Send: .NET 8.0(Runtime=.NET 8.0)"
        var colon = displayInfo.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0 || colon == displayInfo.Length - 1)
        {
            return null;
        }

        var afterColon = displayInfo[(colon + 1)..].TrimStart();
        var paren = afterColon.IndexOf('(', StringComparison.Ordinal);
        return paren < 0 ? afterColon : afterColon[..paren];
    }

    private static string? ParseRuntimeVersion(string? displayInfo)
    {
        if (string.IsNullOrWhiteSpace(displayInfo))
        {
            return null;
        }

        // Example: "Send_DI.Liaison_Send: .NET 8.0(Runtime=.NET 8.0)"
        return RuntimeVersion.TryExtract(displayInfo);
    }

    private static List<BenchmarkRow> SelectPreferredJobs(List<BenchmarkRow> rows)
    {
        var best = new Dictionary<(string ScenarioKey, Provider Provider, string RuntimeVersion), BenchmarkRow>();
        foreach (var row in rows)
        {
            var key = (row.ScenarioKey, row.Provider, row.RuntimeVersion ?? string.Empty);
            if (!best.TryGetValue(key, out var existing))
            {
                best[key] = row;
                continue;
            }

            if (JobPriority(row.Job) < JobPriority(existing.Job))
            {
                best[key] = row;
            }
        }

        return best.Values.OrderBy(r => r.ScenarioKey, StringComparer.Ordinal).ToList();
    }

    private static int JobPriority(string? job)
    {
        if (string.IsNullOrWhiteSpace(job))
        {
            return 3;
        }

        if (job.Equals("Dry", StringComparison.OrdinalIgnoreCase))
        {
            return 10;
        }

        if (job.StartsWith(".NET", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        return 2;
    }
}

static class CsvReportParser
{
    public static IReadOnlyList<BenchmarkRow> Parse(string filePath)
    {
        using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var headerLine = reader.ReadLine();
        if (headerLine is null)
        {
            return Array.Empty<BenchmarkRow>();
        }

        var headers = Csv.SplitLine(headerLine);
        var headerIndex = headers
            .Select((name, index) => (name, index))
            .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

        if (!headerIndex.TryGetValue("Method", out var methodIndex) ||
            !headerIndex.TryGetValue("Mean", out var meanIndex) ||
            !headerIndex.TryGetValue("Allocated", out var allocatedIndex))
        {
            throw new InvalidOperationException($"CSV file '{filePath}' does not contain required columns.");
        }

        var jobIndex = headerIndex.TryGetValue("Job", out var jobIndexValue) ? jobIndexValue : -1;
        var runtimeIndex = headerIndex.TryGetValue("Runtime", out var runtimeIndexValue) ? runtimeIndexValue : -1;

        var parameters = ResolveParameterColumns(headers, headerIndex);
        var benchmarkType = BenchmarkTypeFromFileName(filePath);

        var rows = new List<BenchmarkRow>();
        while (!reader.EndOfStream)
        {
            var line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = Csv.SplitLine(line);
            if (fields.Length != headers.Length)
            {
                continue;
            }

            var method = fields[methodIndex];
            var (provider, scenarioMethod) = ProviderParser.Parse(method);

            var runtimeVersion = runtimeIndex >= 0 ? RuntimeVersion.TryExtract(fields[runtimeIndex]) : null;
            var job = jobIndex >= 0 ? fields[jobIndex] : null;

            var meanNs = MeasurementParser.ParseTimeToNanoseconds(fields[meanIndex]);
            var allocatedBytes = MeasurementParser.ParseBytes(fields[allocatedIndex]);

            var paramDictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, index) in parameters)
            {
                var value = fields[index];
                if (!string.IsNullOrWhiteSpace(value) && !value.Equals("Default", StringComparison.OrdinalIgnoreCase))
                {
                    paramDictionary[name] = value;
                }
            }

            rows.Add(new BenchmarkRow(
                BenchmarkType: benchmarkType,
                Method: method,
                Provider: provider,
                ScenarioMethod: scenarioMethod,
                Parameters: paramDictionary,
                Job: job,
                RuntimeVersion: runtimeVersion,
                MeanNs: meanNs,
                AllocatedBytes: allocatedBytes));
        }

        return SelectPreferredJobs(rows);
    }

    private static IReadOnlyList<(string name, int index)> ResolveParameterColumns(string[] headers, IReadOnlyDictionary<string, int> headerIndex)
    {
        if (!headerIndex.TryGetValue("WarmupCount", out var warmupCountIndex) ||
            !headerIndex.TryGetValue("Mean", out var meanIndex))
        {
            return Array.Empty<(string, int)>();
        }

        if (meanIndex <= warmupCountIndex + 1)
        {
            return Array.Empty<(string, int)>();
        }

        var list = new List<(string, int)>();
        for (var i = warmupCountIndex + 1; i < meanIndex; i++)
        {
            list.Add((headers[i], i));
        }

        return list;
    }

    private static List<BenchmarkRow> SelectPreferredJobs(List<BenchmarkRow> rows)
    {
        var best = new Dictionary<(string ScenarioKey, Provider Provider, string RuntimeVersion), BenchmarkRow>();
        foreach (var row in rows)
        {
            var key = (row.ScenarioKey, row.Provider, row.RuntimeVersion ?? string.Empty);
            if (!best.TryGetValue(key, out var existing))
            {
                best[key] = row;
                continue;
            }

            if (JobPriority(row.Job, row.RuntimeVersion) < JobPriority(existing.Job, existing.RuntimeVersion))
            {
                best[key] = row;
            }
        }

        return best.Values.OrderBy(r => r.ScenarioKey, StringComparer.Ordinal).ToList();
    }

    private static int JobPriority(string? job, string? runtimeVersion)
    {
        if (string.IsNullOrWhiteSpace(job))
        {
            return 3;
        }

        if (job.Equals("Dry", StringComparison.OrdinalIgnoreCase))
        {
            return 10;
        }

        if (!string.IsNullOrWhiteSpace(runtimeVersion) &&
            job.Contains(runtimeVersion, StringComparison.OrdinalIgnoreCase) &&
            job.StartsWith(".NET", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (job.StartsWith(".NET", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 2;
    }

    private static string BenchmarkTypeFromFileName(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);

        var reportIndex = name.IndexOf("-report", StringComparison.OrdinalIgnoreCase);
        if (reportIndex > 0)
        {
            name = name[..reportIndex];
        }

        var lastDot = name.LastIndexOf('.');
        return lastDot >= 0 ? name[(lastDot + 1)..] : name;
    }
}

static class MarkdownReportParser
{
    public static IReadOnlyList<BenchmarkRow> Parse(string filePath)
    {
        var lines = File.ReadAllLines(filePath);
        var tableStart = Array.FindIndex(lines, line => line.TrimStart().StartsWith("|", StringComparison.Ordinal));
        if (tableStart < 0 || tableStart >= lines.Length - 2)
        {
            return Array.Empty<BenchmarkRow>();
        }

        var headerLine = lines[tableStart];
        var separatorLine = lines[tableStart + 1];
        if (!separatorLine.Contains("---", StringComparison.Ordinal))
        {
            return Array.Empty<BenchmarkRow>();
        }

        var headers = Markdown.SplitRow(headerLine);
        var headerIndex = headers
            .Select((name, index) => (name, index))
            .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

        if (!headerIndex.TryGetValue("Method", out var methodIndex) ||
            !headerIndex.TryGetValue("Mean", out var meanIndex) ||
            !headerIndex.TryGetValue("Allocated", out var allocatedIndex))
        {
            return Array.Empty<BenchmarkRow>();
        }

        var jobIndex = headerIndex.TryGetValue("Job", out var jobIndexValue) ? jobIndexValue : -1;
        var runtimeIndex = headerIndex.TryGetValue("Runtime", out var runtimeIndexValue) ? runtimeIndexValue : -1;
        var benchmarkType = BenchmarkTypeFromFileName(filePath);

        var parameters = ResolveParameterColumns(headers, headerIndex);
        var rows = new List<BenchmarkRow>();

        for (var i = tableStart + 2; i < lines.Length; i++)
        {
            var rowLine = lines[i].Trim();
            if (!rowLine.StartsWith("|", StringComparison.Ordinal))
            {
                break;
            }

            var fields = Markdown.SplitRow(rowLine);
            if (fields.Count != headers.Count)
            {
                continue;
            }

            var method = fields[methodIndex];
            var (provider, scenarioMethod) = ProviderParser.Parse(method);
            var runtimeVersion = runtimeIndex >= 0 ? RuntimeVersion.TryExtract(fields[runtimeIndex]) : null;
            var job = jobIndex >= 0 ? fields[jobIndex] : null;
            var meanNs = MeasurementParser.ParseTimeToNanoseconds(fields[meanIndex]);
            var allocatedBytes = MeasurementParser.ParseBytes(fields[allocatedIndex]);

            var paramDictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, index) in parameters)
            {
                var value = fields[index];
                if (!string.IsNullOrWhiteSpace(value))
                {
                    paramDictionary[name] = value;
                }
            }

            rows.Add(new BenchmarkRow(
                BenchmarkType: benchmarkType,
                Method: method,
                Provider: provider,
                ScenarioMethod: scenarioMethod,
                Parameters: paramDictionary,
                Job: job,
                RuntimeVersion: runtimeVersion,
                MeanNs: meanNs,
                AllocatedBytes: allocatedBytes));
        }

        return SelectPreferredJobs(rows);
    }

    private static IReadOnlyList<(string name, int index)> ResolveParameterColumns(IReadOnlyList<string> headers, IReadOnlyDictionary<string, int> headerIndex)
    {
        if (!headerIndex.TryGetValue("Runtime", out var runtimeIndex) ||
            !headerIndex.TryGetValue("Mean", out var meanIndex))
        {
            return Array.Empty<(string, int)>();
        }

        if (meanIndex <= runtimeIndex + 1)
        {
            return Array.Empty<(string, int)>();
        }

        var list = new List<(string, int)>();
        for (var i = runtimeIndex + 1; i < meanIndex; i++)
        {
            if (headers[i].Equals("Job", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            list.Add((headers[i], i));
        }

        return list;
    }

    private static string BenchmarkTypeFromFileName(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);

        var reportIndex = name.IndexOf("-report", StringComparison.OrdinalIgnoreCase);
        if (reportIndex > 0)
        {
            name = name[..reportIndex];
        }

        var lastDot = name.LastIndexOf('.');
        return lastDot >= 0 ? name[(lastDot + 1)..] : name;
    }

    private static List<BenchmarkRow> SelectPreferredJobs(List<BenchmarkRow> rows)
    {
        var best = new Dictionary<(string ScenarioKey, Provider Provider, string RuntimeVersion), BenchmarkRow>();
        foreach (var row in rows)
        {
            var key = (row.ScenarioKey, row.Provider, row.RuntimeVersion ?? string.Empty);
            if (!best.TryGetValue(key, out var existing))
            {
                best[key] = row;
                continue;
            }

            if (JobPriority(row.Job, row.RuntimeVersion) < JobPriority(existing.Job, existing.RuntimeVersion))
            {
                best[key] = row;
            }
        }

        return best.Values.OrderBy(r => r.ScenarioKey, StringComparer.Ordinal).ToList();
    }

    private static int JobPriority(string? job, string? runtimeVersion)
    {
        if (string.IsNullOrWhiteSpace(job))
        {
            return 3;
        }

        if (job.Equals("Dry", StringComparison.OrdinalIgnoreCase))
        {
            return 10;
        }

        if (!string.IsNullOrWhiteSpace(runtimeVersion) &&
            job.Contains(runtimeVersion, StringComparison.OrdinalIgnoreCase) &&
            job.StartsWith(".NET", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (job.StartsWith(".NET", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 2;
    }
}

static class Csv
{
    public static string[] SplitLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }
            else
            {
                if (ch == ',')
                {
                    fields.Add(current.ToString());
                    current.Clear();
                }
                else if (ch == '"')
                {
                    inQuotes = true;
                }
                else
                {
                    current.Append(ch);
                }
            }
        }

        fields.Add(current.ToString());
        return fields.ToArray();
    }
}

static class Markdown
{
    public static List<string> SplitRow(string row)
    {
        // | col1 | col2 |
        var trimmed = row.Trim();
        if (trimmed.StartsWith("|", StringComparison.Ordinal))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith("|", StringComparison.Ordinal))
        {
            trimmed = trimmed[..^1];
        }

        return trimmed
            .Split('|')
            .Select(cell => cell.Trim())
            .ToList();
    }
}

static class MeasurementParser
{
    public static double ParseTimeToNanoseconds(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return double.NaN;
        }

        value = value.Trim();
        value = value.Replace(",", "", StringComparison.Ordinal);

        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return double.NaN;
        }

        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return double.NaN;
        }

        if (parts.Length == 1)
        {
            return number;
        }

        var unit = parts[1];
        return unit switch
        {
            "ns" => number,
            "us" => number * 1_000.0,
            "µs" => number * 1_000.0,
            "ms" => number * 1_000_000.0,
            "s" => number * 1_000_000_000.0,
            _ => number,
        };
    }

    public static long ParseBytes(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "-" || value.Equals("NA", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        value = value.Trim();
        value = value.Replace(",", "", StringComparison.Ordinal);

        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return 0;
        }

        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return 0;
        }

        if (parts.Length == 1)
        {
            return (long)Math.Round(number);
        }

        return parts[1] switch
        {
            "B" => (long)Math.Round(number),
            "KB" => (long)Math.Round(number * 1024.0),
            "MB" => (long)Math.Round(number * 1024.0 * 1024.0),
            "GB" => (long)Math.Round(number * 1024.0 * 1024.0 * 1024.0),
            _ => (long)Math.Round(number),
        };
    }
}

sealed record Summary(
    int SchemaVersion,
    DateTimeOffset GeneratedAtUtc,
    MachineInfo Machine,
    SourceInfo Source,
    IReadOnlyList<ScenarioSummary> Scenarios)
{
    public static Summary FromResults(Options options, BenchmarkResults results)
    {
        var scenarios = ScenarioSummary.Build(results.Rows);

        return new Summary(
            SchemaVersion: 1,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            Machine: new MachineInfo(options.Machine, options.Os, options.Arch, options.Runtime),
            Source: new SourceInfo(results.RunTimestampUtc, results.Sources),
            Scenarios: scenarios);
    }
}

sealed record MachineInfo(string Name, string Os, string Arch, string Runtime);

sealed record SourceInfo(DateTimeOffset RunTimestampUtc, IReadOnlyList<SourceReport> Reports);

sealed record MeasurementSummary(double MeanNs, long AllocatedBytes);

sealed record ScenarioSummary(
    string Label,
    MeasurementSummary? Liaison,
    MeasurementSummary? MediatR,
    double? Speedup,
    double? AllocReductionPct,
    MeasurementSummary? Direct = null,
    MeasurementSummary? SourceGen = null,
    MeasurementSummary? LiaisonGen = null,
    MeasurementSummary? LiaisonGenTyped = null,
    MeasurementSummary? SourceGenTyped = null)
{
    public static IReadOnlyList<ScenarioSummary> Build(IEnumerable<BenchmarkRow> rows)
    {
        var byScenario = new Dictionary<string, Dictionary<Provider, BenchmarkRow>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!byScenario.TryGetValue(row.ScenarioKey, out var providers))
            {
                providers = new Dictionary<Provider, BenchmarkRow>();
                byScenario[row.ScenarioKey] = providers;
            }

            providers[row.Provider] = row;
        }

        var scenarios = new List<ScenarioSummary>();
        foreach (var (label, providers) in byScenario.OrderBy(kvp => kvp.Key, StringComparer.Ordinal))
        {
            providers.TryGetValue(Provider.Liaison, out var liaison);
            providers.TryGetValue(Provider.MediatR, out var mediatR);

            MeasurementSummary? liaisonMeasurement = liaison is null
                ? null
                : new MeasurementSummary(liaison.MeanNs, liaison.AllocatedBytes);

            MeasurementSummary? mediatRMeasurement = mediatR is null
                ? null
                : new MeasurementSummary(mediatR.MeanNs, mediatR.AllocatedBytes);

            double? speedup = null;
            double? allocReductionPct = null;

            if (liaisonMeasurement is not null && mediatRMeasurement is not null &&
                liaisonMeasurement.MeanNs > 0 &&
                mediatRMeasurement.MeanNs > 0)
            {
                speedup = mediatRMeasurement.MeanNs / liaisonMeasurement.MeanNs;
            }

            if (liaisonMeasurement is not null && mediatRMeasurement is not null &&
                mediatRMeasurement.AllocatedBytes > 0)
            {
                allocReductionPct = 100.0 * (1.0 - ((double)liaisonMeasurement.AllocatedBytes / mediatRMeasurement.AllocatedBytes));
            }

            // Speedup and AllocReductionPct stay Liaison against MediatR. The direct-call baseline and
            // the generated mediators are recorded as raw measurements.
            scenarios.Add(new ScenarioSummary(
                label,
                liaisonMeasurement,
                mediatRMeasurement,
                speedup,
                allocReductionPct,
                Measurement(providers, Provider.Direct),
                Measurement(providers, Provider.SourceGen),
                Measurement(providers, Provider.LiaisonGen),
                Measurement(providers, Provider.LiaisonGenTyped),
                Measurement(providers, Provider.SourceGenTyped)));
        }

        return scenarios;
    }

    private static MeasurementSummary? Measurement(Dictionary<Provider, BenchmarkRow> providers, Provider provider)
        => providers.TryGetValue(provider, out var row)
            ? new MeasurementSummary(row.MeanNs, row.AllocatedBytes)
            : null;
}

static class SummaryWriter
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static void Write(Summary summary, string outDir)
    {
        Directory.CreateDirectory(outDir);

        var jsonPath = Path.Combine(outDir, "latest.summary.json");
        var mdPath = Path.Combine(outDir, "latest.summary.md");

        var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions
        {
            WriteIndented = true,
        });

        File.WriteAllText(jsonPath, json + Environment.NewLine, Utf8NoBom);
        File.WriteAllText(mdPath, ToMarkdown(summary), Utf8NoBom);
    }

    private static string ToMarkdown(Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Benchmarks summary ({summary.Machine.Name})");
        sb.AppendLine();
        sb.AppendLine($"- OS: {summary.Machine.Os}");
        sb.AppendLine($"- Arch: {summary.Machine.Arch}");
        sb.AppendLine($"- Runtime: {summary.Machine.Runtime}");
        var sourceFormats = string.Join(
            ", ",
            summary.Source.Reports
                .Select(report => report.Format)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
        sb.AppendLine($"- Source formats: {sourceFormats}");
        sb.AppendLine($"- Source files: {summary.Source.Reports.Count}");
        sb.AppendLine($"- Run timestamp (UTC): {summary.Source.RunTimestampUtc:O}");
        sb.AppendLine();

        sb.AppendLine("Speedup and alloc reduction compare Liaison with MediatR. Direct is the handler called with no mediator; LiaisonGen is Liaison's generated mediator; SourceGen is martinothamar/Mediator. A Typed column is a generated mediator called through the overload of its own class, the others are called through their IMediator.");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Direct (ns) | Liaison (ns) | LiaisonGen (ns) | LiaisonGenTyped (ns) | MediatR (ns) | SourceGen (ns) | SourceGenTyped (ns) | Speedup | Direct (B/op) | Liaison (B/op) | LiaisonGen (B/op) | LiaisonGenTyped (B/op) | MediatR (B/op) | SourceGen (B/op) | SourceGenTyped (B/op) | Alloc reduction |");
        sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (var scenario in summary.Scenarios)
        {
            var speedup = scenario.Speedup is null ? "N/A" : $"{scenario.Speedup.Value:0.##}x";
            var allocReduction = scenario.AllocReductionPct is null ? "N/A" : $"{scenario.AllocReductionPct.Value:0.#}%";

            sb.AppendLine(
                $"| {Escape(scenario.Label)} | {Mean(scenario.Direct)} | {Mean(scenario.Liaison)} | {Mean(scenario.LiaisonGen)} | {Mean(scenario.LiaisonGenTyped)} | {Mean(scenario.MediatR)} | {Mean(scenario.SourceGen)} | {Mean(scenario.SourceGenTyped)} | {speedup} " +
                $"| {Alloc(scenario.Direct)} | {Alloc(scenario.Liaison)} | {Alloc(scenario.LiaisonGen)} | {Alloc(scenario.LiaisonGenTyped)} | {Alloc(scenario.MediatR)} | {Alloc(scenario.SourceGen)} | {Alloc(scenario.SourceGenTyped)} | {allocReduction} |");
        }

        return sb.ToString();
    }

    private static string Mean(MeasurementSummary? measurement)
        => measurement?.MeanNs.ToString("0.##", CultureInfo.InvariantCulture) ?? "N/A";

    private static string Alloc(MeasurementSummary? measurement)
        => measurement?.AllocatedBytes.ToString(CultureInfo.InvariantCulture) ?? "N/A";

    private static string Escape(string value)
        => value.Replace("|", "\\|", StringComparison.Ordinal);
}
