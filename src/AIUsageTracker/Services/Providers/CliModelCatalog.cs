using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIUsageTracker.Services.Providers;

internal static class CliModelCatalog
{
    internal sealed record CodexModels(string? Configured, Dictionary<string, string> Names)
    {
        public string? Display(string? slug) => slug == null ? null : Names.GetValueOrDefault(slug, slug);
    }

    internal static CodexModels ReadCodex(string home)
    {
        string? configured = null;
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(home, "config.toml")))
            {
                if (line.TrimStart().StartsWith('[')) break;
                var match = Regex.Match(line, """^\s*model\s*=\s*["']([^"']+)["']""");
                if (match.Success) { configured = match.Groups[1].Value; break; }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        try
        {
            using var stream = File.OpenRead(Path.Combine(home, "models_cache.json"));
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var model in models.EnumerateArray())
                {
                    if (Text(model, "slug") is not { } slug || Text(model, "visibility") is "hide" or "hidden")
                        continue;
                    names[slug] = Text(model, "display_name") ?? slug;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new(configured, names);
    }

    internal static Dictionary<string, string> ParseClaude(string output)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (Text(root, "type") != "control_response" || !root.TryGetProperty("response", out var result) ||
                    Text(result, "subtype") != "success" || !result.TryGetProperty("response", out var data) ||
                    data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("models", out var models) ||
                    models.ValueKind != JsonValueKind.Array) continue;

                foreach (var model in models.EnumerateArray())
                {
                    if (Text(model, "value") is not { } alias || alias == "default") continue;
                    string label = Text(model, "displayName") ?? alias;
                    string? description = Text(model, "description")?.Split('·')[0].Trim();
                    names[alias] = description?.StartsWith(label + " ", StringComparison.OrdinalIgnoreCase) == true &&
                        Regex.IsMatch(description, @"\d$") ? description : label;
                }
            }
            catch (JsonException) { }
        }
        return names;
    }

    private static string? Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;

    internal static string ClaudeName(string id)
    {
        string name = Regex.Replace(id, @"^claude-|-\d{8}$", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"(?<=\d)-(?=\d)", ".").Replace('-', ' ');
        if (name.Length == 0) return id;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }
}
