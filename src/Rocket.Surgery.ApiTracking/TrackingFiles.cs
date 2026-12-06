using System.Text;

namespace Rocket.Surgery.ApiTracking;

/// <summary>Reading and writing tracking files, keeping the line endings a file already uses.</summary>
internal static class TrackingFiles
{
    public const string PublicApiShipped = "PublicAPI.Shipped.txt";
    public const string PublicApiUnshipped = "PublicAPI.Unshipped.txt";
    public const string InternalApiShipped = "InternalAPI.Shipped.txt";
    public const string InternalApiUnshipped = "InternalAPI.Unshipped.txt";
    public const string ReleasesShipped = "AnalyzerReleases.Shipped.md";
    public const string ReleasesUnshipped = "AnalyzerReleases.Unshipped.md";

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static string[] ReadLines(string? content) =>
        content is null ? [] : content.Replace("\r\n", "\n", StringComparison.Ordinal).TrimStart('﻿').Split('\n');

    public static string Join(IEnumerable<string> lines, string? original)
    {
        var newLine = original?.Contains("\r\n", StringComparison.Ordinal) == true ? "\r\n" : "\n";
        var text = string.Join(newLine, lines).TrimEnd('\r', '\n');
        return text + newLine;
    }

    public static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Utf8NoBom);
    }
}

/// <summary>
///     <c>PublicAPI.*.txt</c> / <c>InternalAPI.*.txt</c>: a <c>#nullable enable</c> header, then one declared symbol per line, in the
///     order the analyzer's code fix keeps (case-insensitive first, then ordinal).
/// </summary>
internal static class ApiFile
{
    public const string NullableEnable = "#nullable enable";

    public static readonly IComparer<string> Order = Comparer<string>.Create(
        (x, y) =>
        {
            var result = StringComparer.OrdinalIgnoreCase.Compare(x, y);
            return result != 0 ? result : StringComparer.Ordinal.Compare(x, y);
        }
    );

    public static string Render(IEnumerable<string> entries, string? original) =>
        TrackingFiles.Join([NullableEnable, .. entries.Distinct(StringComparer.Ordinal).Order(Order)], original);
}
