namespace Rocket.Surgery.ApiTracking;

/// <summary>What <see cref="ApiTracker" /> works on and how.</summary>
/// <param name="Target">The solution (.sln or .slnx) or project to build.</param>
public sealed record ApiTrackingOptions(FileInfo Target)
{
    /// <summary>
    ///     The <c>major.minor.patch</c> version analyzer rules ship under. When unset it is read from the <c>GitVersion_MajorMinorPatch</c>
    ///     environment variable, or else from <c>dotnet-gitversion</c>.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    ///     Whether <see cref="Version" /> is already released. When unset, a git tag named <c>{Version}</c> or <c>v{Version}</c> means it is.
    ///     A released version's section of <c>AnalyzerReleases.Shipped.md</c> is never changed; new rules stay in the unshipped file.
    /// </summary>
    public bool? IsVersionTagged { get; init; }

    /// <summary>Leave every file as it was and only report which ones would change.</summary>
    public bool VerifyNoChanges { get; init; }

    /// <summary>Extra arguments for <c>dotnet build</c>, such as <c>--configuration Release</c>.</summary>
    public IReadOnlyList<string> BuildArguments { get; init; } = [];

    /// <summary>The <c>dotnet</c> executable.</summary>
    public string Dotnet { get; init; } = "dotnet";

    /// <summary>Where progress and build output on failure are written.</summary>
    public TextWriter Log { get; init; } = TextWriter.Null;
}

/// <summary>What <see cref="ApiTracker" /> did.</summary>
/// <param name="TrackedFiles">Every tracking file found, full paths.</param>
/// <param name="ChangedFiles">The tracking files whose content changed (or, with <see cref="ApiTrackingOptions.VerifyNoChanges" />, would change).</param>
/// <param name="ReleaseVersion">The version analyzer rules were shipped under, when any project tracks analyzer releases.</param>
public sealed record ApiTrackingResult(IReadOnlyList<string> TrackedFiles, IReadOnlyList<string> ChangedFiles, string? ReleaseVersion);

/// <summary>A build or tool the tracker ran failed; nothing was changed.</summary>
public sealed class ApiTrackingException(string message) : Exception(message);
