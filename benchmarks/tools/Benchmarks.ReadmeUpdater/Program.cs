using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

return ReadmeUpdaterTool.Run(args, Console.Error);

static class ReadmeUpdaterTool
{
    private const string Usage = """
Benchmarks.ReadmeUpdater

Rewrites the README benchmarks block from committed summary JSON files.

Usage:
  dotnet run --project benchmarks/tools/Benchmarks.ReadmeUpdater -- \
    --readme "<path>" \
    --ryzen "<path>" \
    [--apple "<path>"] \
    [--rpi "<path>"]

Example:
  dotnet run --project benchmarks/tools/Benchmarks.ReadmeUpdater -- \
    --readme "README.md" \
    --ryzen "benchmarks/results/ryzen-win11/latest.summary.json" \
    --apple "benchmarks/results/apple-m3-macos/latest.summary.json" \
    --rpi "benchmarks/results/rpi5-linux/latest.summary.json"
""";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // The writer is a parameter so that a test can run the tool and read what it reported.
    public static int Run(string[] args, TextWriter error)
    {
        try
        {
            var options = Options.Parse(args);

            var machines = new List<Summary> { SummaryLoader.LoadRequired(options.RyzenPath) };
            AddOptional(machines, options.ApplePath, "--apple", error);
            AddOptional(machines, options.RpiPath, "--rpi", error);

            var readmeText = File.ReadAllText(options.ReadmePath);
            var newline = Newline.Detect(readmeText);

            var markdown = BenchmarksMarkdown.Generate(machines, newline);

            var updatedReadme = ReadmeRewriter.ReplaceBetweenMarkers(
                readmeText,
                ReadmeRewriter.BeginMarker,
                ReadmeRewriter.EndMarker,
                markdown,
                newline);

            if (!string.Equals(readmeText, updatedReadme, StringComparison.Ordinal))
            {
                File.WriteAllText(options.ReadmePath, updatedReadme, Utf8NoBom);
            }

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

    private static void AddOptional(List<Summary> machines, string? path, string optionName, TextWriter error)
    {
        var summary = SummaryLoader.LoadOptional(path, optionName, error);
        if (summary is not null)
        {
            machines.Add(summary);
        }
    }
}

sealed record Options(
    string ReadmePath,
    string RyzenPath,
    string? ApplePath,
    string? RpiPath)
{
    public static Options Parse(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("-h", StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Missing required arguments.");
        }

        string? readme = null;
        string? ryzen = null;
        string? apple = null;
        string? rpi = null;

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
                case "--readme":
                    readme = value;
                    break;
                case "--ryzen":
                    ryzen = value;
                    break;
                case "--apple":
                    apple = value;
                    break;
                case "--rpi":
                    rpi = value;
                    break;
                default:
                    throw new InvalidOperationException($"Unknown option '{arg}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(readme) || string.IsNullOrWhiteSpace(ryzen))
        {
            throw new InvalidOperationException("Missing required arguments.");
        }

        if (!File.Exists(readme))
        {
            throw new InvalidOperationException($"README not found: '{readme}'.");
        }

        return new Options(ReadmePath: readme, RyzenPath: ryzen, ApplePath: apple, RpiPath: rpi);
    }
}

static class SummaryLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static Summary LoadRequired(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Required summary JSON not found: '{path}'.");
        }

        return Load(path);
    }

    public static Summary? LoadOptional(string? path, string optionName, TextWriter error)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (!File.Exists(path))
        {
            error.WriteLine($"Warning: {optionName} file not found: '{path}'. That machine is left out.");
            return null;
        }

        return Load(path);
    }

    private static Summary Load(string path)
    {
        var json = File.ReadAllText(path);
        var summary = JsonSerializer.Deserialize<Summary>(json, JsonOptions);
        if (summary is null)
        {
            throw new InvalidOperationException($"Unable to parse summary JSON: '{path}'.");
        }

        if (summary.SchemaVersion <= 0)
        {
            throw new InvalidOperationException($"Unsupported schema version in '{path}': {summary.SchemaVersion}.");
        }

        if (summary.Machine is null || summary.Source is null || summary.Scenarios is null ||
            summary.Scenarios.Any(scenario => string.IsNullOrEmpty(scenario?.Label)))
        {
            throw new InvalidOperationException(
                $"Incomplete summary JSON: '{path}'. It needs Machine, Source and Scenarios, and a Label on every scenario.");
        }

        return summary;
    }
}

sealed record Summary(
    int SchemaVersion,
    DateTimeOffset GeneratedAtUtc,
    MachineInfo Machine,
    SourceInfo Source,
    IReadOnlyList<ScenarioSummary> Scenarios);

sealed record MachineInfo(string Name, string Os, string Arch, string Runtime);

sealed record SourceInfo(DateTimeOffset RunTimestampUtc, IReadOnlyList<SourceReport> Reports);

sealed record SourceReport(string Format, string FileName);

// One measurement per row of the benchmark harness. A summary written before a row existed has none for it.
sealed record ScenarioSummary(
    string Label,
    MeasurementSummary? Direct,
    MeasurementSummary? Liaison,
    MeasurementSummary? MediatR,
    MeasurementSummary? LiaisonGen,
    MeasurementSummary? SourceGen,
    MeasurementSummary? LiaisonGenTyped,
    MeasurementSummary? SourceGenTyped);

sealed record MeasurementSummary(double MeanNs, long AllocatedBytes);

static class BenchmarksMarkdown
{
    // Legend is the line that explains the column under the introduction, for a column that needs one.
    private sealed record Column(string Title, Func<ScenarioSummary, MeasurementSummary?> Measurement, string? Legend = null);

    // One way of calling a mediator. A table holds one of them, so that every number in it compares
    // with every other: a call through the overload of a generated class is not a call through an interface.
    private sealed record CallStyle(string Caption, Column[] Mediators, string? Legend = null);

    private static readonly Column DirectCall = new(
        "Direct call",
        scenario => scenario.Direct,
        "- **Direct call**: the handlers called with no mediator and no behaviors, the floor under every other column.");

    // One table with every column would also be wider than a README page on GitHub, and scroll
    // sideways there. The column titles are short for the same reason.
    private static readonly CallStyle[] CallStyles =
    {
        new(
            "Calls through `IMediator`",
            new Column[]
            {
                new("Liaison", scenario => scenario.Liaison, "- **Liaison**: the mediator that `AddMediator()` registers."),
                new("MediatR", scenario => scenario.MediatR),
                new("Liaison generated", scenario => scenario.LiaisonGen, "- **Liaison generated**: the mediator that Liaison's source generator emits."),
                new("Mediator (martinothamar)", scenario => scenario.SourceGen, "- **Mediator (martinothamar)**: martinothamar/Mediator, a source-generated mediator."),
            }),
        new(
            "Typed calls",
            new Column[]
            {
                new("Liaison generated", scenario => scenario.LiaisonGenTyped),
                new("Mediator (martinothamar)", scenario => scenario.SourceGenTyped),
            },
            "- **Typed calls**: the two generated mediators again, each called through the overload that its class has for the message type, not through its `IMediator` interface."),
    };

    // A machine is rendered from its own summary alone, under a line that names its runtime and the
    // date of its run: the summaries of two machines can come from different runs of different
    // harness versions.
    public static string Generate(IReadOnlyList<Summary> machines, string newline)
    {
        var diMachines = MachinesOf(machines, builderMode: false);
        var builderMachines = MachinesOf(machines, builderMode: true);

        var sb = new StringBuilder();

        sb.AppendLine("## Benchmarks");
        sb.AppendLine();
        sb.AppendLine("These are microbenchmarks. The handlers complete synchronously and do no work, so a number here is the cost of the dispatch around a handler, not the speed of an application. Liaison is built from the source of this repository as it was at the time of a run, not from a released package. What each scenario measures, which versions of the other libraries the harness pins and how to run it are in [benchmarks/README.md](benchmarks/README.md).");
        sb.AppendLine();
        sb.AppendLine("All mediators are resolved from a DI scope, with the same handler lifetime and a sequential publisher. Run dates are in UTC.");
        AppendLegend(sb, diMachines);
        AppendMachines(sb, diMachines);

        // Builder-mode numbers never share a headline with the DI numbers above: the two are not like for like.
        if (builderMachines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Builder mode");
            sb.AppendLine();
            sb.AppendLine("Not a like-for-like comparison. Liaison runs in builder mode, without a DI container. MediatR has no such mode, so it runs in its closest equivalent: the mediator and its handlers held as singletons in a container. Do not read these rows next to the DI rows above.");
            AppendMachines(sb, builderMachines);
        }

        return sb.ToString().ReplaceLineEndings(newline);
    }

    // A machine whose summary has nothing to show for the mode is not in that section.
    private static List<MachineTables> MachinesOf(IReadOnlyList<Summary> machines, bool builderMode)
        => machines
            .Select(machine => MachineTables.Of(machine, builderMode))
            .Where(machine => machine.Tables.Count > 0)
            .ToList();

    private static void AppendLegend(StringBuilder sb, IReadOnlyList<MachineTables> machines)
    {
        var tables = machines.SelectMany(machine => machine.Tables).ToList();

        var lines = new List<string?>();
        lines.Add(tables.Any(table => table.Columns.Contains(DirectCall)) ? DirectCall.Legend : null);
        foreach (var style in CallStyles)
        {
            lines.AddRange(style.Mediators
                .Where(column => tables.Any(table => table.Columns.Contains(column)))
                .Select(column => column.Legend));
            lines.Add(tables.Any(table => table.Style == style) ? style.Legend : null);
        }

        var shown = lines.Where(line => line is not null).ToList();
        if (shown.Count == 0)
        {
            return;
        }

        sb.AppendLine();
        foreach (var line in shown)
        {
            sb.AppendLine(line);
        }
    }

    // Every machine has the same block. The first one is unfolded; the others are folded, each under
    // the line that names it, so that three machines do not make the page three times as long.
    private static void AppendMachines(StringBuilder sb, IReadOnlyList<MachineTables> machines)
    {
        for (var i = 0; i < machines.Count; i++)
        {
            var info = machines[i].Summary.Machine;
            var runDate = machines[i].Summary.Source.RunTimestampUtc.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            sb.AppendLine();
            sb.AppendLine(i == 0 ? "<details open>" : "<details>");
            sb.AppendLine($"<summary><b>{WebUtility.HtmlEncode($"{info.Name}: {info.Os}, {info.Arch}, {info.Runtime}, run of {runDate}")}</b></summary>");

            foreach (var table in machines[i].Tables)
            {
                sb.AppendLine();
                sb.AppendLine($"{table.Style.Caption}, mean time in nanoseconds:");
                sb.AppendLine();
                AppendTable(sb, machines[i].Scenarios, table.Columns, measurement => Formatting.FormatNanoseconds(measurement.MeanNs));
                sb.AppendLine();
                sb.AppendLine($"{table.Style.Caption}, allocated bytes:");
                sb.AppendLine();
                AppendTable(sb, machines[i].Scenarios, table.Columns, measurement => Formatting.FormatBytes(measurement.AllocatedBytes));
            }

            sb.AppendLine();
            sb.AppendLine("</details>");
        }
    }

    private static void AppendTable(
        StringBuilder sb,
        IReadOnlyList<ScenarioSummary> scenarios,
        IReadOnlyList<Column> columns,
        Func<MeasurementSummary, string> format)
    {
        sb.Append("| Scenario |");
        foreach (var column in columns)
        {
            sb.Append($" {column.Title} |");
        }

        sb.AppendLine();

        sb.Append("| --- |");
        foreach (var _ in columns)
        {
            sb.Append(" ---: |");
        }

        sb.AppendLine();

        foreach (var scenario in scenarios)
        {
            sb.Append($"| {Formatting.EscapeTable(scenario.Label)} |");
            foreach (var column in columns)
            {
                var measurement = column.Measurement(scenario);
                sb.Append($" {(measurement is null ? "N/A" : format(measurement))} |");
            }

            sb.AppendLine();
        }
    }

    // The columns of one call style that hold a measurement for at least one scenario of a machine.
    private sealed record StyleTable(CallStyle Style, IReadOnlyList<Column> Columns);

    // The scenarios of one machine in one mode, and its tables. A column without any measurement is
    // left out, and a call style without any mediator column has no table: the direct call alone
    // compares with nothing. A single missing measurement shows as N/A.
    private sealed record MachineTables(Summary Summary, IReadOnlyList<ScenarioSummary> Scenarios, IReadOnlyList<StyleTable> Tables)
    {
        public static MachineTables Of(Summary summary, bool builderMode)
        {
            var byLabel = summary.Scenarios.ToDictionary(scenario => scenario.Label, StringComparer.Ordinal);

            var scenarios = ScenarioOrdering.Order(byLabel.Keys)
                .Where(label => IsBuilderMode(label) == builderMode)
                .Select(label => byLabel[label])
                .ToList();

            bool Measured(Column column) => scenarios.Any(scenario => column.Measurement(scenario) is not null);

            var tables = new List<StyleTable>();
            foreach (var style in CallStyles)
            {
                var mediators = style.Mediators.Where(Measured).ToList();
                if (mediators.Count > 0)
                {
                    tables.Add(new StyleTable(style, Measured(DirectCall) ? mediators.Prepend(DirectCall).ToList() : mediators));
                }
            }

            return new MachineTables(summary, scenarios, tables);
        }
    }

    // Builder-mode benchmark classes. Send_SingleHandler and Publish_MultiHandler are the names
    // these classes had in result files produced before they were renamed.
    private static bool IsBuilderMode(string label)
    {
        var separator = label.IndexOf('/');
        var benchmarkType = separator < 0 ? label : label[..separator];
        return benchmarkType.EndsWith("_Builder", StringComparison.Ordinal)
            || benchmarkType is "Send_SingleHandler" or "Publish_MultiHandler";
    }
}

static class ScenarioOrdering
{
    public static IReadOnlyList<string> Order(IEnumerable<string> labels)
        => labels
            .Select(label => (label, key: ScenarioSortKey.Parse(label)))
            .OrderBy(tuple => tuple.key, ScenarioSortKeyComparer.Instance)
            .Select(tuple => tuple.label)
            .ToList();

    private sealed record ScenarioSortKey(
        string BenchmarkType,
        string ScenarioMethod,
        IReadOnlyList<(string Name, string Value)> Parameters)
    {
        public static ScenarioSortKey Parse(string label)
        {
            var slashIndex = label.IndexOf('/', StringComparison.Ordinal);
            if (slashIndex <= 0 || slashIndex == label.Length - 1)
            {
                return new ScenarioSortKey(label, string.Empty, Array.Empty<(string, string)>());
            }

            var benchmarkType = label[..slashIndex];
            var remainder = label[(slashIndex + 1)..];

            var paramsIndex = remainder.IndexOf(" (", StringComparison.Ordinal);
            if (paramsIndex < 0)
            {
                return new ScenarioSortKey(benchmarkType, remainder, Array.Empty<(string, string)>());
            }

            var scenarioMethod = remainder[..paramsIndex];
            var paramText = remainder[(paramsIndex + 2)..];
            if (paramText.EndsWith(")", StringComparison.Ordinal))
            {
                paramText = paramText[..^1];
            }

            var parameters = new List<(string Name, string Value)>();
            foreach (var part in paramText.Split(", ", StringSplitOptions.RemoveEmptyEntries))
            {
                var equalsIndex = part.IndexOf('=', StringComparison.Ordinal);
                if (equalsIndex <= 0 || equalsIndex == part.Length - 1)
                {
                    parameters.Add((part, string.Empty));
                    continue;
                }

                parameters.Add((part[..equalsIndex], part[(equalsIndex + 1)..]));
            }

            return new ScenarioSortKey(benchmarkType, scenarioMethod, parameters);
        }
    }

    private sealed class ScenarioSortKeyComparer : IComparer<ScenarioSortKey>
    {
        public static ScenarioSortKeyComparer Instance { get; } = new();

        public int Compare(ScenarioSortKey? x, ScenarioSortKey? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            var cmp = MethodGroup(x.ScenarioMethod).CompareTo(MethodGroup(y.ScenarioMethod));
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = string.Compare(x.BenchmarkType, y.BenchmarkType, StringComparison.Ordinal);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = string.Compare(x.ScenarioMethod, y.ScenarioMethod, StringComparison.Ordinal);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = CompareParameters(x.Parameters, y.Parameters);
            if (cmp != 0)
            {
                return cmp;
            }

            return 0;
        }

        private static int MethodGroup(string value)
        {
            if (value.Equals("Send", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (value.Equals("Publish", StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }

            return 2;
        }

        private static int CompareParameters(IReadOnlyList<(string Name, string Value)> left, IReadOnlyList<(string Name, string Value)> right)
        {
            var cmp = left.Count.CompareTo(right.Count);
            if (cmp != 0)
            {
                return cmp;
            }

            for (var i = 0; i < left.Count; i++)
            {
                cmp = string.Compare(left[i].Name, right[i].Name, StringComparison.Ordinal);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = CompareParameterValue(left[i].Value, right[i].Value);
                if (cmp != 0)
                {
                    return cmp;
                }
            }

            return 0;
        }

        private static int CompareParameterValue(string left, string right)
        {
            if (int.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out var leftInt) &&
                int.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rightInt))
            {
                return leftInt.CompareTo(rightInt);
            }

            if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var leftDouble) &&
                double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var rightDouble))
            {
                return leftDouble.CompareTo(rightDouble);
            }

            return string.Compare(left, right, StringComparison.Ordinal);
        }
    }
}

static class Formatting
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string EscapeTable(string value)
        => value.Replace("|", "\\|", StringComparison.Ordinal);

    // One unit for a whole column, so that its numbers compare at a glance.
    public static string FormatNanoseconds(double nanoseconds)
        => nanoseconds.ToString("0.##", Invariant);

    public static string FormatBytes(long bytes)
        => bytes.ToString(Invariant);
}

static class ReadmeRewriter
{
    public const string BeginMarker = "<!-- BENCHMARKS:BEGIN -->";
    public const string EndMarker = "<!-- BENCHMARKS:END -->";

    public static string ReplaceBetweenMarkers(string input, string beginMarker, string endMarker, string replacement, string newline)
    {
        var beginIndex = input.IndexOf(beginMarker, StringComparison.Ordinal);
        var endIndex = input.IndexOf(endMarker, StringComparison.Ordinal);
        if (beginIndex < 0 || endIndex < 0 || endIndex <= beginIndex)
        {
            throw new InvalidOperationException(
                $"README markers not found or invalid. Expected '{beginMarker}' before '{endMarker}'.");
        }

        var beginContentIndex = beginIndex + beginMarker.Length;
        var before = input[..beginContentIndex];
        var after = input[endIndex..];

        var normalizedReplacement = replacement.TrimEnd('\r', '\n');
        return before + newline + normalizedReplacement + newline + after;
    }
}

static class Newline
{
    public static string Detect(string text)
        => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
}
