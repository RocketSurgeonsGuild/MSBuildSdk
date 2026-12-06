using System.CommandLine;
using Rocket.Surgery.ApiTracking;

var targetArgument = new Argument<FileInfo?>("solution")
{
    Arity = ArgumentArity.ZeroOrOne,
    Description = "The solution (.sln or .slnx) or project to build. Defaults to the only solution in the current directory.",
};
var versionOption = new Option<string?>("--release-version")
{
    Description = "The major.minor.patch version analyzer rules ship under. Defaults to GitVersion_MajorMinorPatch, or dotnet-gitversion.",
};
var taggedOption = new Option<bool?>("--release-tagged")
{
    Description = "Whether the version is already released. Defaults to whether a git tag {version} or v{version} exists.",
};
var verifyOption = new Option<bool>("--verify-no-changes")
{
    Description = "Change nothing; exit with 1 when a tracking file is out of date.",
};
var buildArgumentsOption = new Option<string[]>("--build-arg")
{
    Description = "An extra argument for dotnet build (repeatable), such as --build-arg=-c --build-arg=Release.",
    AllowMultipleArgumentsPerToken = true,
};

var rootCommand = new RootCommand(
    "Creates, fills and ships the PublicAPI/InternalAPI.*.txt and AnalyzerReleases.*.md files of every project that references the analyzer reading them."
)
{
    targetArgument,
    versionOption,
    taggedOption,
    verifyOption,
    buildArgumentsOption,
};

rootCommand.SetAction(
    async (parseResult, cancellationToken) =>
    {
        var target = parseResult.GetValue(targetArgument) ?? FindSolution();
        if (target is null)
        {
            await Console.Error.WriteLineAsync("No solution given, and the current directory doesn't have exactly one .sln or .slnx.").ConfigureAwait(false);
            return 2;
        }

        try
        {
            var result = await ApiTracker.RunAsync(
                                              new(target)
                                              {
                                                  Version = parseResult.GetValue(versionOption),
                                                  IsVersionTagged = parseResult.GetValue(taggedOption),
                                                  VerifyNoChanges = parseResult.GetValue(verifyOption),
                                                  BuildArguments = parseResult.GetValue(buildArgumentsOption) ?? [],
                                                  Log = Console.Out,
                                              },
                                              cancellationToken
                                          )
                                         .ConfigureAwait(false);
            return parseResult.GetValue(verifyOption) && result.ChangedFiles.Count > 0 ? 1 : 0;
        }
        catch (ApiTrackingException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }
    }
);

return await rootCommand.Parse(args).InvokeAsync().ConfigureAwait(false);

static FileInfo? FindSolution()
{
    var solutions = Directory.EnumerateFiles(Environment.CurrentDirectory, "*.sln")
                             .Concat(Directory.EnumerateFiles(Environment.CurrentDirectory, "*.slnx"))
                             .ToArray();
    return solutions.Length == 1 ? new FileInfo(solutions[0]) : null;
}
