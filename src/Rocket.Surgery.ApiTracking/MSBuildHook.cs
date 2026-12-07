namespace Rocket.Surgery.ApiTracking;

/// <summary>
///     The MSBuild targets the tracker hooks into every project of the build (through <c>CustomAfterMicrosoftCommonTargets</c> and
///     <c>CustomAfterMicrosoftCommonCrossTargetingTargets</c>, set as environment variables so a project that sets its own keeps it),
///     and the global analyzer config they add.
/// </summary>
/// <remarks>
///     <para>
///         Each project lists its tracking files: the <c>AdditionalFiles</c> the analyzers read, for the analyzer packages it references.
///         <c>RsgApiTrackingDiscover</c> writes the list without building (<c>{id}.discover</c>); during the build the list is written again
///         right before <c>CoreCompile</c> (<c>{id}.build</c>) along with the compiler's SARIF log (<c>{id}.sarif</c>), where the analyzers
///         report each missing entry with the exact text their code fixes would write.
///     </para>
///     <para>
///         The <c>.build</c>/<c>.sarif</c> id is unique per compilation, not per project and framework: one build can compile a project
///         more than once under different global properties (a <c>ProjectReference</c> with <c>AdditionalProperties</c>, such as a
///         <c>RuntimeIdentifier</c>), and those compilations can run at the same time. Sharing one SARIF log, they overwrote it, or
///         interleaved their writes into invalid JSON.
///     </para>
///     <para>
///         The build forces <c>CoreCompile</c> for those projects (a stamp file newer than every output), turns the reporting rules on as
///         warnings and keeps warnings from failing it, so every project reports.
///     </para>
/// </remarks>
internal static class MSBuildHook
{
    public const string OutputProperty = "RsgApiTrackingOutput";
    public const string DiscoverTarget = "RsgApiTrackingDiscover";
    public const string StampFileName = "api-tracking.stamp";

    public static string WriteTo(DirectoryInfo directory)
    {
        var targets = Path.Combine(directory.FullName, "api-tracking.targets");
        File.WriteAllText(targets, Targets);
        File.WriteAllText(Path.Combine(directory.FullName, "api-tracking.globalconfig"), GlobalConfig);
        return targets;
    }

    public static IReadOnlyDictionary<string, string> Environment(string targetsPath) => new Dictionary<string, string>
    {
        ["CustomAfterMicrosoftCommonTargets"] = targetsPath,
        ["CustomAfterMicrosoftCommonCrossTargetingTargets"] = targetsPath,
        // One build per run: a reused node would keep the hook's environment for the next, unrelated build.
        ["MSBUILDDISABLENODEREUSE"] = "1",
        ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
    };

    private const string GlobalConfig =
        """
        # Written by Rocket.Surgery.ApiTracking for one build: report every entry the tracking files are missing.
        is_global = true
        global_level = 1000

        # Microsoft.CodeAnalysis.PublicApiAnalyzers: a public / internal symbol missing from the declared API.
        dotnet_diagnostic.RS0016.severity = warning
        dotnet_diagnostic.RS0051.severity = warning
        # Microsoft.CodeAnalysis.Analyzers release tracking: a rule missing from, or changed since, the shipped releases.
        dotnet_diagnostic.RS2000.severity = warning
        dotnet_diagnostic.RS2001.severity = warning

        """;

    private const string Targets =
        """
        <Project>
            <!-- Written by Rocket.Surgery.ApiTracking; only active for its own builds, which set RsgApiTrackingOutput. -->
            <PropertyGroup Condition="'$(RsgApiTrackingOutput)' != ''">
                <_RsgApiTrackingId>$(MSBuildProjectName)-$([MSBuild]::StableStringHash('$(MSBuildProjectFullPath)'))-$(TargetFramework)</_RsgApiTrackingId>
            </PropertyGroup>

            <PropertyGroup Condition="'$(RsgApiTrackingOutput)' != '' and '$(IsCrossTargetingBuild)' != 'true'">
                <!-- ErrorLog is set right before CoreCompile, unique to each compilation (see _RsgApiTrackingBeforeCompile). -->
                <RunAnalyzers>true</RunAnalyzers>
                <RunAnalyzersDuringBuild>true</RunAnalyzersDuringBuild>
                <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
                <MSBuildTreatWarningsAsErrors>false</MSBuildTreatWarningsAsErrors>
                <CodeAnalysisTreatWarningsAsErrors>false</CodeAnalysisTreatWarningsAsErrors>
                <WarningsAsErrors></WarningsAsErrors>
                <!-- Microsoft.Common.CurrentVersion.targets copies WarningsAsErrors into MSBuildWarningsAsErrors before this file is
                     imported, and MSBuild's logger would still turn RS0016 and friends into errors from that copy. -->
                <MSBuildWarningsAsErrors></MSBuildWarningsAsErrors>
            </PropertyGroup>

            <Target Name="_RsgApiTrackingFiles" Returns="@(_RsgApiTrackingFile)">
                <PropertyGroup>
                    <_RsgApiTrackingPublic>@(PackageReference->AnyHaveMetadataValue('Identity', 'Microsoft.CodeAnalysis.PublicApiAnalyzers'))</_RsgApiTrackingPublic>
                    <_RsgApiTrackingReleases>@(PackageReference->AnyHaveMetadataValue('Identity', 'Microsoft.CodeAnalysis.Analyzers'))</_RsgApiTrackingReleases>
                </PropertyGroup>
                <ItemGroup>
                    <_RsgApiTrackingFile Remove="@(_RsgApiTrackingFile)" />
                    <_RsgApiTrackingFile
                        Include="@(AdditionalFiles->'api|%(FullPath)')"
                        Condition="'$(_RsgApiTrackingPublic)' == 'true' and ('%(Filename)%(Extension)' == 'PublicAPI.Shipped.txt' or '%(Filename)%(Extension)' == 'PublicAPI.Unshipped.txt' or '%(Filename)%(Extension)' == 'InternalAPI.Shipped.txt' or '%(Filename)%(Extension)' == 'InternalAPI.Unshipped.txt')"
                    />
                    <_RsgApiTrackingFile
                        Include="@(AdditionalFiles->'releases|%(FullPath)')"
                        Condition="'$(_RsgApiTrackingReleases)' == 'true' and ('%(Filename)%(Extension)' == 'AnalyzerReleases.Shipped.md' or '%(Filename)%(Extension)' == 'AnalyzerReleases.Unshipped.md')"
                    />
                </ItemGroup>
            </Target>

            <Target Name="RsgApiTrackingDiscover" DependsOnTargets="_RsgApiTrackingDiscoverInner;_RsgApiTrackingDiscoverOuter" />

            <Target Name="_RsgApiTrackingDiscoverOuter" Condition="'$(IsCrossTargetingBuild)' == 'true'">
                <ItemGroup>
                    <_RsgApiTrackingTargetFramework Include="$(TargetFrameworks)" />
                </ItemGroup>
                <MSBuild Projects="$(MSBuildProjectFullPath)" Targets="RsgApiTrackingDiscover" Properties="TargetFramework=%(_RsgApiTrackingTargetFramework.Identity)" />
            </Target>

            <Target Name="_RsgApiTrackingDiscoverInner" Condition="'$(IsCrossTargetingBuild)' != 'true'" DependsOnTargets="_RsgApiTrackingFiles">
                <WriteLinesToFile File="$(RsgApiTrackingOutput)/$(_RsgApiTrackingId).discover" Lines="@(_RsgApiTrackingFile)" Overwrite="true" Condition="'@(_RsgApiTrackingFile)' != ''" />
            </Target>

            <Target Name="_RsgApiTrackingBeforeCompile" BeforeTargets="CoreCompile" DependsOnTargets="_RsgApiTrackingFiles" Condition="'$(RsgApiTrackingOutput)' != ''">
                <!--
                    One project and framework can compile more than once in a build, under different global properties (a ProjectReference
                    with AdditionalProperties, say RuntimeIdentifier=browser-wasm), and those compilations can run at the same time: each
                    gets its own manifest and SARIF log. A target runs once per project instance, and CoreCompile reads ErrorLog when it runs.
                -->
                <PropertyGroup>
                    <_RsgApiTrackingId>$(_RsgApiTrackingId)-$([System.Guid]::NewGuid().ToString('N'))</_RsgApiTrackingId>
                    <ErrorLog>$(RsgApiTrackingOutput)/$(_RsgApiTrackingId).sarif,version=2.1</ErrorLog>
                </PropertyGroup>
                <WriteLinesToFile File="$(RsgApiTrackingOutput)/$(_RsgApiTrackingId).build" Lines="@(_RsgApiTrackingFile)" Overwrite="true" Condition="'@(_RsgApiTrackingFile)' != ''" />
                <ItemGroup Condition="'@(_RsgApiTrackingFile)' != ''">
                    <CustomAdditionalCompileInputs Include="$(RsgApiTrackingOutput)/api-tracking.stamp" />
                    <!-- GlobalAnalyzerConfigFiles is folded into EditorConfigFiles before this file is imported, so add it there. -->
                    <EditorConfigFiles Include="$(RsgApiTrackingOutput)/api-tracking.globalconfig" />
                </ItemGroup>
            </Target>
        </Project>
        """;
}
