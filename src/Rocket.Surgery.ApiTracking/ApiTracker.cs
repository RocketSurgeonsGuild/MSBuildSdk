using System.ComponentModel;

namespace Rocket.Surgery.ApiTracking;

/// <summary>
///     Creates, fills and ships the API tracking files of every project in a solution that references the analyzer reading them.
/// </summary>
/// <remarks>
///     <para>
///         PublicApiAnalyzers (<c>PublicAPI.*.txt</c>, <c>InternalAPI.*.txt</c>): the files are emptied, the solution is built, and every
///         symbol the analyzer then reports as undeclared (RS0016 / RS0051) is written to the shipped file. The shipped file always lists
///         exactly the current API, removed symbols included, and the unshipped file is left empty.
///     </para>
///     <para>
///         Microsoft.CodeAnalysis.Analyzers release tracking (<c>AnalyzerReleases.*.md</c>): while the current version is untagged, its
///         <c>## Release</c> section is taken out of the shipped file and the unshipped file is emptied; the rules the analyzer then reports
///         as new or changed (RS2000 / RS2001) go back under a fresh section for that version. Hand-written removed rules are kept. Once the
///         version is tagged its section is left alone and new rules stay in the unshipped file.
///     </para>
///     <para>Every file is restored when anything fails.</para>
/// </remarks>
public static class ApiTracker
{
    private static readonly System.Buffers.SearchValues<char> s_myChars = System.Buffers.SearchValues.Create("0123456789abcdef");

    /// <summary>Runs the tracker.</summary>
    public static async Task<ApiTrackingResult> RunAsync(ApiTrackingOptions options, CancellationToken cancellationToken = default)
    {
        if (!options.Target.Exists) throw new ApiTrackingException($"{options.Target.FullName} does not exist.");
        var root = options.Target.DirectoryName!;
        var work = Directory.CreateTempSubdirectory("api-tracking-");
        try
        {
            var environment = MSBuildHook.Environment(MSBuildHook.WriteTo(work));
            var outputProperty = $"-p:{MSBuildHook.OutputProperty}={work.FullName}";

            await options.Log.WriteLineAsync($"Finding API tracking files in {options.Target.Name}").ConfigureAwait(false);
            await RunDotnetAsync(
                    options,
                    "Finding the API tracking files",
                    ["msbuild", options.Target.FullName, $"-t:{MSBuildHook.DiscoverTarget}", outputProperty, "-nologo", "-verbosity:minimal", "-nodeReuse:false"],
                    root,
                    environment,
                    cancellationToken
                )
               .ConfigureAwait(false);

            var discovered = ReadManifests(work, "*.discover").SelectMany(z => z.Files).ToHashSet();
            if (discovered.Count == 0)
            {
                await options.Log.WriteLineAsync("No project references an analyzer that reads API tracking files.").ConfigureAwait(false);
                return new([], [], null);
            }

            var originals = discovered.Select(z => z.Path).Distinct(PathComparer).ToDictionary(z => z, z => File.Exists(z) ? File.ReadAllText(z) : null, PathComparer);
            var apiGroups = ApiGroup.From(discovered.Where(z => z.Kind == TrackingKind.Api).Select(z => z.Path));
            var releaseGroups = ReleaseGroup.From(discovered.Where(z => z.Kind == TrackingKind.Releases).Select(z => z.Path), originals);

            string? version = null;
            var tagged = false;
            if (releaseGroups.Count > 0)
            {
                version = await ResolveVersionAsync(options, root, cancellationToken).ConfigureAwait(false);
                tagged = options.IsVersionTagged ?? await IsTaggedAsync(version, root, cancellationToken).ConfigureAwait(false);
                await options.Log.WriteLineAsync($"Analyzer releases ship under {version}{( tagged ? " (already tagged: new rules stay unshipped)" : "" )}").ConfigureAwait(false);
                foreach (var group in releaseGroups) group.Open(version, tagged);
            }

            Dictionary<string, string> computed;
            try
            {
                foreach (var group in apiGroups)
                {
                    foreach (var file in group.Files) TrackingFiles.Write(file, ApiFile.Render([], originals[file]));
                }

                foreach (var group in releaseGroups)
                {
                    TrackingFiles.Write(group.Shipped, group.RenderShipped(null, originals[group.Shipped]));
                    TrackingFiles.Write(group.Unshipped, group.RenderUnshipped([], originals[group.Unshipped]));
                }

                // Newer than every compiler output, so each project with tracking files compiles (and reports) again.
                await File.WriteAllTextAsync(Path.Combine(work.FullName, MSBuildHook.StampFileName), DateTime.UtcNow.ToString("O"), cancellationToken).ConfigureAwait(false);

                await options.Log.WriteLineAsync($"Building {options.Target.Name} to collect the declared API").ConfigureAwait(false);
                await RunDotnetAsync(
                        options,
                        "Building",
                        ["build", options.Target.FullName, outputProperty, "-nologo", "-nodeReuse:false", .. options.BuildArguments],
                        root,
                        environment,
                        cancellationToken
                    )
                   .ConfigureAwait(false);

                computed = Collect(work, apiGroups, releaseGroups, version, tagged, originals);
            }
            catch
            {
                Restore(originals);
                throw;
            }

            var changed = computed.Where(z => !string.Equals(z.Value, originals[z.Key], StringComparison.Ordinal)).Select(z => z.Key).Order(PathComparer).ToList();
            if (options.VerifyNoChanges)
            {
                Restore(originals);
            }
            else
            {
                foreach (var (path, content) in computed) TrackingFiles.Write(path, content);
                // Files no project reported on (not built) go back to what they were.
                Restore(originals.Where(z => !computed.ContainsKey(z.Key)));
            }

            foreach (var path in changed)
            {
                await options.Log.WriteLineAsync($"{( options.VerifyNoChanges ? "Out of date" : "Updated" )}: {Path.GetRelativePath(root, path)}").ConfigureAwait(false);
            }

            return new([.. originals.Keys.Order(PathComparer)], changed, version);
        }
        finally
        {
            try
            {
                work.Delete(true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static Dictionary<string, string> Collect(
        DirectoryInfo work,
        IReadOnlyList<ApiGroup> apiGroups,
        IReadOnlyList<ReleaseGroup> releaseGroups,
        string? version,
        bool tagged,
        IReadOnlyDictionary<string, string?> originals
    )
    {
        var apiByFile = apiGroups.SelectMany(g => g.Files.Select(f => (f, g))).ToDictionary(z => z.f, z => z.g, PathComparer);
        var releasesByFile = releaseGroups.SelectMany(g => new[] { (g.Shipped, g), (g.Unshipped, g) }).ToDictionary(z => z.Item1, z => z.g, PathComparer);
        var reportedApi = new HashSet<ApiGroup>();
        var reportedReleases = new HashSet<ReleaseGroup>();

        var manifests = ReadManifests(work, "*.build").ToList();
        // Projects (by their id without the per-compilation suffix) that at least one compilation in this build reported for.
        var reportedProjects = manifests
                              .Where(z => File.Exists(Path.Combine(work.FullName, z.Id + ".sarif")))
                              .Select(z => ProjectId(z.Id))
                              .ToHashSet(StringComparer.Ordinal);

        foreach (var (id, files) in manifests)
        {
            var publicApi = new HashSet<ApiGroup>();
            var internalApi = new HashSet<ApiGroup>();
            var projectReleases = new HashSet<ReleaseGroup>();
            foreach (var file in files)
            {
                if (file.Kind == TrackingKind.Api && apiByFile.TryGetValue(file.Path, out var apiGroup))
                {
                    ( apiGroup.IsInternal ? internalApi : publicApi ).Add(apiGroup);
                }
                else if (file.Kind == TrackingKind.Releases && releasesByFile.TryGetValue(file.Path, out var releaseGroup))
                {
                    projectReleases.Add(releaseGroup);
                }
            }

            if (publicApi.Count == 0 && internalApi.Count == 0 && projectReleases.Count == 0) continue;

            var sarif = Path.Combine(work.FullName, id + ".sarif");
            if (!File.Exists(sarif))
            {
                // The project was built again under other global properties that don't change the compilation: its outputs were
                // already up to date, so MSBuild skipped CoreCompile, and the compilation that wrote them reported.
                if (reportedProjects.Contains(ProjectId(id))) continue;
                throw new ApiTrackingException($"{id} was built without the compiler reporting its diagnostics (no SARIF log), so its API can't be read.");
            }

            reportedApi.UnionWith(publicApi);
            reportedApi.UnionWith(internalApi);
            reportedReleases.UnionWith(projectReleases);
            foreach (var result in SarifLog.Read(sarif))
            {
                switch (result.RuleId)
                {
                    case "RS0016" when result.Properties.TryGetValue("APIName", out var name):
                        foreach (var group in publicApi) group.Entries.Add(name);
                        break;
                    case "RS0051" when result.Properties.TryGetValue("APIName", out var name):
                        foreach (var group in internalApi) group.Entries.Add(name);
                        break;
                    case "RS2000" or "RS2001" when result.Properties.TryGetValue("EntryToAddPropertyName", out var entry):
                        foreach (var group in projectReleases) group.Entries.Add(entry);
                        break;
                    default:
                        break;
                }
            }
        }

        var computed = new Dictionary<string, string>(PathComparer);
        foreach (var group in reportedApi)
        {
            foreach (var file in group.Files)
            {
                computed[file] = ApiFile.Render(file == group.Target ? group.Entries : [], originals[file]);
            }
        }

        foreach (var group in reportedReleases)
        {
            var entries = new List<string>(group.Entries.Count);
            foreach (var entry in group.Entries) entries.Add(AnalyzerReleaseFile.PreferKnownRow(entry, group.KnownRows));
            var tables = AnalyzerReleaseFile.Tables(entries, group.CarriedRemovedRows);
            if (version is not null && !tagged)
            {
                var release = tables.Count > 0 ? AnalyzerReleaseFile.Release(version, tables) : null;
                // Unchanged apart from layout: keep the text as it was (a markdown formatter may have padded the tables).
                if (release is not null && group.OpenRelease is { } open && AnalyzerReleaseFile.SameContent(open, release)) release = open;
                computed[group.Shipped] = group.RenderShipped(release, originals[group.Shipped]);
                computed[group.Unshipped] = group.RenderUnshipped([], originals[group.Unshipped]);
            }
            else
            {
                computed[group.Shipped] = group.RenderShipped(null, originals[group.Shipped]);
                computed[group.Unshipped] = group.RenderUnshipped(
                    AnalyzerReleaseFile.SameContent(group.UnshippedBody, tables) ? group.UnshippedBody : tables,
                    originals[group.Unshipped]
                );
            }
        }

        return computed;
    }

    private static void Restore(IEnumerable<KeyValuePair<string, string?>> originals)
    {
        foreach (var (path, content) in originals)
        {
            if (content is null)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            else
            {
                File.WriteAllText(path, content);
            }
        }
    }

    /// <summary>A compilation's id without the suffix that makes it unique (see <see cref="MSBuildHook" />): the project and framework.</summary>
    private static string ProjectId(string id)
    {
        var dash = id.LastIndexOf('-');
        return dash > 0 && id.Length - dash - 1 == 32 && id.AsSpan(dash + 1).IndexOfAnyExcept(s_myChars) < 0 ? id[..dash] : id;
    }

    private static IEnumerable<(string Id, IReadOnlyList<TrackingFile> Files)> ReadManifests(DirectoryInfo work, string pattern)
    {
        foreach (var manifest in work.EnumerateFiles(pattern))
        {
            var files = new List<TrackingFile>();
            foreach (var line in File.ReadAllLines(manifest.FullName))
            {
                if (TrackingFile.Parse(line) is { } file) files.Add(file);
            }

            yield return (Path.GetFileNameWithoutExtension(manifest.Name), files);
        }
    }

    private static async Task RunDotnetAsync(
        ApiTrackingOptions options,
        string what,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        CancellationToken cancellationToken
    )
    {
        var result = await ProcessRunner.RunAsync(options.Dotnet, arguments, workingDirectory, environment, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0) return;
        await options.Log.WriteLineAsync(result.Output).ConfigureAwait(false);
        throw new ApiTrackingException($"{what} failed (dotnet exited with {result.ExitCode}); no tracking file was changed.");
    }

    private static async Task<string> ResolveVersionAsync(ApiTrackingOptions options, string root, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(options.Version)) return options.Version.Trim();
        foreach (var name in (string[])["GitVersion_MajorMinorPatch", "GITVERSION_MAJORMINORPATCH"])
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) return value.Trim();
        }

        try
        {
            var result = await ProcessRunner.RunAsync("dotnet-gitversion", ["/showvariable", "MajorMinorPatch"], root, null, cancellationToken).ConfigureAwait(false);
            var version = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            if (result.ExitCode == 0 && Version.TryParse(version, out _)) return version!;
            await options.Log.WriteLineAsync(result.Output).ConfigureAwait(false);
        }
        catch (Win32Exception)
        {
            // Not installed.
        }

        throw new ApiTrackingException(
            "Can't tell which version analyzer rules ship under: pass --release-version, set GitVersion_MajorMinorPatch, or install GitVersion (dotnet-gitversion)."
        );
    }

    private static async Task<bool> IsTaggedAsync(string version, string root, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ProcessRunner.RunAsync("git", ["tag", "--list", version, $"v{version}"], root, null, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Output);
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}

internal enum TrackingKind
{
    Api,
    Releases,
}

internal sealed record TrackingFile(TrackingKind Kind, string Path)
{
    public static TrackingFile? Parse(string line)
    {
        var separator = line.IndexOf('|', StringComparison.Ordinal);
        if (separator <= 0) return null;
        var path = System.IO.Path.GetFullPath(line[( separator + 1 )..].Trim());
        return line[..separator] switch
        {
            "api" => new(TrackingKind.Api, path),
            "releases" => new(TrackingKind.Releases, path),
            _ => null,
        };
    }
}

/// <summary>The PublicAPI or InternalAPI files of one folder; entries go to the shipped file (the unshipped one when there's none).</summary>
internal sealed class ApiGroup(bool isInternal, IReadOnlyList<string> files)
{
    public bool IsInternal { get; } = isInternal;
    public IReadOnlyList<string> Files { get; } = files;
    public SortedSet<string> Entries { get; } = [with(StringComparer.Ordinal)];

    public string Target =>
        Files.FirstOrDefault(z => Path.GetFileName(z).EndsWith(".Shipped.txt", StringComparison.OrdinalIgnoreCase)) ?? Files[0];

    public static IReadOnlyList<ApiGroup> From(IEnumerable<string> paths) =>
    [
        .. paths
          .Distinct(ApiTracker.PathComparer)
          .GroupBy(
               z => (Folder: Path.GetDirectoryName(z)!, Internal: Path.GetFileName(z).StartsWith("InternalAPI.", StringComparison.OrdinalIgnoreCase)),
               new FolderKindComparer()
           )
          .Select(z => new ApiGroup(z.Key.Internal, [.. z])),
    ];

    private sealed class FolderKindComparer : IEqualityComparer<(string Folder, bool Internal)>
    {
        public bool Equals((string Folder, bool Internal) x, (string Folder, bool Internal) y) =>
            x.Internal == y.Internal && ApiTracker.PathComparer.Equals(x.Folder, y.Folder);

        public int GetHashCode((string Folder, bool Internal) obj) => HashCode.Combine(ApiTracker.PathComparer.GetHashCode(obj.Folder), obj.Internal);
    }
}

/// <summary>The AnalyzerReleases.Shipped.md / AnalyzerReleases.Unshipped.md pair of one folder.</summary>
internal sealed class ReleaseGroup
{
    private ReleaseGroup(string shipped, string unshipped, string? shippedContent, string? unshippedContent)
    {
        Shipped = shipped;
        Unshipped = unshipped;
        var shippedLines = TrackingFiles.ReadLines(shippedContent);
        var unshippedLines = TrackingFiles.ReadLines(unshippedContent);
        var (preamble, releases) = AnalyzerReleaseFile.ParseShipped(shippedLines);
        Preamble = preamble.Any(z => !string.IsNullOrWhiteSpace(z)) ? preamble : AnalyzerReleaseFile.Header(shippedLines, shipped: true);
        Releases = releases;
        KeptReleases = [.. releases.Select(z => z.Lines)];
        UnshippedHeader = AnalyzerReleaseFile.Header(unshippedLines, shipped: false);
        UnshippedBody = [.. unshippedLines.SkipWhile(z => z.TrimStart().StartsWith(';')).SkipWhile(string.IsNullOrWhiteSpace)];
        CarriedRemovedRows = [.. AnalyzerReleaseFile.RemovedRows(unshippedLines)];
        KnownRows = [.. AnalyzerReleaseFile.DataRows(unshippedLines)];
    }

    public string Shipped { get; }
    public string Unshipped { get; }
    public SortedSet<string> Entries { get; } = [with(StringComparer.Ordinal)];
    public List<string> CarriedRemovedRows { get; }

    /// <summary>The rows the unshipped file and the reopened section already had, whose hand-written notes are kept.</summary>
    public List<string> KnownRows { get; }

    /// <summary>The unshipped file after its comment header, as written.</summary>
    public IReadOnlyList<string> UnshippedBody { get; }

    /// <summary>The section of the current, untagged version as it was in the shipped file, if there was one.</summary>
    public IReadOnlyList<string>? OpenRelease { get; private set; }
    private IReadOnlyList<string> Preamble { get; }
    private IReadOnlyList<(string Version, IReadOnlyList<string> Lines)> Releases { get; }
    private List<IReadOnlyList<string>> KeptReleases { get; set; }
    private IReadOnlyList<string> UnshippedHeader { get; }

    /// <summary>An untagged version's section is reopened: taken out of the shipped file, keeping its removed rules.</summary>
    public void Open(string version, bool tagged)
    {
        if (tagged) return;
        var open = Releases.Where(z => IsVersion(z.Version, version)).ToList();
        OpenRelease = open.Count == 1 ? open[0].Lines : null;
        KnownRows.AddRange(open.SelectMany(z => AnalyzerReleaseFile.DataRows(z.Lines)));
        CarriedRemovedRows.AddRange(open.SelectMany(z => AnalyzerReleaseFile.RemovedRows(z.Lines)));
        KeptReleases = [.. Releases.Where(z => !IsVersion(z.Version, version)).Select(z => z.Lines)];
    }

    public string RenderShipped(IReadOnlyList<string>? newRelease, string? original) =>
        AnalyzerReleaseFile.RenderShipped(Preamble, newRelease is null ? KeptReleases : [.. KeptReleases, newRelease], original);

    public string RenderUnshipped(IReadOnlyList<string> tables, string? original) => AnalyzerReleaseFile.RenderUnshipped(UnshippedHeader, tables, original);

    public static IReadOnlyList<ReleaseGroup> From(IEnumerable<string> paths, IReadOnlyDictionary<string, string?> originals)
    {
        var groups = new List<ReleaseGroup>();
        foreach (var folder in paths.Select(Path.GetDirectoryName).OfType<string>().Distinct(ApiTracker.PathComparer))
        {
            var shipped = Path.Combine(folder, TrackingFiles.ReleasesShipped);
            var unshipped = Path.Combine(folder, TrackingFiles.ReleasesUnshipped);
            // Both are needed: the analyzer only tracks releases with the pair.
            if (!originals.ContainsKey(shipped) || !originals.ContainsKey(unshipped)) continue;
            groups.Add(new(shipped, unshipped, originals[shipped], originals[unshipped]));
        }

        return groups;
    }

    private static bool IsVersion(string text, string version) =>
        string.Equals(text.TrimStart('v', 'V'), version.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
}
