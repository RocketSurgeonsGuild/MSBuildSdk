using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Xml;
using Cysharp.Diagnostics;
using Microsoft.Build.Construction;
using Microsoft.Build.Logging.StructuredLogger;
using Microsoft.Build.Utilities.ProjectCreation;
using TUnit.Core.Exceptions;
using Task = System.Threading.Tasks.Task;

namespace Rocket.Surgery.Sdk.Tests;

/// <summary>
/// Scaffolds a throwaway consumer project wired to the packed SDKs in the repo's
/// <c>artifacts/</c> directory. Evaluation-level assertions run in-proc via the MSBuild
/// runtime and are snapshotted with Verify; end-to-end behavior (restore/build/run/test/pack)
/// goes through <see cref="Dotnet"/>.
/// </summary>
public sealed class SdkTestProject : IDisposable
{
    private readonly List<ProjectCreator> _projects = [];
    private readonly Dictionary<string, string> _environment = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, string> _packageVersions = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly VerifySettings _settings;

    public string NugetArtifactsDirectory { get; }
    public string Directory { get; }

    public SdkTestProject(string? nugetArtifactsDirectory = null)
    {
        NugetArtifactsDirectory = nugetArtifactsDirectory ?? Config.NugetArtifactsDirectory;

        var id = Guid.NewGuid().ToString("N");
        Directory = Path.Combine(Path.GetTempPath(), "sdk-tests", id);
        System.IO.Directory.CreateDirectory(Directory);

        var repository = PackageRepository.Create(Directory, feeds: [new("https://api.nuget.org/v3/index.json"), new(NugetArtifactsDirectory)]);
        foreach (var package in System.IO.Directory.EnumerateFiles(NugetArtifactsDirectory, "*.nupkg"))
        {
            repository.Package(new(package), out _);
        }

        foreach (var package in repository.Packages)
        {
            _packageVersions[package.Id] = package.Version;
        }
        _settings = new VerifySettings();
        // MSBuild resolves the entry project's own full path via the process's current directory,
        // which macOS reports through the /var,/tmp -> /private/var,/private/tmp symlink. Verify's
        // built-in TempPath scrubber only matches the unresolved Path.GetTempPath() form, so every
        // other (import-chain-derived) path gets normalized to {TempPath} but this one doesn't.
        // Scrub both forms - and the id - in a single pass, since separate ScrubLinesWithReplace
        // registrations each run against the original line rather than chaining.
        var tempPath = Path.GetTempPath();
        _settings.ScrubLinesWithReplace(z => z.Replace("/private" + tempPath, "{TempPath}").Replace(id, "{id}"));
        // Every target framework shares one snapshot; the serializer scrubs TargetFramework itself.
        _settings.IgnoreParametersForVerified();

        var globalJson = GlobalJsonCreator.Create(new DirectoryInfo(Directory));
        foreach (var sdkName in repository.Packages.Where(z => z.Id.StartsWith("Rocket.Surgery.Sdk", StringComparison.OrdinalIgnoreCase)))
        {
            globalJson.MSBuildSdk(sdkName.Id, sdkName.Version);
            _settings.ScrubLinesWithReplace(z => z.Replace(sdkName.Version, "{sdk-version}"));
        }

        globalJson
            .TestRunner("Microsoft.Testing.Platform")
            .SdkVersion(Config.DotnetSdkVersion)
            .SdkRollForward(GlobalJsonSdkRollForward.LatestMajor)
            .Save();
    }

    public SdkTestProject AddProject(string path, ProjectCreator project)
    {
        project.Save(Path.Combine(Directory, path));
        if (project.FullPath.EndsWith(".csproj"))
        {
            _projects.Add(project);
        }
        return this;
    }

    /// <summary>
    /// Sets an environment variable for every <c>dotnet</c> process this project starts. Use this for
    /// inputs the SDK reads before the project body evaluates (CI and GitVersion variables).
    /// </summary>
    public SdkTestProject WithEnvironment(string name, string value)
    {
        _environment[name] = value;
        return this;
    }

    /// <summary>
    /// Evaluates a project with <c>dotnet msbuild -getProperty/-getItem</c> (no build) and returns the
    /// JSON MSBuild reports. Pass <paramref name="buildArguments"/> to set global properties, or to run a target first (<c>-t:</c>).
    /// </summary>
    public async Task<JsonDocument> Evaluate(string projectPath, IEnumerable<string> properties, IEnumerable<string>? items = null, string buildArguments = "")
    {
        // MSBuild only prints JSON when more than one value is requested; a lone -getProperty prints the raw value.
        var arguments = string.Join(' ', properties.Append("MSBuildProjectName").Select(z => $"-getProperty:{z}").Concat(( items ?? [] ).Select(z => $"-getItem:{z}")));
        var psi = CreateHermeticStartInfo($"msbuild \"{Path.Combine(Directory, projectPath)}\" {buildArguments} {arguments}");
        var (exitCode, stdout, stderr) = await ProcessRunner.RunAndCaptureAsync(psi);
        return exitCode != 0
            ? throw new TUnitException($"dotnet msbuild failed for {projectPath}:\n{stdout}\n{stderr}")
            : JsonDocument.Parse(stdout);
    }

    /// <summary>The version of a package from the repo's artifacts feed (e.g. Rocket.Surgery.AssemblyInfo).</summary>
    public string PackageVersion(string packageId) =>
        _packageVersions.TryGetValue(packageId, out var version)
            ? version
            : throw new TUnitException($"{packageId} is not in {NugetArtifactsDirectory}; build the solution first.");

    /// <summary>
    /// Builds a project, then runs it and returns only the program's standard output (building
    /// separately keeps compiler warnings out of it). Pass <paramref name="targetFramework"/> to pick
    /// one framework of a multi-targeted project.
    /// </summary>
    public async Task<string> DotnetRun(string projectPath, string? targetFramework = null)
    {
        var framework = targetFramework is null ? "" : $" --framework {targetFramework}";
        var build = CreateHermeticStartInfo("build" + framework);
        build.WorkingDirectory = Path.Combine(Directory, projectPath);
        await ProcessX.StartAsync(build).ToTask();

        var run = CreateHermeticStartInfo("run --no-build" + framework);
        run.WorkingDirectory = build.WorkingDirectory;
        var lines = await ProcessX.StartAsync(run).ToTask();
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Builds and runs a file-based app (<c>dotnet run app.cs</c>) for real, without saving its
    /// virtual project to disk, and returns only the program's standard output.
    /// </summary>
    public async Task<string> DotnetRunFile(string entryPointRelativePath)
    {
        var build = CreateHermeticStartInfo($"build \"{entryPointRelativePath}\"");
        await ProcessX.StartAsync(build).ToTask();

        var run = CreateHermeticStartInfo($"run --no-build --file \"{entryPointRelativePath}\"");
        var lines = await ProcessX.StartAsync(run).ToTask();
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Builds a project and returns MSBuild's output, for assertions on what the build did.</summary>
    public async Task<string> DotnetBuild(string projectPath, string arguments = "")
    {
        var psi = CreateHermeticStartInfo($"build {arguments}".TrimEnd());
        psi.WorkingDirectory = Path.Combine(Directory, projectPath);
        var (exitCode, stdout, stderr) = await ProcessRunner.RunAndCaptureAsync(psi);
        return exitCode != 0
            ? throw new TUnitException($"dotnet build failed for {projectPath}:\n{stdout}\n{stderr}")
            : stdout;
    }

    public async Task DotnetPack(string projectPath)
    {
        var psi = CreateHermeticStartInfo("pack -bl");
        psi.WorkingDirectory = Path.Combine(Directory, projectPath);
        await ProcessX.StartAsync(psi).ToTask();
    }

    public SdkTestProject AddFile(string path, string content)
    {
        var fullPath = Path.Combine(Directory, path);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
        return this;
    }

    public async Task VerifyProjects()
    {
        var results = new List<ProjectEvaluation>();
        foreach (var project in _projects)
        {
            var relativePath = Path.GetDirectoryName(project.FullPath)!;

            var psi = CreateHermeticStartInfo("build -bl");
            psi.WorkingDirectory = relativePath;
            var (exitCode, stdout, stderr) = await ProcessRunner.RunAndCaptureAsync(psi);
            if (exitCode != 0)
            {
                throw new TUnitException($"dotnet build failed for {relativePath}:\n{stdout}\n{stderr}");
            }

            var binlog = Path.Combine(relativePath, "msbuild.binlog");
            var build = BinaryLog.ReadBuild(binlog);
            BuildAnalyzer.AnalyzeBuild(build);
            var projectEvaluation = build.FindChildrenRecursive<ProjectEvaluation>()[0];
            results.Add(projectEvaluation);
        }

        await Verify(results, settings: _settings);
    }

    public async Task DotnetTest(string projectPath)
    {
        var psi = CreateHermeticStartInfo("test -bl");
        psi.WorkingDirectory = Path.Combine(Directory, projectPath);
        await ProcessX.StartAsync(psi).ToTask();
    }

    /// <summary>
    /// Evaluates a file-based app (<c>dotnet run app.cs</c>) in-proc with the MSBuild runtime.
    /// MSBuild has no notion of <c>#:</c> directives, so the CLI is asked (via its
    /// <c>dotnet run-api</c> IDE contract) for the virtual project it would build, and that XML
    /// is evaluated exactly like a project on disk. Contract:
    /// dotnet/sdk src/Cli/dotnet/Commands/Run/Api/RunApiCommand.cs (release/10.0.3xx).
    /// </summary>
    public async Task<SdkTestProject> AddFileBasedApp(string entryPointRelativePath, string targetFramework, string fileContent, CancellationToken cancellationToken = default)
    {
        AddFile(entryPointRelativePath, fileContent);
        var entryPointPath = Path.Combine(Directory, entryPointRelativePath);
        var (content, projectPath) = await GetVirtualProject(entryPointPath, cancellationToken);
        using var reader = XmlReader.Create(new StringReader(content));
        var root = ProjectRootElement.Create(reader);
        root.Properties.Single(z => z.Name == "TargetFramework").Value = targetFramework;
        var ctro = typeof(ProjectCreator).GetTypeInfo().DeclaredConstructors.Single(z => z.GetParameters().Length == 2);
        var project = (ProjectCreator)ctro.Invoke([root, null]);
        // var project = (ProjectCreator)Activator.CreateInstance(typeof(ProjectCreator), BindingFlags.NonPublic | BindingFlags.CreateInstance, null, [root, null], null)!;
        project.Save(projectPath);
        _projects.Add(project);
        return this;
    }

    /// <summary>Asks <c>dotnet run-api</c> for the virtual project XML of a file-based app.</summary>
    private async Task<(string Content, string ProjectPath)> GetVirtualProject(
        string entryPointPath, CancellationToken cancellationToken)
    {
        var psi = CreateDotnetStartInfo("run-api");
        psi.RedirectStandardInput = true;
        psi.WorkingDirectory = Directory;

        var (process, output, errors) = ProcessX.GetDualAsyncEnumerable(psi);
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["$type"] = "GetProject",
            ["EntryPointFileFullPath"] = entryPointPath,
        }));
        process.StandardInput.Close();

        var responseLine = await output.FirstAsync(cancellationToken);
        using var response = JsonDocument.Parse(responseLine);
        var type = response.RootElement.GetProperty("$type").GetString();
        if (type != "Project")
        {
            throw new TUnitException($"dotnet run-api returned '{type}' for {entryPointPath}:\n{responseLine}");
        }

        // Version is the run-api contract version; a bump means the response shape changed
        // (see RunApiOutput in dotnet/sdk) and this helper needs to be revisited.
        var version = response.RootElement.GetProperty("Version").GetInt32();
        if (version != 1)
        {
            throw new TUnitException($"dotnet run-api contract version changed ({version}); expected 1.");
        }

        var diagnostics = response.RootElement.GetProperty("Diagnostics");
        return diagnostics.GetArrayLength() > 0
            ? throw new TUnitException($"Invalid #: directives in {entryPointPath}:\n{diagnostics}")
            : ((string Content, string ProjectPath))(
            response.RootElement.GetProperty("Content").GetString()!,
            response.RootElement.GetProperty("ProjectPath").GetString()!);
    }

    private ProcessStartInfo CreateDotnetStartInfo(string arguments)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = Directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // Do not let the test host's MSBuild/test environment leak into the scaffolded build.
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment.Remove("MSBuildSDKsPath");
        psi.Environment.Remove("TESTINGPLATFORM_UI_LANGUAGE");
        return psi;
    }

    /// <summary>
    /// Like <see cref="CreateDotnetStartInfo"/>, but only strips CI-detection env vars so the
    /// scaffolded build's evaluated properties (e.g. <c>ContinuousIntegrationBuild</c>) don't
    /// differ between a local run and a CI runner. Deliberately leaves MSBuildSDKsPath/
    /// TESTINGPLATFORM_UI_LANGUAGE untouched: stripping those breaks apphost/SDK resolution for
    /// real (non-evaluation-only) builds on at least one dev machine.
    /// </summary>
    private ProcessStartInfo CreateHermeticStartInfo(string arguments)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = Directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        // Dozens of parallel scaffolded builds time out connecting to the MSBuild server; the CLI then falls
        // back in-process but writes a warning to stderr, which ProcessX reports as a failure.
        psi.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "false";
        // Keep scaffolded builds hermetic: CI env vars would flip ContinuousIntegrationBuild
        // (warnings-as-errors, coverage) and make results differ between local and CI runs.
        psi.Environment.Remove("GITHUB_ACTIONS");
        psi.Environment.Remove("CI");
        psi.Environment.Remove("TF_BUILD");
        psi.Environment.Remove("GITLAB_CI");
        psi.Environment.Remove("APPVEYOR");
        psi.Environment.Remove("TEAMCITY_VERSION");
        foreach (var name in psi.Environment.Keys.Where(z => z.StartsWith("GitVersion_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            psi.Environment.Remove(name);
        }

        foreach (var (name, value) in _environment)
        {
            psi.Environment[name] = value;
        }

        return psi;
    }

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup; temp directory reaping will handle stragglers.
        }
    }
}
