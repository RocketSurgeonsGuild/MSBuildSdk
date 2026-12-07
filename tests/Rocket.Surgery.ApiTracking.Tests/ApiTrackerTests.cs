namespace Rocket.Surgery.ApiTracking.Tests;

/// <summary>
///     Runs the tracker against a scratch solution outside the repository (so none of its build files apply): an analyzer project that
///     tracks its public API and its rule releases, and a multi-targeted library that treats warnings as errors.
/// </summary>
public class ApiTrackerTests
{
    private const string ReleasesHeader =
        "; Shipped analyzer releases\n; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md\n";

    [Test]
    [Timeout(600_000)]
    public async Task Fills_and_ships_api_and_release_files_from_the_analyzers(CancellationToken cancellationToken)
    {
        using var solution = new ScratchSolution();
        solution.Write(
            "an/an.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>netstandard2.0</TargetFramework>
                <Nullable>enable</Nullable>
                <LangVersion>latest</LangVersion>
                <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.CodeAnalysis.PublicApiAnalyzers" Version="5.6.0" PrivateAssets="all" />
                <PackageReference Include="Microsoft.CodeAnalysis.Analyzers" Version="5.3.0" PrivateAssets="all" />
                <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.14.0" PrivateAssets="all" />
                <AdditionalFiles Include="PublicAPI.Shipped.txt;PublicAPI.Unshipped.txt;AnalyzerReleases.Shipped.md;AnalyzerReleases.Unshipped.md" />
              </ItemGroup>
            </Project>
            """
        );
        solution.Write(
            "an/Analyzer.cs",
            """
            using System.Collections.Immutable;
            using Microsoft.CodeAnalysis;
            using Microsoft.CodeAnalysis.Diagnostics;

            namespace Demo;

            [DiagnosticAnalyzer(LanguageNames.CSharp)]
            public sealed class DemoAnalyzer : DiagnosticAnalyzer
            {
                private static readonly DiagnosticDescriptor Shipped = new("DEMO001", "T", "M", "Usage", DiagnosticSeverity.Warning, true);
                private static readonly DiagnosticDescriptor Added = new("DEMO002", "T", "M", "Design", DiagnosticSeverity.Error, true);
                public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Shipped, Added);
                public override void Initialize(AnalysisContext context)
                {
                    context.EnableConcurrentExecution();
                    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
                }
            }
            """
        );
        solution.Write("an/PublicAPI.Shipped.txt", "#nullable enable\n");
        solution.Write("an/PublicAPI.Unshipped.txt", "#nullable enable\n");
        // 1.0.0 shipped DEMO001 and DEMO009; the untagged 1.1.0 section is stale (DEMO003 no longer exists) and removed DEMO009 by hand.
        solution.Write(
            "an/AnalyzerReleases.Shipped.md",
            ReleasesHeader
          + """

            ## Release 1.0.0

            ### New Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            DEMO001 | Usage | Warning | DemoAnalyzer
            DEMO009 | Usage | Warning | DemoAnalyzer

            ## Release 1.1.0

            ### New Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            DEMO003 | Usage | Warning | DemoAnalyzer

            ### Removed Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            DEMO009 | Usage | Warning | DemoAnalyzer

            """
        );
        solution.Write("an/AnalyzerReleases.Unshipped.md", "; Unshipped analyzer release\n");
        solution.Write(
            "lib/lib.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net10.0;net8.0</TargetFrameworks>
                <Nullable>enable</Nullable>
                <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                <WarningsAsErrors>RS0016;RS0017</WarningsAsErrors>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.CodeAnalysis.PublicApiAnalyzers" Version="5.6.0" PrivateAssets="all" />
                <AdditionalFiles Include="PublicAPI.Shipped.txt;PublicAPI.Unshipped.txt;InternalAPI.Shipped.txt;InternalAPI.Unshipped.txt" />
              </ItemGroup>
            </Project>
            """
        );
        solution.Write(
            "lib/Widget.cs",
            """
            namespace Lib;

            public class Widget
            {
                public string? Name { get; set; }
                public void Kept() { }
                internal void Hidden() { }
            }
            """
        );
        // Like Rocket.Surgery.AssemblyInfo's generated constants: suppressed, so neither file lists them.
        solution.Write(
            "lib/AssemblyInfo.g.cs",
            """
            #pragma warning disable RS0016, RS0051
            namespace Lib;

            internal static partial class AssemblyInfo
            {
                public const string Commit = "0123456789abcdef";
            }

            public static class BuildInfo
            {
                public const string Branch = "main";
            }
            """
        );
        solution.Write("lib/PublicAPI.Shipped.txt", "#nullable enable\nLib.Widget\nLib.Widget.Removed() -> void\n");
        solution.Write("lib/PublicAPI.Unshipped.txt", "#nullable enable\nLib.Widget.Kept() -> void\n");
        // InternalAPI.* are missing: they are created.
        solution.CreateSolution();

        var result = await ApiTracker.RunAsync(new(solution.Solution) { Version = "1.1.0", IsVersionTagged = false }, cancellationToken);

        await Assert.That(solution.Read("lib/PublicAPI.Shipped.txt")).IsEqualTo(
            "#nullable enable\nLib.Widget\nLib.Widget.Kept() -> void\nLib.Widget.Name.get -> string?\nLib.Widget.Name.set -> void\nLib.Widget.Widget() -> void\n"
        );
        await Assert.That(solution.Read("lib/PublicAPI.Unshipped.txt")).IsEqualTo("#nullable enable\n");
        await Assert.That(solution.Read("lib/InternalAPI.Shipped.txt")).IsEqualTo("#nullable enable\nLib.Widget.Hidden() -> void\n");
        await Assert.That(solution.Read("lib/InternalAPI.Unshipped.txt")).IsEqualTo("#nullable enable\n");
        await Assert.That(solution.Read("an/AnalyzerReleases.Shipped.md")).IsEqualTo(
            ReleasesHeader
          + """

            ## Release 1.0.0

            ### New Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            DEMO001 | Usage | Warning | DemoAnalyzer
            DEMO009 | Usage | Warning | DemoAnalyzer

            ## Release 1.1.0

            ### New Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            DEMO002 | Design | Error | DemoAnalyzer

            ### Removed Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            DEMO009 | Usage | Warning | DemoAnalyzer

            """
        );
        await Assert.That(solution.Read("an/AnalyzerReleases.Unshipped.md")).IsEqualTo("; Unshipped analyzer release\n");
        await Assert.That(result.ReleaseVersion).IsEqualTo("1.1.0");

        // Up to date now: a verifying run finds nothing to change.
        var verify = await ApiTracker.RunAsync(new(solution.Solution) { Version = "1.1.0", IsVersionTagged = false, VerifyNoChanges = true }, cancellationToken);
        await Assert.That(verify.ChangedFiles).IsEmpty();
    }

    [Test]
    [Timeout(600_000)]
    public async Task Merges_every_compilation_of_a_project_built_more_than_once(CancellationToken cancellationToken)
    {
        // The solution builds lib once; app builds it again under another global property (as a browser app's
        // AdditionalProperties="RuntimeIdentifier=browser-wasm" does), with a different API. Same project, same framework: both
        // compilations must report, each to its own SARIF log, and the shipped file lists both APIs.
        using var solution = new ScratchSolution();
        solution.Write(
            "lib/lib.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <PropertyGroup Condition="'$(Flavor)' != ''">
                <DefineConstants>$(DefineConstants);FLAVORED</DefineConstants>
                <OutputPath>bin/$(Flavor)/</OutputPath>
                <IntermediateOutputPath>obj/$(Flavor)/</IntermediateOutputPath>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.CodeAnalysis.PublicApiAnalyzers" Version="5.6.0" PrivateAssets="all" />
                <AdditionalFiles Include="PublicAPI.Shipped.txt;PublicAPI.Unshipped.txt" />
              </ItemGroup>
            </Project>
            """
        );
        solution.Write(
            "lib/Widget.cs",
            """
            namespace Lib;

            public static class Widget
            {
            #if FLAVORED
                public static void Flavored() { }
            #else
                public static void Plain() { }
            #endif
            }
            """
        );
        solution.Write("lib/PublicAPI.Shipped.txt", "#nullable enable\n");
        solution.Write("lib/PublicAPI.Unshipped.txt", "#nullable enable\n");
        solution.Write(
            "app/app.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../lib/lib.csproj" AdditionalProperties="Flavor=Second" />
              </ItemGroup>
            </Project>
            """
        );
        solution.Write("app/App.cs", "namespace App;\n\ninternal static class Program\n{\n    private static void Main() => Lib.Widget.Flavored();\n}\n");
        solution.CreateSolution("lib/lib.csproj", "app/app.csproj");

        await ApiTracker.RunAsync(new(solution.Solution), cancellationToken);

        await Assert.That(solution.Read("lib/PublicAPI.Shipped.txt")).IsEqualTo(
            "#nullable enable\nLib.Widget\nstatic Lib.Widget.Flavored() -> void\nstatic Lib.Widget.Plain() -> void\n"
        );
        await Assert.That(solution.Read("lib/PublicAPI.Unshipped.txt")).IsEqualTo("#nullable enable\n");
    }

    [Test]
    [Timeout(600_000)]
    public async Task Accepts_a_compilation_skipped_as_up_to_date_when_another_one_reported(CancellationToken cancellationToken)
    {
        // app builds lib through its ProjectReference, then again under a global property that doesn't change the compilation (as a
        // ProjectReference with ReferenceOutputAssembly="false" or AdditionalProperties can). The second build's outputs are already
        // up to date, so CoreCompile is skipped and writes no SARIF log: the first compilation's log covers it.
        using var solution = new ScratchSolution();
        solution.Write(
            "lib/lib.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.CodeAnalysis.PublicApiAnalyzers" Version="5.6.0" PrivateAssets="all" />
                <AdditionalFiles Include="PublicAPI.Shipped.txt;PublicAPI.Unshipped.txt" />
              </ItemGroup>
            </Project>
            """
        );
        solution.Write("lib/Widget.cs", "namespace Lib;\n\npublic static class Widget\n{\n    public static void Plain() { }\n}\n");
        solution.Write("lib/PublicAPI.Shipped.txt", "#nullable enable\n");
        solution.Write("lib/PublicAPI.Unshipped.txt", "#nullable enable\n");
        solution.Write(
            "app/app.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../lib/lib.csproj" />
              </ItemGroup>
              <Target Name="BuildLibAgain" AfterTargets="ResolveProjectReferences">
                <MSBuild Projects="../lib/lib.csproj" Properties="Unrelated=true" />
              </Target>
            </Project>
            """
        );
        solution.Write("app/App.cs", "namespace App;\n\ninternal static class Program\n{\n    private static void Main() => Lib.Widget.Plain();\n}\n");
        solution.CreateSolution("lib/lib.csproj", "app/app.csproj");

        await ApiTracker.RunAsync(new(solution.Solution), cancellationToken);

        await Assert.That(solution.Read("lib/PublicAPI.Shipped.txt")).IsEqualTo("#nullable enable\nLib.Widget\nstatic Lib.Widget.Plain() -> void\n");
        await Assert.That(solution.Read("lib/PublicAPI.Unshipped.txt")).IsEqualTo("#nullable enable\n");
    }

    private sealed class ScratchSolution : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("api-tracker-tests-");

        public FileInfo Solution => new(Path.Combine(_directory.FullName, "scratch.slnx"));

        public void Write(string path, string content)
        {
            var fullPath = Path.Combine(_directory.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content.ReplaceLineEndings("\n"));
        }

        public string Read(string path) => File.ReadAllText(Path.Combine(_directory.FullName, path));

        public void CreateSolution() => CreateSolution("an/an.csproj", "lib/lib.csproj");

        public void CreateSolution(params string[] projects) =>
            Write("scratch.slnx", $"<Solution>\n{string.Concat(projects.Select(z => $"  <Project Path=\"{z}\" />\n"))}</Solution>\n");

        public void Dispose()
        {
            try
            {
                _directory.Delete(true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
