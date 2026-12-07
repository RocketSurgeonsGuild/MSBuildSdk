namespace Rocket.Surgery.ApiTracking.Tests;

public class ApiTrackingFileTests
{
    [Test]
    public async Task A_sarif_log_that_is_not_valid_json_fails_with_an_error_naming_it()
    {
        // What two compilations writing one log at once left behind: a property name cut off by the other's output.
        var path = Path.Combine(Path.GetTempPath(), $"api-tracking-{Guid.NewGuid():N}.sarif");
        await File.WriteAllTextAsync(path, """{ "runs": [ { "results": [ { "ruleId"s": "RS0016" } ] } ] }""");
        try
        {
            var exception = await Assert.That(() => SarifLog.Read(path)).Throws<ApiTrackingException>();

            await Assert.That(exception!.Message).Contains(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task Api_files_list_each_entry_once_in_the_code_fix_order_under_the_nullable_header()
    {
        var content = ApiFile.Render(["b.Z", "B.a", "a.Y", "B.a", "~A.x"], "#nullable enable\r\nold\r\n");

        await Assert.That(content).IsEqualTo("#nullable enable\r\na.Y\r\nB.a\r\nb.Z\r\n~A.x\r\n");
    }

    [Test]
    public async Task Release_tables_split_new_and_changed_rules_and_keep_removed_ones()
    {
        var tables = AnalyzerReleaseFile.Tables(
            ["RS2 | Usage | Warning | Analyzer", "RS1 | Design | Error | Analyzer", "RS3 | Usage | Info | Usage | Warning | Analyzer"],
            ["RS9 | Usage | Warning | Analyzer"]
        );

        await Assert.That(string.Join('\n', tables)).IsEqualTo(
            """
            ### New Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            RS1 | Design | Error | Analyzer
            RS2 | Usage | Warning | Analyzer

            ### Removed Rules

            Rule ID | Category | Severity | Notes
            --------|----------|----------|-------
            RS9 | Usage | Warning | Analyzer

            ### Changed Rules

            Rule ID | New Category | New Severity | Old Category | Old Severity | Notes
            --------|--------------|--------------|--------------|--------------|-------
            RS3 | Usage | Info | Usage | Warning | Analyzer
            """.ReplaceLineEndings("\n")
        );
    }

    [Test]
    public async Task Removed_rules_are_read_from_their_table_only()
    {
        string[] lines =
        [
            "### New Rules", "", "| Rule ID | Category | Severity | Notes |", "| --- | --- | --- | --- |", "| RS1 | Usage | Warning | A |",
            "", "### Removed Rules", "", "| Rule ID | Category | Severity | Notes |", "| ------- | -------- | -------- | ----- |", "| RS9 | Usage | Warning | A |",
        ];

        await Assert.That(AnalyzerReleaseFile.RemovedRows(lines).ToArray()).IsEquivalentTo(["| RS9 | Usage | Warning | A |"]);
    }

    [Test]
    public async Task A_formatted_table_is_the_same_content_as_the_analyzer_layout()
    {
        string[] analyzer = ["## Release 1.1.0", "", "### New Rules", "", "Rule ID | Category | Severity | Notes", "--------|----------|----------|-------", "RS1 | Usage | Warning | A"];
        string[] formatted = ["## Release 1.1.0", "", "### New Rules", "", "| Rule ID | Category | Severity | Notes |", "| ------- | -------- | -------- | ----- |", "| RS1     | Usage    | Warning  | A     |", ""];
        string[] different = [.. formatted[..^2], "| RS2     | Usage    | Warning  | A     |"];

        await Assert.That(AnalyzerReleaseFile.SameContent(analyzer, formatted)).IsTrue();
        await Assert.That(AnalyzerReleaseFile.SameContent(analyzer, different)).IsFalse();
    }

    [Test]
    public async Task Shipped_file_splits_into_its_preamble_and_releases()
    {
        var (preamble, releases) = AnalyzerReleaseFile.ParseShipped(
            TrackingFiles.ReadLines("; Shipped analyzer releases\n\n## Release 1.0.0\n\n### New Rules\n\n## Release 1.1.0\n")
        );

        await Assert.That(preamble.ToArray()).IsEquivalentTo(["; Shipped analyzer releases", ""]);
        await Assert.That(releases.Select(z => z.Version).ToArray()).IsEquivalentTo(["1.0.0", "1.1.0"]);
        await Assert.That(releases[0].Lines.ToArray()).IsEquivalentTo(["## Release 1.0.0", "", "### New Rules", ""]);
    }

    [Test]
    public async Task Hand_written_notes_survive_when_the_rule_is_unchanged()
    {
        string[] known = ["RS1 | Usage | Warning | RS1: what the rule is for", "RS2 | Usage | Warning | RS2 notes"];

        await Assert.That(AnalyzerReleaseFile.PreferKnownRow("RS1 | Usage | Warning | DemoAnalyzer", known)).IsEqualTo("RS1 | Usage | Warning | RS1: what the rule is for");
        // The severity changed, so the analyzer's row wins.
        await Assert.That(AnalyzerReleaseFile.PreferKnownRow("RS2 | Usage | Error | DemoAnalyzer", known)).IsEqualTo("RS2 | Usage | Error | DemoAnalyzer");
    }
}
