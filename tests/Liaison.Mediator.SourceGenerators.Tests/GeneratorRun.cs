using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Liaison.Mediator.SourceGenerators.Tests;

/// <summary>
/// One run of <see cref="MediatorGenerator"/> over a compilation that the test builds from source text.
/// </summary>
internal sealed class GeneratorRun
{
    private static readonly ImmutableArray<MetadataReference> References = LoadReferences();

    // The references are the assemblies of the test process, whose versions differ from the ones the
    // container abstractions were built against. Every SDK project suppresses these two for the same reason.
    private static readonly ImmutableDictionary<string, ReportDiagnostic> UnificationWarnings =
        ImmutableDictionary<string, ReportDiagnostic>.Empty
            .Add("CS1701", ReportDiagnostic.Suppress)
            .Add("CS1702", ReportDiagnostic.Suppress);

    private static readonly SymbolDisplayFormat ShortNames = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private GeneratorRun(GeneratorDriver driver, Compilation input, Compilation output, ImmutableArray<Diagnostic> diagnostics)
    {
        Driver = driver;
        Input = input;
        Output = output;
        Diagnostics = diagnostics;
        Result = driver.GetRunResult().Results.Single();
    }

    public GeneratorDriver Driver { get; }

    public Compilation Input { get; }

    /// <summary>The compilation with the generated sources added.</summary>
    public Compilation Output { get; }

    /// <summary>What the generator reported and the compiler passes on: nothing that a <c>#pragma</c> suppresses.</summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }

    public GeneratorRunResult Result { get; }

    public ImmutableArray<GeneratedSourceResult> Sources => Result.GeneratedSources;

    public string SingleSource => Sources.Single().SourceText.ToString();

    /// <summary>What the compiler says about the generated files. Generated code is meant to add nothing.</summary>
    public ImmutableArray<Diagnostic> DiagnosticsInGeneratedCode
        => CompilerDiagnostics().Where(diagnostic => diagnostic.Location.SourceTree is { } tree && !Input.ContainsSyntaxTree(tree)).ToImmutableArray();

    /// <summary>Errors anywhere: in the test's own source or in the generated files.</summary>
    public ImmutableArray<Diagnostic> CompilerErrors
        => CompilerDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToImmutableArray();

    public static GeneratorRun Of(string source, LanguageVersion languageVersion = LanguageVersion.CSharp12)
        => Of(new[] { source }, languageVersion);

    public static GeneratorRun Of(
        string[] sources,
        LanguageVersion languageVersion = LanguageVersion.CSharp12,
        NullableContextOptions nullable = NullableContextOptions.Enable,
        IEnumerable<MetadataReference>? additionalReferences = null)
    {
        // Diagnose: missing or malformed XML documentation in generated code is reported, as it
        // is in a project that produces a documentation file.
        var parseOptions = new CSharpParseOptions(languageVersion, DocumentationMode.Diagnose);
        var compilation = Compile("Sample", sources, parseOptions, nullable, additionalReferences);

        var driver = CSharpGeneratorDriver.Create(
            new[] { new MediatorGenerator().AsSourceGenerator() },
            parseOptions: parseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        return Run(driver, compilation);
    }

    /// <summary>Runs the same driver over an edited compilation, as the IDE does after a keystroke.</summary>
    public GeneratorRun Again(Compilation edited) => Run(Driver, edited);

    /// <summary>Runs the same driver over this compilation with one more file.</summary>
    public GeneratorRun AgainWith(string path, string source)
    {
        var options = (CSharpParseOptions)Input.SyntaxTrees.First().Options;

        return Again(Input.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, options, path)));
    }

    /// <summary>Compiles a library for a test to reference: message types that live in another assembly.</summary>
    public static MetadataReference Library(string assemblyName, string source)
    {
        var compilation = Compile(
            assemblyName,
            new[] { source },
            new CSharpParseOptions(LanguageVersion.CSharp12),
            NullableContextOptions.Enable,
            additionalReferences: null);

        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(
                "The referenced library does not compile: " + string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        }

        return compilation.ToMetadataReference();
    }

    /// <summary>
    /// The typed overloads of a generated mediator, one line each and sorted, in the form
    /// <c>public Task&lt;int&gt; Send(Ping)</c>.
    /// </summary>
    public string[] TypedOverloads(string mediator = "Sample.AppMediator")
    {
        var type = Output.GetTypeByMetadataName(mediator)
            ?? throw new InvalidOperationException($"'{mediator}' is not a type of the compilation.");

        return type.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(method => method is { MethodKind: MethodKind.Ordinary, IsGenericMethod: false, IsStatic: false, Name: "Send" or "Publish" })
            .Select(method =>
                $"{method.DeclaredAccessibility.ToString().ToLowerInvariant()} {method.ReturnType.ToDisplayString(ShortNames)} " +
                $"{method.Name}({method.Parameters[0].Type.ToDisplayString(ShortNames)})")
            .OrderBy(line => line, StringComparer.Ordinal)
            .ToArray();
    }

    private ImmutableArray<Diagnostic> CompilerDiagnostics()
        => Output.GetDiagnostics().Where(diagnostic => diagnostic.Severity != DiagnosticSeverity.Hidden).ToImmutableArray();

    private static GeneratorRun Run(GeneratorDriver driver, Compilation compilation)
    {
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        // The driver marks a diagnostic that a #pragma covers; the compiler then leaves it out of the build output.
        return new GeneratorRun(driver, compilation, output, diagnostics.Where(diagnostic => !diagnostic.IsSuppressed).ToImmutableArray());
    }

    private static CSharpCompilation Compile(
        string assemblyName,
        string[] sources,
        CSharpParseOptions parseOptions,
        NullableContextOptions nullable,
        IEnumerable<MetadataReference>? additionalReferences)
    {
        var trees = sources.Select((source, index) => CSharpSyntaxTree.ParseText(source, parseOptions, path: $"Source{index}.cs"));

        return CSharpCompilation.Create(
            assemblyName,
            trees,
            additionalReferences is null ? References : References.AddRange(additionalReferences),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: nullable)
                .WithSpecificDiagnosticOptions(UnificationWarnings));
    }

    // The assemblies this test process runs on: the runtime, Liaison.Mediator and the container abstractions.
    private static ImmutableArray<MetadataReference> LoadReferences()
    {
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);

        return paths
            .Where(path => !Path.GetFileName(path).StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();
    }
}
