using System.Text.Json;

namespace Rocket.Surgery.ApiTracking;

/// <summary>A diagnostic from a compiler SARIF 2.1 log, with the custom properties the analyzer attached.</summary>
internal sealed record SarifResult(string RuleId, IReadOnlyDictionary<string, string> Properties);

internal static class SarifLog
{
    /// <summary>The unsuppressed results of every run in the log.</summary>
    /// <exception cref="ApiTrackingException">The log isn't valid JSON.</exception>
    public static IReadOnlyList<SarifResult> Read(string path)
    {
        using var stream = File.OpenRead(path);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(stream);
        }
        catch (JsonException ex)
        {
            throw new ApiTrackingException(
                $"The compiler's SARIF log {path} isn't valid JSON ({ex.Message}), so the API it reports can't be read; no tracking file was changed."
            );
        }

        using var _ = document;
        var results = new List<SarifResult>();
        if (!document.RootElement.TryGetProperty("runs", out var runs)) return results;

        foreach (var run in runs.EnumerateArray())
        {
            if (!run.TryGetProperty("results", out var runResults)) continue;
            foreach (var result in runResults.EnumerateArray())
            {
                // [SuppressMessage] / #pragma: the author chose to keep the symbol out of the tracked API.
                if (result.TryGetProperty("suppressions", out var suppressions) && suppressions.GetArrayLength() > 0) continue;
                if (!result.TryGetProperty("ruleId", out var ruleId) || ruleId.GetString() is not { } id) continue;

                var properties = new Dictionary<string, string>(StringComparer.Ordinal);
                if (result.TryGetProperty("properties", out var bag) && bag.TryGetProperty("customProperties", out var custom))
                {
                    foreach (var property in custom.EnumerateObject())
                    {
                        if (property.Value.ValueKind == JsonValueKind.String)
                        {
                            properties[property.Name] = property.Value.GetString()!;
                        }
                    }
                }

                results.Add(new(id, properties));
            }
        }

        return results;
    }
}
