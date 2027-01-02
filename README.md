# Rocket.Surgery.Sdk

MSBuild project SDKs that apply the Rocket Surgeons Guild build conventions from one versioned package family:
compiler defaults, analyzers, shared editorconfig profiles, NuGet audit, Source Link, GitVersion and
Microsoft.Testing.Platform test wiring. Swap `Microsoft.NET.Sdk` for `Rocket.Surgery.Sdk` and a project gets all of it,
with every default overridable from the project.

The repository also ships [Rocket.Surgery.AssemblyInfo](#assemblyinfo), a source generator that exposes build-time
information (assembly attributes, git details, constants, embedded resources and `.resx` strings) as a generated
`AssemblyInfo` class.

[![github-release-badge]][github-release]
[![github-license-badge]][github-license]
[![github-build-badge]][github-build]

## Packages

| Package                                                                            | NuGet                                                                                             | Chains to                             | Use for                                    |
| ---------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- | ------------------------------------- | ------------------------------------------ |
| [Rocket.Surgery.Sdk][nuget-Rocket.Surgery.Sdk]                                     | [![nuget-Rocket.Surgery.Sdk-badge]][nuget-Rocket.Surgery.Sdk]                                     | `Microsoft.NET.Sdk`                   | Libraries, console apps, file-based apps   |
| [Rocket.Surgery.Sdk.Web][nuget-Rocket.Surgery.Sdk.Web]                             | [![nuget-Rocket.Surgery.Sdk.Web-badge]][nuget-Rocket.Surgery.Sdk.Web]                             | `Microsoft.NET.Sdk.Web`               | ASP.NET Core                               |
| [Rocket.Surgery.Sdk.Razor][nuget-Rocket.Surgery.Sdk.Razor]                         | [![nuget-Rocket.Surgery.Sdk.Razor-badge]][nuget-Rocket.Surgery.Sdk.Razor]                         | `Microsoft.NET.Sdk.Razor`             | Razor class libraries                      |
| [Rocket.Surgery.Sdk.BlazorWebAssembly][nuget-Rocket.Surgery.Sdk.BlazorWebAssembly] | [![nuget-Rocket.Surgery.Sdk.BlazorWebAssembly-badge]][nuget-Rocket.Surgery.Sdk.BlazorWebAssembly] | `Microsoft.NET.Sdk.BlazorWebAssembly` | Blazor WebAssembly                         |
| [Rocket.Surgery.Sdk.Test][nuget-Rocket.Surgery.Sdk.Test]                           | [![nuget-Rocket.Surgery.Sdk.Test-badge]][nuget-Rocket.Surgery.Sdk.Test]                           | `Microsoft.NET.Sdk`                   | Test projects (Microsoft.Testing.Platform) |
| [Rocket.Surgery.Sdk.WindowsDesktop][nuget-Rocket.Surgery.Sdk.WindowsDesktop]       | [![nuget-Rocket.Surgery.Sdk.WindowsDesktop-badge]][nuget-Rocket.Surgery.Sdk.WindowsDesktop]       | `Microsoft.NET.Sdk.WindowsDesktop`    | WPF and Windows Forms                      |
| [Rocket.Surgery.Sdk.Script][nuget-Rocket.Surgery.Sdk.Script]                       | [![nuget-Rocket.Surgery.Sdk.Script-badge]][nuget-Rocket.Surgery.Sdk.Script]                       | `Microsoft.NET.Sdk`                   | File-based C# apps (`#:sdk` shorthand)     |

| Package                                                          | NuGet                                                                           | What it does                                                                                  |
| ---------------------------------------------------------------- | ------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------- |
| [Rocket.Surgery.AssemblyInfo][nuget-Rocket.Surgery.AssemblyInfo] | [![nuget-Rocket.Surgery.AssemblyInfo-badge]][nuget-Rocket.Surgery.AssemblyInfo] | Source generator for a build-time `AssemblyInfo` class (formerly `Rocket.Surgery.MyAssembly`) |

## Requirements

.NET SDK 10 or later.

## Usage

Pin the version once in `global.json`:

```json
{
    "msbuild-sdks": {
        "Rocket.Surgery.Sdk": "2026.11.2",
        "Rocket.Surgery.Sdk.Test": "2026.11.2"
    }
}
```

```xml
<Project Sdk="Rocket.Surgery.Sdk">
    <PropertyGroup>
        <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    </PropertyGroup>
</Project>
```

Or inline: `<Project Sdk="Rocket.Surgery.Sdk/2026.11.2">`.

### File-based C# apps (.NET 10+)

```csharp
#:sdk Rocket.Surgery.Sdk@2026.11.2

Console.WriteLine("Hello");
```

File-based apps are detected automatically and get a relaxed analyzer profile.

## What you get

- `LangVersion=preview`, `Features=strict`, `Nullable=enable`, `ImplicitUsings=enable`, `ProduceReferenceAssembly=true` (unless it's a single-file app)
- No default `TargetFramework`: a csproj sets `TargetFramework` or `TargetFrameworks` itself, as with Microsoft.NET.Sdk
- `AnalysisMode=AllEnabledByDefault`, `AnalysisLevel=latest`, `EnableNETAnalyzers=true`
- `GenerateDocumentationFile=true` for regular projects (off for test/sample/single-file-app projects)
- Roslynator, BannedApiAnalyzers, PublicApiAnalyzers, Microsoft.CodeAnalysis.Analyzers, ZeroAlloc.Analyzers and JetBrains.ExternalAnnotations injected (versions pinned by the SDK and individually overridable, see [Injected package versions](#injected-package-versions) below)
- Shared editorconfig profiles (common, coding style, JetBrains, Roslynator, tests, samples, file-based apps, per-SDK-variant) applied as global analyzer configs; your own `.editorconfig` always wins
- `NuGetAudit=true` (mode `all`, level `moderate`)
- Source link / deterministic CI builds auto-detected via `ContinuousIntegrationBuild` (GitHub Actions, Azure DevOps, GitLab CI env vars); build-provenance `AssemblyMetadata` (commit SHA, run/job/pipeline IDs, etc.) is embedded automatically on those providers
- `TreatWarningsAsErrors=true` in CI and Release builds only, and the public API rules (`RS0016`, `RS0017`) are errors only there; see [Warnings as errors](#warnings-as-errors)
- A `BannedSymbols.txt` (and, if not disabled, `BannedSymbols.NewtonsoftJson.txt`) is wired up automatically
- SBOM generation on pack, but only for packable projects in CI (`Microsoft.Sbom.Targets`, opt out with `GenerateSBOM=false`)
- Package validation: set `PackageValidationBaselineVersion` to your last released version to turn on `EnablePackageValidation`
- `RollForward=LatestMajor` for non-test executables; assemblies carry a `RocketSurgery.Sdk.Name` metadata attribute (when `GenerateAssemblyInfo=true`)
- Source-linked, portable-PDB, symbol-package defaults (`IncludeSymbols`, `SymbolPackageFormat=snupkg`, `DebugType=portable`; `EmbedUntrackedSources` comes from the .NET SDK itself)
- `EmbeddedResourceUseDependentUponConvention=true` for every target framework (the .NET SDK only does this for netcoreapp3.0+/netstandard2.1+), so resx manifest names stay stable on netstandard2.0 and .NET Framework
- GitVersion integration: when `GitVersion_*` environment variables are present (e.g. `dotnet-gitversion /output buildserver`), they set `Version`, `PackageVersion`, `AssemblyVersion` (major only), `FileVersion` and `InformationalVersion`, and are stamped onto the assembly as `AssemblyMetadata`
- `JetBrains.Annotations.Sources` injected (internal source, never exported) with a global `using JetBrains.Annotations;`, and kept out of the PublicAPI/InternalAPI tracking files: the annotations are `[Microsoft.CodeAnalysis.Embedded]` types (see API tracking)
- Publish/copy defaults: `PublishRepositoryUrl`, `PublishDocumentationFile`, `PublishReferencesDocumentationFiles`, `PublishReferencesSymbols`, `CopyDebugSymbolFilesFromPackages`, `CopyDocumentationFilesFromPackages` all default `true`
- Applied editorconfigs/BannedSymbols are embedded into `-bl` binary logs for diagnosability
- Opt-in [runtime async](#runtime-async) for net11.0+ builds (`RocketSurgeryRuntimeAsync=true`)
- Opt-in [dependency floors](#dependency-floors-srccommondependencyfloortargets) for packed packages (`RocketSurgeryDependencyFloor=true`)

### Test projects

Use `Rocket.Surgery.Sdk` (or `Rocket.Surgery.Sdk.Test`, which also sets `IsTestProject=true`,
`UseMicrosoftTestingPlatformRunner=true` and `OutputType=Exe` up front), then just reference your framework. Detection
is automatic, based on your `PackageReference`s:

- `TUnit` → `Rocket.Surgery.Extensions.Testing.TUnit`
- `TUnit.AspNetCore` → `Rocket.Surgery.Extensions.Testing.TUnit.AspNetCore`
- `TUnit.Aspire` → `Rocket.Surgery.Extensions.Testing.TUnit.Aspire`

Every test project also gets `Microsoft.Testing.Extensions.CrashDump`, `HangDump`, `TrxReport`,
`HotReload`, `AzureDevOpsReport` and `GitHubActionsReport` on by default, plus `CodeCoverage`, with the matching command-line options wired through `dotnet test` automatically: crash/hang
dumps (mini, 1-hour hang timeout), TRX reports, `--report-azdo` (Azure Pipelines) and `--report-gh`
(GitHub Actions), both harmless no-ops outside their respective CI, and (once
`RsgSdk_Testing_Extensions` is on) `--minimum-expected-tests 1` so a run that discovers zero tests
fails; set `RsgSdk_Testing_MinimumExpectedTests=0` to disable it. Coverage (cobertura, via the SDK's
default `coverage.runsettings`, overridable with `RunSettingsFilePath`) is collected by default;
set `RsgSdk_Testing_CodeCoverage=false` to disable it. `HotReload` activates via `TESTINGPLATFORM_HOTRELOAD_ENABLED=1` (set automatically by
`dotnet watch`), not a command-line flag, so there's nothing to wire for it beyond the package
reference. Analyzers are skipped when compiling for `dotnet test`
(opt in with `RocketSurgeryOptimizeTestBuild=true`). `Microsoft.Testing.Extensions.Retry`
is opt-in too: set `RsgSdk_Testing_Retry=true` and `RsgSdk_Testing_RetryCount` to the
number of retries.

## Properties

All defaults are guarded (`Condition="'$(Property)' == ''"`), so anything set in your project,
`Directory.Build.props`, or the command line always wins.

### Analyzers (`src/common/Analyzers.props`)

| Property                                    | Default | Purpose                                                                                                                    |
| ------------------------------------------- | ------- | -------------------------------------------------------------------------------------------------------------------------- |
| `RocketSurgeryAnalyzers`                    | `true`  | Master switch for every analyzer package below                                                                             |
| `RocketSurgeryPublicApiAnalyzers`           | `true`  | Inject `Microsoft.CodeAnalysis.PublicApiAnalyzers`                                                                         |
| `RocketSurgeryBannedApiAnalyzers`           | `true`  | Inject `Microsoft.CodeAnalysis.BannedApiAnalyzers` + wire up `BannedSymbols.txt`                                           |
| `RocketSurgeryBannedNewtonsoftJson`         | `true`  | Also wire up `BannedSymbols.NewtonsoftJson.txt` (requires `RocketSurgeryBannedApiAnalyzers`)                               |
| `RocketSurgeryCodeAnalysisAnalyzers`        | `true`  | Inject `Microsoft.CodeAnalysis.Analyzers`                                                                                  |
| `RocketSurgeryRoslynatorAnalyzers`          | `true`  | Inject `Roslynator.Analyzers` + `Roslynator.Formatting.Analyzers`                                                          |
| `RocketSurgeryEditorConfig`                 | `true`  | Master switch for the shipped global editorconfig profiles                                                                 |
| `RocketSurgeryEditorConfigJetBrains`        | `true`  | Include `JetBrains.editorconfig`                                                                                           |
| `RocketSurgeryEditorConfigRoslynator`       | `true`  | Include `Roslynator.editorconfig`                                                                                          |
| `RocketSurgeryJetBrainsAnnotations`         | `true`  | Inject `JetBrains.Annotations.Sources` + `using JetBrains.Annotations;` (C# only; independent of `RocketSurgeryAnalyzers`) |
| `RocketSurgeryJetBrainsExternalAnnotations` | `true`  | Inject `JetBrains.ExternalAnnotations` (independent of `RocketSurgeryAnalyzers`)                                           |
| `RocketSurgeryZeroAllocAnalyzers`           | `true`  | Inject `ZeroAlloc.Analyzers`                                                                                               |

Editorconfig profiles are also applied automatically per project shape: `Tests.editorconfig` when
`IsTestProject=true`, `Samples.editorconfig` when `IsSampleProject=true`,
`SingleFileApp.editorconfig` when `RocketSurgerySingleFileApp=true`, and (if one exists)
`editorconfig/$(RocketSurgerySdkName).editorconfig` per SDK variant. None of these have their own
opt-out property beyond `RocketSurgeryEditorConfig`. A project can get more than one (a sample's test project gets both
`Samples.editorconfig` and `Tests.editorconfig`); each has its own `global_level`, so they combine. The test, sample and single-file profiles silence the public API
analyzer (RS0016, RS0017 and friends) and the request for analyzer release tracking (RS2008), since those projects keep no
API tracking files, and `RS0016`/`RS0017` are dropped
from their `WarningsAsErrors` too, so a repository-wide entry can't turn them back on (unless
`RocketSurgeryPublicApiFiles=true`).

### API tracking files (`src/common/ApiTracking.targets`)

Projects that reference the analyzer reading them — directly, through a `GlobalPackageReference`, or through the SDK's own injection —
get its tracking files as `AdditionalFiles`, created before compile when missing (the compiler fails with CS2001 on a missing one). A
project that already lists a file of the same name, in another folder or a per-`TargetFramework` layout, keeps its own.

| Property                            | Default                                                                                                                                   | Purpose                                                                                                                         |
| ----------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------- |
| `RocketSurgeryPublicApiFiles`       | `true`, except test and sample projects and file-based apps                                                                               | `PublicAPI.Shipped.txt`, `PublicAPI.Unshipped.txt`, `InternalAPI.Shipped.txt`, `InternalAPI.Unshipped.txt` (PublicApiAnalyzers) |
| `RocketSurgeryAnalyzerReleaseFiles` | `true` for analyzer projects (`EnforceExtendedAnalyzerRules` or `IsRoslynComponent`), except test and sample projects and file-based apps | `AnalyzerReleases.Shipped.md`, `AnalyzerReleases.Unshipped.md` (Microsoft.CodeAnalysis.Analyzers release tracking)              |

With PublicApiAnalyzers referenced, `dotnet_public_api_analyzer.internal_api_skip_ivt = *.Tests` is applied too (a low-level global
config, so your own settings win): an `InternalsVisibleTo` to a test assembly alone doesn't turn internal API tracking on.

Types marked `[Microsoft.CodeAnalysis.Embedded]` (the JetBrains annotations, a generator's attributes, polyfills) are private copies
compiled into each assembly, not part of its API. With PublicApiAnalyzers referenced, a suppressor
(`common/analyzers/Rocket.Surgery.ApiTracking.Analyzers.dll`) drops RS0016 and RS0051 for them, their members and nested types, and
for the attribute itself, so they stay out of the tracking files. Set `RocketSurgeryApiTrackingSkipEmbeddedTypes=false` to track them.

#### Keeping them up to date: `api-tracking` and hk

`Rocket.Surgery.ApiTracking.Tool` (`api-tracking`) fills and ships the files: it builds the solution with the analyzers' reports turned
on and writes what they report.

- `PublicAPI.*.txt` / `InternalAPI.*.txt`: the shipped file lists exactly the current API (new symbols added, removed ones dropped) and
  the unshipped file is left empty.
- `AnalyzerReleases.*.md`: new and changed rules ship under `## Release <version>`, the GitVersion `MajorMinorPatch`, which is rebuilt on
  every run until that version is tagged; after that new rules stay in the unshipped file. Hand-written notes and removed rules are kept.
- `--verify-no-changes` changes nothing and exits with 1 when a file is out of date.

[`hk/ApiTracking.pkl`](hk/ApiTracking.pkl) is an hk step for it that works with any hk version. Like hk's own modules, it ships as a
Pkl package attached to each release (`msbuildsdk@<version>` and its zip, built from [`hk/PklProject`](hk/PklProject)):

```pkl
import "package://github.com/RocketSurgeonsGuild/MSBuildSdk/releases/download/v<version>/msbuildsdk@<version>#/ApiTracking.pkl"

steps {
  ["api-tracking"] = ApiTracking.step(new Step {})
  // or: ApiTracking.stepFor(new Step {}, "api-tracking", "My.slnx", List("-c", "Release"))
}
```

Install the tool, and GitVersion when the solution has analyzer projects, with mise:

```toml
[tools]
"dotnet:Rocket.Surgery.ApiTracking.Tool" = "<version>"
"dotnet:gitversion.tool" = "6.6.0"
```

### Compiler & analysis defaults (`src/common/Common.props`)

| Property                                              | Default               | Condition                                                                                                                              |
| ----------------------------------------------------- | --------------------- | -------------------------------------------------------------------------------------------------------------------------------------- |
| `LangVersion`                                         | `preview`             |                                                                                                                                        |
| `Features`                                            | `strict`              |                                                                                                                                        |
| `Nullable`                                            | `enable`              |                                                                                                                                        |
| `ImplicitUsings`                                      | `enable`              |                                                                                                                                        |
| `ProduceReferenceAssembly`                            | `true`                | not a single-file app                                                                                                                  |
| `AnalysisMode`                                        | `AllEnabledByDefault` |                                                                                                                                        |
| `AnalysisLevel`                                       | `latest`              |                                                                                                                                        |
| `EnableNETAnalyzers`                                  | `true`                |                                                                                                                                        |
| `GenerateDocumentationFile`                           | `true`                | not a test, sample, or single-file-app project (flipped back to `false` for test/sample projects if it was this SDK that defaulted it) |
| `NuGetAudit`                                          | `true`                |                                                                                                                                        |
| `NuGetAuditMode`                                      | `all`                 |                                                                                                                                        |
| `NuGetAuditLevel`                                     | `moderate`            |                                                                                                                                        |
| `RocketSurgeryDefaultWarningsAsErrors`                | `true`                | appends `RS0017` to `WarningsAsErrors`, in CI and Release builds (see [Warnings as errors](#warnings-as-errors))                        |
| `RocketSurgeryWarningsAsErrors`                       | `true`                | gates whether `TreatWarningsAsErrors` gets defaulted at all                                                                            |
| `TreatWarningsAsErrors`                               | `true`                | only when `RocketSurgeryWarningsAsErrors=true` **and** (`ContinuousIntegrationBuild=true` **or** `Configuration=Release`)              |
| `RocketSurgerySourceLink`                             | `true`                | gates the Source Link section below                                                                                                    |
| `RocketSurgerySingleFileApp`                          | `true`                | only when `FileBasedProgram=true` (file-based `dotnet run app.cs` apps)                                                                |
| `IsTestProject` / `UseMicrosoftTestingPlatformRunner` | `true`                | only for `Rocket.Surgery.Sdk.Test`                                                                                                     |
| `OutputType`                                          | `Exe`                 | only for `Rocket.Surgery.Sdk.Test`, so restore fetches the apphost pack for older target frameworks                                    |
| `PublishRepositoryUrl`                                | `true`                |                                                                                                                                        |
| `PublishDocumentationFile`                            | `true`                |                                                                                                                                        |
| `PublishReferencesDocumentationFiles`                 | `true`                |                                                                                                                                        |
| `PublishReferencesSymbols`                            | `true`                |                                                                                                                                        |
| `CopyDebugSymbolFilesFromPackages`                    | `true`                |                                                                                                                                        |
| `CopyDocumentationFilesFromPackages`                  | `true`                |                                                                                                                                        |

`IsSampleProject` (default `false`, never set by the SDK, you opt in) relaxes packing,
documentation, and public-API tracking (`RS0016`/`RS0017`); see `src/common/Common.targets`.

### Build/publish behavior (`src/common/Common.targets`)

| Property                  | Default                    | Condition                                                                         |
| ------------------------- | -------------------------- | --------------------------------------------------------------------------------- |
| `RollForward`             | `LatestMajor`              | `OutputType=Exe` and not a test project                                           |
| `GenerateSBOM`            | `true`                     | CI build **and** `IsPackable=true` (opt out with `GenerateSBOM=false`)            |
| `EnablePackageValidation` | `true`                     | only once `PackageValidationBaselineVersion` is set to your last released version |
| `IsPackable`              | `false`                    | test projects and sample projects                                                 |
| `Features`                | appends `runtime-async=on` | only when `RocketSurgeryRuntimeAsync=true`, see [Runtime async](#runtime-async)   |

Assemblies get a `RocketSurgery.Sdk.Name` metadata attribute whenever `RocketSurgerySdkName` is set
(one fixed value per SDK package, e.g. `Rocket.Surgery.Sdk.Web`) and `GenerateAssemblyInfo=true`.

### Warnings as errors

Changing a public API makes its entry in `PublicAPI.*.txt` wrong until the files are updated, so the public API rules don't
stop you while you develop:

| Build                         | `RS0016`, `RS0017`, `RS0051`, `RS0052`                            | Other warnings                                            |
| ----------------------------- | ----------------------------------------------------------------- | --------------------------------------------------------- |
| CI or `Configuration=Release` | errors, as `WarningsAsErrors`/`TreatWarningsAsErrors` say         | errors, as `WarningsAsErrors`/`TreatWarningsAsErrors` say |
| Any other local build         | warnings, whatever `WarningsAsErrors`/`TreatWarningsAsErrors` say | as `WarningsAsErrors`/`TreatWarningsAsErrors` say         |
| Design-time build (an editor) | warnings                                                          | warnings                                                  |

| Property                                  | Default                                     | Purpose                                                                              |
| ----------------------------------------- | ------------------------------------------- | ------------------------------------------------------------------------------------ |
| `RocketSurgeryPublicApiErrors`            | `true` in CI and Release, `false` elsewhere | set to `true` to let the public API rules be errors in every build, `false` for none |
| `RocketSurgeryDesignTimeWarningsAsErrors` | _(unset/off)_                               | set to `true` to keep warnings as errors in design-time builds                       |

### Runtime async

.NET 11 can run `async` methods on the runtime itself instead of compiler-generated state machines.
It is off by default; set `RocketSurgeryRuntimeAsync=true` (in the project, `Directory.Build.props`,
or on the command line) to turn on `<Features>runtime-async=on</Features>` for:

- target frameworks compatible with `net11.0`. The flag breaks net10.0 builds (SYSLIB5007, CA2252),
  so a `net10.0;net11.0` project only gets it on its net11.0 build;
- non-browser targets only. `net11.0-browser` targets and anything built for the `browser-wasm`
  runtime identifier (Blazor WebAssembly included) never get it: Mono WebAssembly can't run
  runtime-async IL and fails with `InvalidProgramException`.

| Property                    | Default       | Purpose                                                                        |
| --------------------------- | ------------- | ------------------------------------------------------------------------------ |
| `RocketSurgeryRuntimeAsync` | _(unset/off)_ | opt-in: append `runtime-async=on` to `Features` for eligible target frameworks |
| `UseRuntimeAsync`           | _(unset)_     | set to `false` to opt a single project back out once the switch is on          |

### Dependency floors (`src/common/DependencyFloor.targets`)

A library is restored, built and tested against the latest patch of its dependencies, and by default
that patch is also the minimum its package asks for. An application pinned to an earlier patch then
fails to restore with NU1605 (a package downgrade).

Set `RocketSurgeryDependencyFloor=true` and, after `Pack`, the dependencies in the package's nuspec
(and the `.snupkg`'s) are rewritten to ask for the first release of the major version instead:
`11.0.1` becomes `11.0.0`. From 1.0 on only the minimum changes and no upper bound is added. A package
that is still `0.x` drops to the first release of its minor version and is capped below the next
one, which before 1.0 is the breaking one: `0.7.3` becomes `[0.7.0, 0.8.0)`. The project still restores
the version `Directory.Packages.props` gives it.

- It applies to the packages listed in `RocketSurgeryDependencyFloorPackage`. The default list is every
  `Microsoft.Bcl.*`, `Microsoft.Extensions.*` and `System.*` package that ships from
  [dotnet/runtime](https://github.com/dotnet/runtime/tree/main/src/libraries) (100 packages, in
  `src/common/DependencyFloor.targets`).
- The floor is raised where the rest of the restore graph needs more, so the package never asks for
  less than its own dependencies do. If another dependency needs `10.0.6` of a listed package, `10.0.6`
  is the floor for that package and for the listed packages it depends on.
- A `PackageReference` can opt in or out itself with `PackDependencyFloor` metadata, which wins over
  the list.
- A dependency written as a range or a prerelease is left as it was packed.

| Property / item                       | Default       | Purpose                                                                         |
| ------------------------------------- | ------------- | ------------------------------------------------------------------------------- |
| `RocketSurgeryDependencyFloor`        | _(unset/off)_ | opt-in: lower the listed dependencies of packed packages to their first release |
| `RocketSurgeryDependencyFloorPackage` | see above     | item: the package ids to lower; `Include` or `Remove` to change them            |

```xml
<ItemGroup>
  <!-- Not in the list: lower it anyway. -->
  <PackageReference Include="Serilog" PackDependencyFloor="true" />
  <!-- In the list: keep the version it was packed with. -->
  <PackageReference Include="System.Text.Json" PackDependencyFloor="false" />
</ItemGroup>
```

Pack runs once for all target frameworks of a multi-targeted project, so the metadata is not seen on
a `PackageReference` that only exists for one of them; use the item for those.

Add a package only if the first release of each of its major versions (minor, while `0.x`) is one an
application could be pinned to. In a `Directory.Build.targets`:

```xml
<ItemGroup>
  <RocketSurgeryDependencyFloorPackage Include="Serilog" />
  <RocketSurgeryDependencyFloorPackage Remove="System.Text.Json" />
</ItemGroup>
```

### Source Link (`src/common/SourceLink.props`, only when `RocketSurgerySourceLink=true`)

| Property              | Default    |
| --------------------- | ---------- |
| `IncludeSymbols`      | `true`     |
| `SymbolPackageFormat` | `snupkg`   |
| `DebugType`           | `portable` |

`EmbeddedResourceUseDependentUponConvention` defaults to `true` regardless of `RocketSurgerySourceLink`.
`EmbedUntrackedSources` is not set by this SDK; the .NET SDK already defaults it to `true`.

### GitVersion (`src/common/GitVersion.props` / `GitVersion.targets`)

Only active when the matching `GitVersion_*` variable is present, and never overrides a value you set.
Opt out entirely with `RocketSurgeryGitVersion=false`.

| Property                                      | Source                                                                              |
| --------------------------------------------- | ----------------------------------------------------------------------------------- |
| `Version`, `PackageVersion`                   | `GitVersion_SemVer`                                                                 |
| `AssemblyVersion`                             | `GitVersion_Major` → `<major>.0.0.0`                                                |
| `FileVersion`                                 | `GitVersion_AssemblySemVer`                                                         |
| `InformationalVersion`                        | `GitVersion_InformationalVersion`                                                   |
| `IncludeSourceRevisionInInformationalVersion` | `false` when `GitVersion_InformationalVersion` is set (it already contains the sha) |

Every `GitVersion_*` variable is also added as `AssemblyMetadata` when `GitVersion_SemVer` is present.

### Testing (`src/common/Testing.props` / `Testing.targets`, only imported for test projects)

| Property                              | Default                                           | Condition                                                                                                                                 |
| ------------------------------------- | ------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- |
| `RsgSdk_Testing_Extensions`           | `true`                                            | master switch for everything below                                                                                                        |
| `RsgSdk_Testing_CodeCoverage`         | `true`                                            | -                                                                                                                                         |
| `RsgSdk_Testing_CoverageSettings`     | `true`                                            | passes `--coverage-settings $(RunSettingsFilePath)`; set `false` when the test runner already passes its own (the option takes one value) |
| `RsgSdk_Testing_TrxReport`            | `true`                                            |                                                                                                                                           |
| `RsgSdk_Testing_CrashDump`            | `true`                                            |                                                                                                                                           |
| `RsgSdk_Testing_HangDump`             | `true`                                            |                                                                                                                                           |
| `RsgSdk_Testing_HotReload`            | `true`                                            |                                                                                                                                           |
| `RsgSdk_Testing_AzureDevOpsReport`    | `true`                                            | enables `Microsoft.Testing.Extensions.AzureDevOpsReport` + `--report-azdo` (no-op outside Azure Pipelines)                                |
| `RsgSdk_Testing_GitHubActionsReport`  | `true`                                            | enables `Microsoft.Testing.Extensions.GitHubActionsReport` + `--report-gh` (no-op outside GitHub Actions)                                 |
| `RsgSdk_Testing_Retry`                | `false`                                           | opt-in, enables `Microsoft.Testing.Extensions.Retry`                                                                                      |
| `RsgSdk_Testing_MinimumExpectedTests` | `0`, raised to `1`                                | raised to `1` only when `RsgSdk_Testing_Extensions=true`; set to `0` to disable the "zero tests discovered" failure                       |
| `RsgSdk_Testing_RetryCount`           | `0`                                               | only used when `RsgSdk_Testing_Retry=true`                                                                                                |
| `RsgSdk_Testing_HangDumpTimeout`      | `1h`                                              | only when `RsgSdk_Testing_Extensions=true`                                                                                                |
| `RocketSurgeryOptimizeTestBuild`      | _(unset/off)_                                     | opt-in, set to `true` to skip analyzers when compiling for `dotnet test`                                                                  |
| `TestingPlatformDotnetTestSupport`    | `true`                                            |                                                                                                                                           |
| `MergeCoverage`                       | `true`                                            |                                                                                                                                           |
| `IncludeTestAssembly`                 | `true`                                            |                                                                                                                                           |
| `RunSettingsFilePath`                 | `$(MSBuildThisFileDirectory)coverage.runsettings` | the SDK's own default runsettings; override to point at your own                                                                          |

Framework adapters (`Rocket.Surgery.Extensions.Testing.TUnit`) are added automatically
by inspecting your `PackageReference`s (`TUnit`, `TUnit.AspNetCore`, `TUnit.Aspire`). There is no property to force them
on or off independently of `RsgSdk_Testing_Extensions`.

### Injected package versions

There's no checked-in `Packages.props` to hand-maintain: `common/Packages.props` is generated at
pack time (see `src/Directory.Build.targets`) from this repo's own `Directory.Packages.props`.
Every `PackageVersion` / `GlobalPackageReference` whose package id starts with one of these
prefixes is picked up automatically:

- `Rocket.Surgery.Extensions.`
- `Microsoft.Testing.Extensions.`
- `Roslynator`
- `Microsoft.CodeAnalysis.`
- `Microsoft.Sbom.Targets` (exact match)
- `JetBrains.Annotations.Sources` (exact match)
- `JetBrains.ExternalAnnotations` (exact match)
- `ZeroAlloc.Analyzers` (exact match)

Adding a new package to that list is enough to make the SDK inject a version default for it, with no
manual property to add or keep in sync. The generated property name follows a fixed pattern: strip
the dots from the package id and wrap it as `RsgSdk_<PackageIdNoDots>_Version`. For example:

| Package                                     | Generated property                                       |
| ------------------------------------------- | -------------------------------------------------------- |
| `Roslynator.Analyzers`                      | `RsgSdk_RoslynatorAnalyzers_Version`                     |
| `Microsoft.CodeAnalysis.PublicApiAnalyzers` | `RsgSdk_MicrosoftCodeAnalysisPublicApiAnalyzers_Version` |
| `Microsoft.Testing.Extensions.CrashDump`    | `RsgSdk_MicrosoftTestingExtensionsCrashDump_Version`     |
| `Rocket.Surgery.Extensions.Testing.TUnit`   | `RsgSdk_RocketSurgeryExtensionsTestingTUnit_Version`     |

Every one of these is overridable the same way as any other SDK default: set the property in your
project, `Directory.Build.props`, or on the command line before the SDK evaluates it. To see the
full current list, either inspect `common/Packages.props` inside a packed nupkg, or run
`dotnet build -getProperty:RsgSdk_RoslynatorAnalyzers_Version` (etc.) against a consumer project.

### Continuous integration detection (`src/common/ContinuousIntegration.props`)

`ContinuousIntegrationBuild` is forced `false` during design-time builds; otherwise it's left for
the normal SDK/CI-provider detection to set. When `TF_BUILD`, `GITHUB_ACTIONS`, or `GITLAB_CI` is
present, the matching `ci/*.targets` file also adds provenance `AssemblyMetadata` items (commit
SHA, run/job/pipeline/build IDs, repository info, etc.) pulled from that provider's environment
variables.

> Migrating a repo that used `GlobalPackageReference` for these analyzers? Remove those entries,
> because the SDK injects them.

## Migrating from Rocket.Surgery.MSBuild.*

The SDK replaces `Rocket.Surgery.MSBuild.CI`, `.GitVersion`, `.SourceLink`, `.GlobalAnalyzerConfig`,
`.JetBrains.Annotations` and the `Rocket.Surgery.MSBuild` meta-package. Remove those
`GlobalPackageReference`s, and `Microsoft.SourceLink.*` too: the .NET SDK bundles Source Link, and
referencing the package switches the bundled copy off. AppVeyor detection was not carried over.

`Rocket.Surgery.MyAssembly` is now `Rocket.Surgery.AssemblyInfo` and ships from this repository
(see [AssemblyInfo](#assemblyinfo) below). It is opt-in, so reference it where you use it.

Renamed switches:

| Rocket.Surgery.MSBuild.GlobalAnalyzerConfig | Rocket.Surgery.Sdk                    |
| ------------------------------------------- | ------------------------------------- |
| `RSGEditorConfigEnabled`                    | `RocketSurgeryEditorConfig`           |
| `RSGRiderEnabled`                           | `RocketSurgeryEditorConfigJetBrains`  |
| `RSGRoslynatorEnabled`                      | `RocketSurgeryEditorConfigRoslynator` |
| `RSGBannedApisEnabled`                      | `RocketSurgeryBannedApiAnalyzers`     |
| `RSGBannedNewtonsoftJsonEnabled`            | `RocketSurgeryBannedNewtonsoftJson`   |
| `RSGSingleFileApp`                          | `RocketSurgerySingleFileApp`          |

## Contributing

Run `mise install` before building: it installs the .NET SDK and the extra .NET 10 runtime that the net10.0 tests run on (`.config/mise.toml`). `global.json` pins the same SDK, so a `dotnet` outside mise fails fast unless that SDK is installed.

> [!NOTE]
> On macOS, the first `mise install` of a new .NET SDK can overwrite the shared `~/.local/share/mise/dotnet-root/dotnet` host in place, and macOS then kills every `dotnet` command (SIGKILL). Replace the host with a fresh copy to fix it:
>
> ```bash
> cd ~/.local/share/mise/dotnet-root && cp -p dotnet dotnet.fresh && mv -f dotnet.fresh dotnet
> ```

## Versioning & releases

Versions follow `<year>.<month>.<build>` (e.g. `2026.7.1`) and a release is published weekly by
GitHub Actions using [NuGet Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
(OIDC, no API keys). One-time setup: on nuget.org, add a trusted publishing policy for
`RocketSurgeonsGuild/MSBuildSdk` with workflow `release.yml`.

Each published release also gets the `hk/` Pkl package (`.github/workflows/pkl-package.yml`). To add it to an existing release, run
that workflow by hand with the release's tag.

## AssemblyInfo

`Rocket.Surgery.AssemblyInfo` (formerly `Rocket.Surgery.MyAssembly`) is a source generator that
exposes build-time information as a generated `AssemblyInfo` class. It is not injected by the SDK:

```xml
<PackageReference Include="Rocket.Surgery.AssemblyInfo" PrivateAssets="all" />
```

| Area                                 | Source                                                                                                                  |
| ------------------------------------ | ----------------------------------------------------------------------------------------------------------------------- |
| `AssemblyInfo.Attributes.*`          | assembly attributes (`Title`, `Version`, `Company`, …)                                                                  |
| `AssemblyInfo.Metadata.*`            | `@(AssemblyMetadata)` items                                                                                             |
| `AssemblyInfo.Project.*`             | `@(ProjectProperty)` items (defaults include `AssemblyName`, `RootNamespace`, target framework and runtime identifiers) |
| `AssemblyInfo.Git.*`                 | `Branch`, `Commit`, `Sha`, `Root`, `Url`                                                                                |
| `AssemblyInfo.Constants.*`           | `@(Constant)` and `@(FileConstant)` items; dotted names (and a dotted `Root`) become nested classes                     |
| `AssemblyInfo.Resources.*`           | `@(EmbeddedResource)` items, as `Text` / `GetBytes()` / `GetStream()`                                                   |
| `AssemblyInfo.Strings.*`             | strings from `.resx` files                                                                                              |
| `AssemblyInfo.Dependencies.<Name>.*` | what each reference exposes; opt-in with `AssemblyInfoDependencies=true` (see [Dependencies](#dependencies))            |

| Property                 | Default    | Purpose                                    |
| ------------------------ | ---------- | ------------------------------------------ |
| `AssemblyInfoNamespace`  | _(none)_   | Namespace for the generated class (C# 10+) |
| `AssemblyInfoVisibility` | `internal` | Set to `public` to expose the class        |
| `AssemblyInfoGitComment` | _(none)_   | XML doc comment for the `Git` area         |

Diagnostics: `RSAI001` (warning) when no Source Link provider is available, so `Git.*` values may be
empty; `RSAI002` (error) when `AssemblyInfoNamespace` is set on C# older than 10; `RSAI003` (warning)
when a `.resx` string mixes named (`{name}`) and indexed (`{0}`) format arguments, because no
`AssemblyInfo.Strings` member is generated for it. `RSAI004` to `RSAI007` are about dependencies (below). `RSAI001` and `RSAI002` were `TA001` and `MA002` in
MyAssembly, so update any suppressions.

Values and comments of `@(Constant)` items (and so of `Project`, `Metadata`, `Attributes` and `Git`) can hold
any text: quotes and apostrophes, `$`, `%`, `;`, backslashes and non-ASCII characters come out exactly as
written. Every kind of line break (CRLF, LF, CR and the Unicode line and paragraph separators) becomes the
build machine's newline, and the newlines at the very start and end of a value are dropped. The constants
reach the generator in one file, `obj/<config>/<tfm>/$(AssemblyName).AssemblyInfo.constants.json`, which the
package's MSBuild task only rewrites when a constant changes, so a project with nothing changed is not recompiled.

Renamed from MyAssembly (the old names still work as fallbacks): `MyAssemblyNamespace` →
`AssemblyInfoNamespace`, `MyAssemblyVisibility` → `AssemblyInfoVisibility`, `MyAssemblyGitComment`
→ `AssemblyInfoGitComment`; the generated class `MyAssembly` → `AssemblyInfo`, and its `Info` area →
`Attributes`. Code that uses `MyAssembly.*` has to be updated.

### Dependencies

`AssemblyInfo.Dependencies` is off by default, because resolving and reading every reference adds noticeable build
time. Turn it on with:

```xml
<AssemblyInfoDependencies>true</AssemblyInfoDependencies>
```

It describes the project's references, one class per assembly, with dots flattened to
underscores (`Rocket.Surgery.Foo` → `AssemblyInfo.Dependencies.Rocket_Surgery_Foo`):

- A reference **built with Rocket.Surgery.AssemblyInfo** (a package or a project reference) gets what it put in its
  manifest: the same `Attributes`, `Metadata`, `Project`, `Git` and `Constants` tree it generated for itself, plus its
  embedded resources (`ManifestResourceName`, `Text`, `GetBytes()`, `GetStream()`, loaded from that assembly).
- **Any other reference** gets what its own metadata says: `Attributes.*` (`Version`, `Company`, `InformationalVersion`,
  …), `Metadata.*` (`[AssemblyMetadata]`, with dots in keys flattened), `Git.Commit`/`Git.Sha` from the `+<commit>` of the
  informational version, `Git.Url` from the `RepositoryUrl` metadata, and its manifest resources.

```csharp
Console.WriteLine(AssemblyInfo.Dependencies.Newtonsoft_Json.Attributes.InformationalVersion);
Console.WriteLine(AssemblyInfo.Dependencies.MyCompany_Shared.Git.Sha);
var schema = AssemblyInfo.Dependencies.MyCompany_Shared.Resources.Schemas.order.Text;
```

#### The manifest

Every project that references Rocket.Surgery.AssemblyInfo writes `$(AssemblyName).AssemblyInfo.json` next to its
assembly, copies it to the output directory and packs it into `lib/<tfm>/` (one per target framework). Nothing is added
to the assembly itself. Because the package is public even when `AssemblyInfo` is internal, what goes in is opt-in:

| In the manifest                                                                                                                         |                                                                                                                                        |
| --------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------- |
| `Git.Branch`, `Git.Commit`, `Git.Sha`, `Git.Url`; `Attributes.*`; `Metadata.*`; embedded resources; the default `ProjectProperty` items | always (`Manifest="false"` on the `AssemblyAttribute`, `AssemblyMetadata`, `EmbeddedResource` or `ProjectProperty` item leaves it out) |
| `Git.Root`, other `ProjectProperty` items (such as `ProjectFile`), `@(Constant)` and `@(FileConstant)` items                            | only with `Manifest="true"`                                                                                                            |

```xml
<Constant Include="ApiVersion" Value="3" Type="int" Manifest="true" />
<ProjectProperty Include="PackageId" Manifest="true" />
```

The file is only rewritten when its content changes, so an unchanged manifest does not rebuild its consumers. Set
`GenerateAssemblyInfoManifest=false` to not write it.

#### Choosing dependencies

Every reference except framework assemblies (targeting packs, .NET Framework reference assemblies and the
`NETStandard.Library` facades) is described, minus the ignore patterns. A pattern is an assembly name in which `*` matches
any run of characters and `?` matches one; it has to match the whole name, ignoring case, so a pattern without a wildcard
is an exact name (`corelib` matches nothing, `*corelib` matches `System.Private.CoreLib`).

| Property / item                                                                              | Default                | Purpose                                                                                                                                                                                                 |
| -------------------------------------------------------------------------------------------- | ---------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `AssemblyInfoDependencyIgnore`                                                               | `Microsoft.*;System.*` | `;`- or `,`-separated ignore patterns. The default only applies while the property is unset: setting it replaces the default, `$(AssemblyInfoDependencyIgnore);Vendor.*` extends it, and `;` clears it. |
| `@(AssemblyInfoDependencyIgnore)`                                                            |                        | More ignore patterns, always added to the property's.                                                                                                                                                   |
| `@(AssemblyInfoDependency)`                                                                  |                        | Assemblies to describe even when an ignore pattern or the framework filter would leave them out.                                                                                                        |
| `AssemblyInfo="true"` / `"false"` on a `PackageReference`, `ProjectReference` or `Reference` |                        | Always / never describe the assemblies it brings in; `false` wins over everything.                                                                                                                      |
| `AssemblyInfoIncludeFrameworkDependencies`                                                   | `false`                | Describe framework assemblies too (resource names only, no accessors).                                                                                                                                  |
| `AssemblyInfoDependencies`                                                                   | `false`                | `true` turns `AssemblyInfo.Dependencies` on.                                                                                                                                                            |

MSBuild expands `*` and `?` in an item's `Include` as a file glob, so an item puts a wildcard pattern in `Pattern`:

```xml
<AssemblyInfoDependencyIgnore Include="vendor packages" Pattern="Vendor.*" />
<AssemblyInfoDependency Include="Microsoft.Extensions.Hosting" />
```

The default is set when the package's props are imported, which is after `Directory.Build.props`: extend it from there
with an item (or write the default out), because `$(AssemblyInfoDependencyIgnore)` is still empty at that point.

`AssemblyInfo.Dependencies` is a reserved root: a `@(Constant)` under it fails with `RSAI007` (error). The other
diagnostics: `RSAI004` (warning) when a manifest is from a newer Rocket.Surgery.AssemblyInfo than the consumer's, and
`RSAI005` (warning) when one cannot be read, in both cases the dependency only gets what its attributes say; `RSAI006`
(info) when two assembly names flatten to the same class name, in which case the second gets a numeric suffix
(`Foo_Bar_2`).

<!-- references -->

[github-release]: https://github.com/RocketSurgeonsGuild/MSBuildSdk/releases/latest
[github-release-badge]: https://img.shields.io/github/release/RocketSurgeonsGuild/MSBuildSdk.svg?logo=github&style=flat "Latest Release"
[github-license]: https://github.com/RocketSurgeonsGuild/MSBuildSdk/blob/main/LICENSE
[github-license-badge]: https://img.shields.io/github/license/RocketSurgeonsGuild/MSBuildSdk.svg?style=flat "License"
[github-build]: https://github.com/RocketSurgeonsGuild/MSBuildSdk/actions/workflows/build.yml
[github-build-badge]: https://github.com/RocketSurgeonsGuild/MSBuildSdk/actions/workflows/build.yml/badge.svg?branch=main "Build"
[nuget-Rocket.Surgery.Sdk]: https://www.nuget.org/packages/Rocket.Surgery.Sdk/
[nuget-Rocket.Surgery.Sdk-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.Sdk.svg?logo=nuget&style=flat
[nuget-Rocket.Surgery.Sdk.Web]: https://www.nuget.org/packages/Rocket.Surgery.Sdk.Web/
[nuget-Rocket.Surgery.Sdk.Web-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.Sdk.Web.svg?logo=nuget&style=flat
[nuget-Rocket.Surgery.Sdk.Razor]: https://www.nuget.org/packages/Rocket.Surgery.Sdk.Razor/
[nuget-Rocket.Surgery.Sdk.Razor-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.Sdk.Razor.svg?logo=nuget&style=flat
[nuget-Rocket.Surgery.Sdk.BlazorWebAssembly]: https://www.nuget.org/packages/Rocket.Surgery.Sdk.BlazorWebAssembly/
[nuget-Rocket.Surgery.Sdk.BlazorWebAssembly-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.Sdk.BlazorWebAssembly.svg?logo=nuget&style=flat
[nuget-Rocket.Surgery.Sdk.Test]: https://www.nuget.org/packages/Rocket.Surgery.Sdk.Test/
[nuget-Rocket.Surgery.Sdk.Test-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.Sdk.Test.svg?logo=nuget&style=flat
[nuget-Rocket.Surgery.Sdk.WindowsDesktop]: https://www.nuget.org/packages/Rocket.Surgery.Sdk.WindowsDesktop/
[nuget-Rocket.Surgery.Sdk.WindowsDesktop-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.Sdk.WindowsDesktop.svg?logo=nuget&style=flat
[nuget-Rocket.Surgery.Sdk.Script]: https://www.nuget.org/packages/Rocket.Surgery.Sdk.Script/
[nuget-Rocket.Surgery.Sdk.Script-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.Sdk.Script.svg?logo=nuget&style=flat
[nuget-Rocket.Surgery.AssemblyInfo]: https://www.nuget.org/packages/Rocket.Surgery.AssemblyInfo/
[nuget-Rocket.Surgery.AssemblyInfo-badge]: https://img.shields.io/nuget/v/Rocket.Surgery.AssemblyInfo.svg?logo=nuget&style=flat
