using System.Text.RegularExpressions;

namespace Rocket.Surgery.ApiTracking;

/// <summary>
///     The release tracking files of Microsoft.CodeAnalysis.Analyzers:
///     https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md
/// </summary>
/// <remarks>
///     The shipped file is a <c>;</c> comment header followed by <c>## Release x.y.z</c> sections; a section, like the unshipped file, holds
///     <c>### New Rules</c>, <c>### Removed Rules</c> and <c>### Changed Rules</c> tables. New and changed rows come from the analyzer
///     (RS2000 / RS2001); removed rows are written by hand, so they are carried over.
/// </remarks>
internal static partial class AnalyzerReleaseFile
{
    public const string ShippedHeader = "; Shipped analyzer releases";
    public const string UnshippedHeader = "; Unshipped analyzer release";
    public const string HelpLink = "; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md";

    private const string ReleasePrefix = "## Release";
    private const string NewRules = "### New Rules";
    private const string RemovedRules = "### Removed Rules";
    private const string ChangedRules = "### Changed Rules";
    private const string NewOrRemovedHeader1 = "Rule ID | Category | Severity | Notes";
    private const string NewOrRemovedHeader2 = "--------|----------|----------|-------";
    private const string ChangedHeader1 = "Rule ID | New Category | New Severity | Old Category | Old Severity | Notes";
    private const string ChangedHeader2 = "--------|--------------|--------------|--------------|--------------|-------";

    /// <summary>The leading <c>;</c> comment lines, or the default ones.</summary>
    public static IReadOnlyList<string> Header(string[] lines, bool shipped)
    {
        var header = lines.TakeWhile(l => l.TrimStart().StartsWith(';')).ToArray();
        return header.Length > 0 ? header : [shipped ? ShippedHeader : UnshippedHeader, HelpLink];
    }

    /// <summary>Splits the shipped file into what comes before the release sections and each section, keyed by its version text.</summary>
    public static (IReadOnlyList<string> Preamble, IReadOnlyList<(string Version, IReadOnlyList<string> Lines)> Releases) ParseShipped(string[] lines)
    {
        var preamble = new List<string>();
        var releases = new List<(string, IReadOnlyList<string>)>();
        List<string>? current = null;
        foreach (var line in lines)
        {
            if (line.StartsWith(ReleasePrefix, StringComparison.OrdinalIgnoreCase))
            {
                current = [line];
                releases.Add((line[ReleasePrefix.Length..].Trim(), current));
            }
            else if (current is null)
            {
                preamble.Add(line);
            }
            else
            {
                current.Add(line);
            }
        }

        return (preamble, releases);
    }

    /// <summary>The data rows of the <c>### Removed Rules</c> tables in <paramref name="lines" />.</summary>
    public static IEnumerable<string> RemovedRows(IEnumerable<string> lines)
    {
        var inRemoved = false;
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("##", StringComparison.Ordinal))
            {
                inRemoved = trimmed.StartsWith(RemovedRules, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inRemoved || !trimmed.Contains('|') || IsTableHeader(trimmed)) continue;
            yield return trimmed;
        }
    }

    /// <summary>Every table data row in <paramref name="lines" />.</summary>
    public static IEnumerable<string> DataRows(IEnumerable<string> lines) =>
        lines.Select(z => z.Trim()).Where(z => z.Contains('|') && !IsTableHeader(z));

    /// <summary>
    ///     <paramref name="entry" />, or the row in <paramref name="knownRows" /> for the same rule with the same values apart from its notes,
    ///     so notes written by hand survive (the analyzer only knows the analyzer's type name).
    /// </summary>
    public static string PreferKnownRow(string entry, IEnumerable<string> knownRows)
    {
        var fields = Cells(entry);
        var compared = fields.Length >= 5 ? 5 : 3;
        if (fields.Length < compared) return entry;
        foreach (var row in knownRows)
        {
            var known = Cells(row);
            if (known.Length == fields.Length && known.AsSpan(0, compared).SequenceEqual(fields.AsSpan(0, compared), StringComparer.OrdinalIgnoreCase))
            {
                return string.Join(" | ", known);
            }
        }

        return entry;
    }

    private static string[] Cells(string row) => [.. row.Trim().Trim('|').Split('|').Select(z => z.Trim())];

    /// <summary>The tables for new / changed rows from the analyzer and removed rows carried over, in the analyzer's own layout.</summary>
    public static IReadOnlyList<string> Tables(IEnumerable<string> entries, IEnumerable<string> removedRows)
    {
        var newRows = new SortedSet<string>(StringComparer.Ordinal);
        var changedRows = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            // "Rule ID | Category | Severity | Notes" or "Rule ID | New Category | New Severity | Old Category | Old Severity | Notes".
            ( entry.Split('|').Length >= 5 ? changedRows : newRows ).Add(entry.Trim());
        }

        var removed = new SortedSet<string>(removedRows, StringComparer.Ordinal);
        var lines = new List<string>();
        Table(NewRules, NewOrRemovedHeader1, NewOrRemovedHeader2, newRows);
        Table(RemovedRules, NewOrRemovedHeader1, NewOrRemovedHeader2, removed);
        Table(ChangedRules, ChangedHeader1, ChangedHeader2, changedRows);
        return lines;

        void Table(string title, string header1, string header2, IReadOnlyCollection<string> rows)
        {
            if (rows.Count == 0) return;
            if (lines.Count > 0) lines.Add("");
            lines.AddRange([title, "", header1, header2, .. rows]);
        }
    }

    public static string RenderShipped(
        IReadOnlyList<string> preamble,
        IEnumerable<IReadOnlyList<string>> releases,
        string? original
    )
    {
        var lines = new List<string>(TrimBlankEnd(preamble));
        foreach (var release in releases)
        {
            lines.Add("");
            lines.AddRange(TrimBlankEnd(release));
        }

        return TrackingFiles.Join(lines, original);
    }

    public static IReadOnlyList<string> Release(string version, IReadOnlyList<string> tables) => [$"{ReleasePrefix} {version}", "", .. tables];

    public static string RenderUnshipped(IReadOnlyList<string> header, IReadOnlyList<string> tables, string? original) =>
        TrackingFiles.Join(tables.Count == 0 ? header : [.. header, "", .. tables], original);

    /// <summary>
    ///     Whether two blocks say the same thing, ignoring blank lines and how a markdown formatter laid out the tables (outer pipes,
    ///     cell padding, separator widths), so a formatted file isn't rewritten into the analyzer's own layout on every run.
    /// </summary>
    public static bool SameContent(IEnumerable<string> left, IEnumerable<string> right) => Normalize(left).SequenceEqual(Normalize(right), StringComparer.Ordinal);

    private static IEnumerable<string> Normalize(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (!trimmed.Contains('|'))
            {
                yield return trimmed;
                continue;
            }

            yield return TableSeparatorRegex().IsMatch(trimmed) ? "---" : string.Join(" | ", Cells(trimmed));
        }
    }

    private static bool IsTableHeader(string line) => TableHeaderRegex().IsMatch(line) || TableSeparatorRegex().IsMatch(line);

    private static IEnumerable<string> TrimBlankEnd(IEnumerable<string> lines)
    {
        var list = lines.ToList();
        while (list.Count > 0 && string.IsNullOrWhiteSpace(list[^1])) list.RemoveAt(list.Count - 1);
        return list;
    }

    [GeneratedRegex(@"^\|?\s*Rule ID\s*\|", RegexOptions.IgnoreCase)]
    private static partial Regex TableHeaderRegex();

    [GeneratedRegex(@"^\|?\s*:?-{3,}")]
    private static partial Regex TableSeparatorRegex();
}
