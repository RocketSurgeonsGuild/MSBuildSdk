using System.Text.Json;
using Microsoft.Build.Utilities.ProjectCreation;
using TUnit.Core.Exceptions;

namespace Rocket.Surgery.Sdk.Tests;

public class FeatureTests
{
    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task CentralPackageManagement_Consumer_RestoresAndBuilds(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.AddProject(
            "Directory.Packages.props",
            ProjectCreator.Templates.DirectoryPackagesProps()
            .ItemPackageVersion("Polyfill", "10.11.2")
        ).AddProject(
            "lib/lib.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework)
            .ItemPackageReference("Polyfill")
        ).AddFile("lib/Class1.cs", """
            namespace Scratch;

            /// <summary>A class.</summary>
            public static class Class1;
            """);

        await project.VerifyProjects();
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task TestProjects_GetDumpAndMinimumExpectedTestArguments(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.AddProject("tests/tests.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk.Test", targetFramework: targetFramework)
                .Property("ContinuousIntegrationBuild", "true")
                .ItemPackageReference("TUnit", Config.TUnitVersion));

        await project.VerifyProjects();
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task ContinuousIntegrationBuild_GithubActions(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.AddProject("tests/tests.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk.Test", targetFramework: targetFramework)
                .Property("GITHUB_ACTIONS", "true")
                .ItemPackageReference("TUnit", Config.TUnitVersion));

        await project.VerifyProjects();
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task ContinuousIntegrationBuild_AzureDevOps(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.AddProject("tests/tests.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk.Test", targetFramework: targetFramework)
                .Property("TF_BUILD", "true")
                .ItemPackageReference("TUnit", Config.TUnitVersion));

        await project.VerifyProjects();
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task GitVersion_EnvironmentVariables_SetVersionProperties(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.WithEnvironment("GitVersion_Major", "1")
               .WithEnvironment("GitVersion_SemVer", "1.2.3-beta.4")
               .WithEnvironment("GitVersion_AssemblySemVer", "1.2.3.0")
               .WithEnvironment("GitVersion_InformationalVersion", "1.2.3-beta.4+Branch.main.Sha.abcdef")
               .AddProject("lib/lib.csproj", ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework));

        using var evaluation = await project.Evaluate(
            "lib/lib.csproj",
            ["Version", "PackageVersion", "AssemblyVersion", "FileVersion", "InformationalVersion", "IncludeSourceRevisionInInformationalVersion"],
            ["AssemblyMetadata"]
        );

        var properties = evaluation.RootElement.GetProperty("Properties");
        await Assert.That(properties.GetProperty("Version").GetString()).IsEqualTo("1.2.3-beta.4");
        await Assert.That(properties.GetProperty("PackageVersion").GetString()).IsEqualTo("1.2.3-beta.4");
        await Assert.That(properties.GetProperty("AssemblyVersion").GetString()).IsEqualTo("1.0.0.0");
        await Assert.That(properties.GetProperty("FileVersion").GetString()).IsEqualTo("1.2.3.0");
        await Assert.That(properties.GetProperty("InformationalVersion").GetString()).IsEqualTo("1.2.3-beta.4+Branch.main.Sha.abcdef");
        // The sha is already in GitVersion's InformationalVersion; the .NET SDK must not append it again.
        await Assert.That(properties.GetProperty("IncludeSourceRevisionInInformationalVersion").GetString()).IsEqualTo("false");

        var metadata = evaluation.RootElement.GetProperty("Items").GetProperty("AssemblyMetadata")
                                 .EnumerateArray()
                                 .ToDictionary(z => z.GetProperty("Identity").GetString()!, z => z.GetProperty("Value").GetString());
        await Assert.That(metadata["GitVersion_SemVer"]).IsEqualTo("1.2.3-beta.4");
        await Assert.That(metadata["GitVersion_Major"]).IsEqualTo("1");
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task GitVersion_WithoutVariables_LeavesSdkDefaults(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj", ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework));

        using var evaluation = await project.Evaluate("lib/lib.csproj", ["Version", "IncludeSourceRevisionInInformationalVersion"], ["AssemblyMetadata"]);

        var properties = evaluation.RootElement.GetProperty("Properties");
        await Assert.That(properties.GetProperty("Version").GetString()).IsEqualTo("1.0.0");
        await Assert.That(properties.GetProperty("IncludeSourceRevisionInInformationalVersion").GetString()).IsEqualTo("true");
        var metadata = evaluation.RootElement.TryGetProperty("Items", out var items) && items.TryGetProperty("AssemblyMetadata", out var values)
            ? values.EnumerateArray().Select(z => z.GetProperty("Identity").GetString()).ToArray()
            : [];
        await Assert.That(metadata.Any(z => z!.StartsWith("GitVersion_", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task Pack_ProducesSnupkg(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj", ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework))
               .AddFile("lib/Class1.cs", """
                   namespace Scratch;

                   /// <summary>A class.</summary>
                   public static class Class1;
                   """)
               .AddFile("lib/PublicAPI.Shipped.txt", "")
               .AddFile("lib/PublicAPI.Unshipped.txt", """
                   #nullable enable
                   Scratch.Class1
                   """);

        await project.DotnetPack("lib");

        var output = Path.Combine(project.Directory, "lib", "bin", "Release");
        await Assert.That(Directory.GetFiles(output, "*.snupkg", SearchOption.AllDirectories)).IsNotEmpty();
        await Assert.That(Directory.GetFiles(output, "*.symbols.nupkg", SearchOption.AllDirectories)).IsEmpty();
    }

    [Test]
    public async Task NetStandard20_UsesDependentUponConventionForResources()
    {
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj", ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "netstandard2.0"));

        using var evaluation = await project.Evaluate("lib/lib.csproj", ["EmbeddedResourceUseDependentUponConvention"]);

        await Assert.That(evaluation.RootElement.GetProperty("Properties").GetProperty("EmbeddedResourceUseDependentUponConvention").GetString()).IsEqualTo("true");
    }

    [Test]
    [Arguments("Rocket.Surgery.Sdk", "net10.0", false)]
    [Arguments("Rocket.Surgery.Sdk", "net11.0", false)]
    [Arguments("Rocket.Surgery.Sdk.WindowsDesktop", "net10.0-windows", true)]
    public async Task EmbedUntrackedSources_ComesFromDotnetSdk(string sdk, string targetFramework, bool useWpf)
    {
        // Rocket.Surgery.Sdk no longer sets EmbedUntrackedSources itself; the .NET SDK (8+) defaults it.
        using var project = new SdkTestProject();
        project.AddProject("app/app.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: sdk, targetFramework: targetFramework)
                .Property("UseWPF", useWpf ? "true" : "false")
                .Property("EnableWindowsTargeting", "true"));

        using var evaluation = await project.Evaluate("app/app.csproj", ["EmbedUntrackedSources"]);

        await Assert.That(evaluation.RootElement.GetProperty("Properties").GetProperty("EmbedUntrackedSources").GetString()).IsEqualTo("true");
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task JetBrainsAnnotations_AreInjected_AndCanBeDisabled(string targetFramework)
    {
        using var project = new SdkTestProject();
        project.AddProject("on/on.csproj", ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework))
               .AddProject("off/off.csproj",
                   ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework)
                       .Property("RocketSurgeryJetBrainsAnnotations", "false"));

        using var on = await project.Evaluate("on/on.csproj", [], ["PackageReference", "Using"]);
        using var off = await project.Evaluate("off/off.csproj", [], ["PackageReference", "Using"]);

        await Assert.That(ItemIdentities(on, "PackageReference")).Contains("JetBrains.Annotations.Sources");
        await Assert.That(ItemIdentities(on, "Using")).Contains("JetBrains.Annotations");
        await Assert.That(ItemIdentities(off, "PackageReference")).DoesNotContain("JetBrains.Annotations.Sources");
        await Assert.That(ItemIdentities(off, "Using")).DoesNotContain("JetBrains.Annotations");
    }

    [Test]
    [Arguments("Rocket.Surgery.Sdk", "net11.0", null, null, null, false)]
    [Arguments("Rocket.Surgery.Sdk", "net11.0", "true", null, null, true)]
    [Arguments("Rocket.Surgery.Sdk", "net10.0", "true", null, null, false)]
    [Arguments("Rocket.Surgery.Sdk", "net11.0-browser", "true", null, null, false)]
    [Arguments("Rocket.Surgery.Sdk.BlazorWebAssembly", "net11.0", "true", null, null, false)]
    [Arguments("Rocket.Surgery.Sdk", "net11.0", "true", "RuntimeIdentifier", "browser-wasm", false)]
    [Arguments("Rocket.Surgery.Sdk", "net11.0", "true", "UseRuntimeAsync", "false", false)]
    public async Task RuntimeAsync_IsOptIn_AndOnlyForNet11NonBrowser(
        string sdk, string targetFramework, string? runtimeAsync, string? extraProperty, string? extraValue, bool expected)
    {
        using var project = new SdkTestProject();
        var csproj = ProjectCreator.Templates.SdkCsproj(sdk: sdk, targetFramework: targetFramework);
        if (runtimeAsync is not null)
        {
            csproj.Property("RocketSurgeryRuntimeAsync", runtimeAsync);
        }

        if (extraProperty is not null)
        {
            csproj.Property(extraProperty, extraValue);
        }

        project.AddProject("lib/lib.csproj", csproj);

        using var evaluation = await project.Evaluate("lib/lib.csproj", ["Features"]);

        var features = evaluation.RootElement.GetProperty("Properties").GetProperty("Features").GetString()!.Split(';');
        await Assert.That(features.Contains("runtime-async=on")).IsEqualTo(expected);
    }

    [Test]
    public async Task RuntimeAsync_OptIn_BuildsAndRuns_AcrossTargetFrameworks()
    {
        // A net10.0 build with the flag fails (SYSLIB5007/CA2252), so this proves the gate keeps it off there.
        using var project = new SdkTestProject();
        project.AddProject("app/app.csproj",
                   ProjectCreator.Templates.SdkCsproj(targetFrameworks: TargetFrameworks.All(), sdk: "Rocket.Surgery.Sdk")
                                 .Property("OutputType", "Exe")
                                 .Property("IsSampleProject", "true")
                                 .Property("RocketSurgeryRuntimeAsync", "true"))
               .AddFile("app/Program.cs", """
                   await System.Threading.Tasks.Task.Yield();
                   System.Console.Write("ok");
                   """);

        foreach (var targetFramework in TargetFrameworks.All())
        {
            await Assert.That(await project.DotnetRun("app", targetFramework)).IsEqualTo("ok");
        }
    }

    [Test]
    // Expected files as one ';'-separated string: an empty array isn't allowed in an attribute without ZA0109, nor Array.Empty.
    [Arguments("Rocket.Surgery.Sdk", "", "PublicAPI.Shipped.txt;PublicAPI.Unshipped.txt;InternalAPI.Shipped.txt;InternalAPI.Unshipped.txt")]
    [Arguments("Rocket.Surgery.Sdk", "EnforceExtendedAnalyzerRules", "PublicAPI.Shipped.txt;PublicAPI.Unshipped.txt;InternalAPI.Shipped.txt;InternalAPI.Unshipped.txt;AnalyzerReleases.Shipped.md;AnalyzerReleases.Unshipped.md")]
    [Arguments("Rocket.Surgery.Sdk", "IsSampleProject", "")]
    [Arguments("Rocket.Surgery.Sdk.Test", "", "")]
    [Arguments("Rocket.Surgery.Sdk.Test", "RocketSurgeryPublicApiFiles", "PublicAPI.Shipped.txt;PublicAPI.Unshipped.txt;InternalAPI.Shipped.txt;InternalAPI.Unshipped.txt")]
    public async Task ApiTrackingFiles_AreRegistered_ForProjectsThatReferenceTheAnalyzers(string sdk, string trueProperty, string expected)
    {
        using var project = new SdkTestProject();
        var csproj = ProjectCreator.Templates.SdkCsproj(sdk: sdk, targetFramework: "net10.0");
        if (trueProperty != "") csproj.Property(trueProperty, "true");
        project.AddProject("lib/lib.csproj", csproj);

        using var evaluation = await project.Evaluate("lib/lib.csproj", [], ["AdditionalFiles"]);

        var trackingFiles = ItemIdentities(evaluation, "AdditionalFiles").Where(z => !z.Contains("BannedSymbols", StringComparison.Ordinal)).ToArray();
        await Assert.That(trackingFiles).IsEquivalentTo(expected.Split(';', StringSplitOptions.RemoveEmptyEntries));
    }

    [Test]
    public async Task ApiTrackingFiles_AreNotRegistered_WhenTheAnalyzersAreNotReferenced()
    {
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                .Property("RocketSurgeryPublicApiAnalyzers", "false")
                .Property("RocketSurgeryCodeAnalysisAnalyzers", "false")
                .Property("EnforceExtendedAnalyzerRules", "true"));

        using var evaluation = await project.Evaluate("lib/lib.csproj", [], ["AdditionalFiles", "GlobalAnalyzerConfigFiles"]);

        await Assert.That(ItemIdentities(evaluation, "AdditionalFiles").Where(z => !z.Contains("BannedSymbols", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(ItemIdentities(evaluation, "GlobalAnalyzerConfigFiles").Any(z => z.EndsWith("PublicApi.globalconfig", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task ApiTrackingFiles_KeepTheProjectsOwnFileOfTheSameName()
    {
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                .ItemInclude("AdditionalFiles", "api/PublicAPI.Shipped.txt"));

        using var evaluation = await project.Evaluate("lib/lib.csproj", [], ["AdditionalFiles"]);

        var trackingFiles = ItemIdentities(evaluation, "AdditionalFiles");
        await Assert.That(trackingFiles).Contains("api/PublicAPI.Shipped.txt");
        await Assert.That(trackingFiles).DoesNotContain("PublicAPI.Shipped.txt");
        await Assert.That(trackingFiles).Contains("PublicAPI.Unshipped.txt");
    }

    [Test]
    public async Task ApiTrackingFiles_AreCreated_WhenMissing()
    {
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj",
                   ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                                 .Property("EnforceExtendedAnalyzerRules", "true"))
               .AddFile("lib/Class1.cs", """
                   namespace Scratch;

                   /// <summary>A class.</summary>
                   internal static class Class1;
                   """);

        await project.DotnetBuild("lib");

        var lib = Path.Combine(project.Directory, "lib");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(lib, "PublicAPI.Shipped.txt"))).IsEqualTo("#nullable enable" + Environment.NewLine);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(lib, "InternalAPI.Unshipped.txt"))).IsEqualTo("#nullable enable" + Environment.NewLine);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(lib, "AnalyzerReleases.Unshipped.md"))).StartsWith("; Unshipped analyzer release" + Environment.NewLine);
    }

    [Test]
    public async Task ApiTrackingFiles_AreNotCreated_WhenTheProjectRemovesThem()
    {
        using var project = new SdkTestProject();
        // Like a build of another project's sources that tracks that project's rules instead of its own: the removal comes after
        // the SDK registered its files.
        project.AddProject("lib/lib.csproj",
                   ProjectCreator.Create()
                                 .ImportSdk("Sdk.props", "Rocket.Surgery.Sdk")
                                 .Property("TargetFramework", "net10.0")
                                 .Property("EnforceExtendedAnalyzerRules", "true")
                                 .ImportSdk("Sdk.targets", "Rocket.Surgery.Sdk")
                                 .ItemRemove("AdditionalFiles", "AnalyzerReleases.Shipped.md;AnalyzerReleases.Unshipped.md"))
               .AddFile("lib/Class1.cs", """
                   namespace Scratch;

                   /// <summary>A class.</summary>
                   internal static class Class1;
                   """);

        await project.DotnetBuild("lib");

        var lib = Path.Combine(project.Directory, "lib");
        await Assert.That(File.Exists(Path.Combine(lib, "PublicAPI.Shipped.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(lib, "AnalyzerReleases.Shipped.md"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(lib, "AnalyzerReleases.Unshipped.md"))).IsFalse();
    }

    [Test]
    [Arguments("Rocket.Surgery.Sdk", "", "RS0016;RS0017")]
    [Arguments("Rocket.Surgery.Sdk", "IsSampleProject", "")]
    [Arguments("Rocket.Surgery.Sdk", "RocketSurgerySingleFileApp", "")]
    [Arguments("Rocket.Surgery.Sdk.Test", "", "")]
    [Arguments("Rocket.Surgery.Sdk.Test", "RocketSurgeryPublicApiFiles", "RS0016;RS0017")]
    public async Task PublicApiWarningsAsErrors_AreDropped_ForProjectsWithoutApiTrackingFiles(string sdk, string trueProperty, string expected)
    {
        using var project = new SdkTestProject();
        var csproj = ProjectCreator.Templates.SdkCsproj(sdk: sdk, targetFramework: "net10.0").Property("WarningsAsErrors", "RS0016;CS0168;RS0017");
        if (trueProperty != "") csproj.Property(trueProperty, "true");
        project.AddProject("lib/lib.csproj", csproj);

        // In a CI build, where the public API rules are errors for the projects that keep the files.
        using var evaluation = await project.Evaluate("lib/lib.csproj", ["WarningsAsErrors"], [], "-p:ContinuousIntegrationBuild=true");

        // The .NET SDK appends its own entries (SYSLIB0011); the project's other entries stay.
        var warningsAsErrors = evaluation.RootElement.GetProperty("Properties").GetProperty("WarningsAsErrors").GetString()!.Split(';', StringSplitOptions.RemoveEmptyEntries);
        await Assert.That(warningsAsErrors).Contains("CS0168");
        await Assert.That(warningsAsErrors.Where(z => z.StartsWith("RS", StringComparison.Ordinal))).IsEquivalentTo(expected.Split(';', StringSplitOptions.RemoveEmptyEntries));
    }

    [Test]
    [Arguments("", "", false)]
    // The repository's own entries, as in a Directory.Build.props.
    [Arguments("WarningsAsErrors", "RS0016;RS0017", false)]
    [Arguments("TreatWarningsAsErrors", "true", false)]
    [Arguments("RocketSurgeryPublicApiErrors", "true", true)]
    public async Task ChangedApi_IsAWarningWhileDeveloping_AndAnErrorInCIAndRelease(string property, string value, bool errorWhileDeveloping)
    {
        using var project = new SdkTestProject();
        var csproj = ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0");
        if (property != "") csproj.Property(property, value);
        project.AddProject("lib/lib.csproj", csproj)
               // Class1.Before() was renamed or removed: RS0017 for the entry without a symbol.
               .AddFile("lib/PublicAPI.Shipped.txt", "#nullable enable\nScratch.Class1\nstatic Scratch.Class1.Before() -> void\n")
               .AddFile("lib/Class1.cs", """
                   namespace Scratch;

                   /// <summary>A class.</summary>
                   public static class Class1;
                   """);

        if (errorWhileDeveloping)
        {
            await Assert.That(async () => await project.DotnetBuild("lib")).Throws<TUnitException>().WithMessageContaining("error RS0017");
        }
        else
        {
            await Assert.That(await project.DotnetBuild("lib")).Contains("warning RS0017");
        }

        // --no-incremental: the compiler doesn't run again only because a warning became an error, and CI starts from a clean checkout.
        await Assert.That(async () => await project.DotnetBuild("lib", "--no-incremental -p:ContinuousIntegrationBuild=true")).Throws<TUnitException>().WithMessageContaining("error RS0017");
        await Assert.That(async () => await project.DotnetBuild("lib", "-c Release")).Throws<TUnitException>().WithMessageContaining("error RS0017");
    }

    [Test]
    [Arguments("", false)]
    [Arguments("RocketSurgeryDesignTimeWarningsAsErrors", true)]
    public async Task DesignTimeBuild_PassesNoWarningsAsErrorsToTheCompiler(string trueProperty, bool expected)
    {
        using var project = new SdkTestProject();
        var csproj = ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                                   .Property("TreatWarningsAsErrors", "true")
                                   .Property("WarningsAsErrors", "$(WarningsAsErrors);CS0168");
        if (trueProperty != "") csproj.Property(trueProperty, "true");
        project.AddProject("lib/lib.csproj", csproj);

        // What an editor runs: the compiler's arguments without the compiler.
        using var build = await project.Evaluate("lib/lib.csproj", [], ["CscCommandLineArgs"],
            "-restore -t:Compile -p:DesignTimeBuild=true -p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true");

        var arguments = ItemIdentities(build, "CscCommandLineArgs");
        await Assert.That(arguments).IsNotEmpty();
        await Assert.That(arguments.Any(z => z.StartsWith("/warnaserror+", StringComparison.Ordinal))).IsEqualTo(expected);
    }

    [Test]
    public async Task SampleProjects_Build_WithRepositoryWidePublicApiWarningsAsErrors()
    {
        // A repository that tracks its libraries' API makes RS0016 an error everywhere; the sample's public types must not fail.
        using var project = new SdkTestProject();
        project.AddProject("sample/sample.csproj",
                   ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                                 .Property("IsSampleProject", "true")
                                 .Property("WarningsAsErrors", "RS0016;RS0017"))
               .AddFile("sample/Widget.cs", """
                   namespace Scratch;

                   public sealed class Widget
                   {
                       public string? Name { get; set; }
                   }
                   """);

        await project.DotnetBuild("sample");

        await Assert.That(File.Exists(Path.Combine(project.Directory, "sample", "PublicAPI.Shipped.txt"))).IsFalse();
    }

    [Test]
    public async Task SampleTestProjects_Build_WithoutPublicApiDiagnostics()
    {
        // A sample's tests are both a sample and a test project (a samples Directory.Build.props sets IsSampleProject for every
        // project under it). Both profiles silence the public API analyzer, and together they must still do so in a Release CI
        // build, where any warning fails it.
        using var project = new SdkTestProject();
        project.AddProject("sample/sample.tests.csproj",
                   ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                                 .Property("IsSampleProject", "true")
                                 .Property("IsTestProject", "true"))
               .AddFile("sample/Widget.cs", """
                   namespace Scratch;

                   public sealed class Widget
                   {
                       public string? Name { get; set; }
                   }
                   """);

        var output = await project.DotnetBuild("sample", "-c Release -p:ContinuousIntegrationBuild=true");

        await Assert.That(output).DoesNotContain("RS0016");
        await Assert.That(output).DoesNotContain("RS0037");
        // Roslyn's warning for two global configs at one global_level setting the same key (which it then unsets).
        await Assert.That(output).DoesNotContain("MultipleGlobalAnalyzerKeys");
    }

    [Test]
    [Arguments("IsSampleProject")]
    [Arguments("IsTestProject")]
    [Arguments("RocketSurgerySingleFileApp")]
    public async Task AnalyzerReleaseFiles_AreNotRegisteredOrCreated_ForSampleTestAndFileBasedAnalyzers(string trueProperty)
    {
        // An analyzer or generator that is a sample (or a test project, or a file-based app) ships no rules to track.
        using var project = new SdkTestProject();
        project.AddProject("gen/gen.csproj",
                   ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "netstandard2.0")
                                 .Property("IsRoslynComponent", "true")
                                 .Property("EnforceExtendedAnalyzerRules", "true")
                                 .Property(trueProperty, "true"))
               .AddFile("gen/Class1.cs", """
                   namespace Scratch;

                   internal static class Class1;
                   """);

        using var evaluation = await project.Evaluate("gen/gen.csproj", ["RocketSurgeryAnalyzerReleaseFiles"], ["AdditionalFiles"]);
        await Assert.That(evaluation.RootElement.GetProperty("Properties").GetProperty("RocketSurgeryAnalyzerReleaseFiles").GetString()).IsEqualTo("false");
        await Assert.That(ItemIdentities(evaluation, "AdditionalFiles").Where(z => z.StartsWith("AnalyzerReleases.", StringComparison.Ordinal))).IsEmpty();

        await project.DotnetBuild("gen");

        var gen = Path.Combine(project.Directory, "gen");
        await Assert.That(File.Exists(Path.Combine(gen, "AnalyzerReleases.Shipped.md"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(gen, "AnalyzerReleases.Unshipped.md"))).IsFalse();
    }

    [Test]
    public async Task AnalyzerReleaseFiles_CanBeTurnedOn_ForASampleAnalyzer()
    {
        using var project = new SdkTestProject();
        project.AddProject("gen/gen.csproj",
            ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "netstandard2.0")
                          .Property("IsRoslynComponent", "true")
                          .Property("IsSampleProject", "true")
                          .Property("RocketSurgeryAnalyzerReleaseFiles", "true"));

        using var evaluation = await project.Evaluate("gen/gen.csproj", [], ["AdditionalFiles"]);

        await Assert.That(ItemIdentities(evaluation, "AdditionalFiles")).Contains("AnalyzerReleases.Shipped.md");
        await Assert.That(ItemIdentities(evaluation, "AdditionalFiles")).Contains("AnalyzerReleases.Unshipped.md");
    }

    [Test]
    public async Task ApiTracking_LeavesOutTheInjectedJetBrainsAnnotations()
    {
        // No types of its own: with every undeclared public/internal symbol an error, only the injected JetBrains.Annotations
        // (and their Microsoft.CodeAnalysis.EmbeddedAttribute) could fail the build.
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj",
                   ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                                 .ItemInclude("GlobalAnalyzerConfigFiles", "api.globalconfig"))
               .AddFile("lib/api.globalconfig", """
                   is_global = true
                   dotnet_diagnostic.RS0016.severity = error
                   dotnet_diagnostic.RS0051.severity = error
                   """);

        await project.DotnetBuild("lib");

        await Assert.That(await File.ReadAllTextAsync(Path.Combine(project.Directory, "lib", "InternalAPI.Shipped.txt"))).IsEqualTo("#nullable enable" + Environment.NewLine);
    }

    [Test]
    public async Task ApiTracking_LeavesOutEmbeddedTypes()
    {
        // Every undeclared public/internal symbol is an error. Polyfill is [Embedded], with members and a nested type: none of it is
        // reported. Kept isn't, so the build fails for it alone.
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj",
                   ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0")
                                 .ItemInclude("GlobalAnalyzerConfigFiles", "api.globalconfig"))
               .AddFile("lib/api.globalconfig", """
                   is_global = true
                   dotnet_diagnostic.RS0016.severity = error
                   dotnet_diagnostic.RS0051.severity = error
                   """)
               .AddFile("lib/Types.cs", """
                   namespace Lib;

                   [global::Microsoft.CodeAnalysis.Embedded]
                   internal static class Polyfill
                   {
                       internal static int Value => 1;
                       public static void Run() { }
                       internal sealed class Nested { public int Count { get; set; } }
                   }

                   internal sealed class Kept { }
                   """);

        var failure = await Assert.ThrowsAsync<TUnitException>(() => project.DotnetBuild("lib"));

        await Assert.That(failure!.Message).Contains("'Lib.Kept'");
        await Assert.That(failure.Message).DoesNotContain("Polyfill");
    }

    [Test]
    public async Task PublicApiAnalyzer_SkipsTestAssemblyInternalsVisibleTo()
    {
        using var project = new SdkTestProject();
        project.AddProject("lib/lib.csproj", ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "net10.0"));

        using var evaluation = await project.Evaluate("lib/lib.csproj", [], ["GlobalAnalyzerConfigFiles"]);

        var config = ItemIdentities(evaluation, "GlobalAnalyzerConfigFiles").Single(z => z.EndsWith("PublicApi.globalconfig", StringComparison.Ordinal));
        await Assert.That(await File.ReadAllTextAsync(config)).Contains("dotnet_public_api_analyzer.internal_api_skip_ivt = *.Tests");
    }

    private static string[] ItemIdentities(JsonDocument evaluation, string itemType) =>
        evaluation.RootElement.TryGetProperty("Items", out var items) && items.TryGetProperty(itemType, out var values)
            ? [.. values.EnumerateArray().Select(z => z.GetProperty("Identity").GetString()!)]
            : [];
}
