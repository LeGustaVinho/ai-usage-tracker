using System.IO;
using System.Text.Json;
using AIUsageTracker.Models;

namespace AIUsageTracker.Services.Providers;

internal sealed record ClaudeCliUsage(string LimitsJson, IReadOnlyDictionary<string, string> Models)
{
    internal static async Task<ClaudeCliUsage?> ReadAsync(AppSettings settings, CancellationToken token)
    {
        string? exe = CliProcess.FindClaude();
        if (exe == null) return null;
        var info = ClaudeAuthService.CreateCommand(settings, exe,
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--no-session-persistence", "--strict-mcp-config", "--setting-sources", "", "--tools", "",
            "--settings", """{"disableAllHooks":true}""");
        var output = await CliProcess.RunAsync(info, TimeSpan.FromSeconds(20), token, exchange: RequestReportAsync);
        return Parse(output);
    }

    internal static async Task<string?> RequestReportAsync(StreamReader reader, StreamWriter writer, CancellationToken token)
    {
        const string initialize = """{"type":"control_request","request_id":"catalog","request":{"subtype":"initialize"}}""";
        const string usage = """{"type":"user","message":{"role":"user","content":"/usage"}}""";
        await writer.WriteLineAsync(initialize.AsMemory(), token);
        await writer.FlushAsync(token);
        string? catalog = null;
        while (await reader.ReadLineAsync(token) is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var response = Property(doc.RootElement, "response");
                if (Text(doc.RootElement, "type") != "control_response" || Text(response, "request_id") != "catalog") continue;
                var commands = Property(Property(response, "response"), "commands");
                // Do not risk treating an unknown slash command as an inference prompt.
                if (Text(response, "subtype") == "success" && commands.ValueKind == JsonValueKind.Array &&
                    commands.EnumerateArray().Any(command => Text(command, "name") == "usage" &&
                        Property(command, "builtin").ValueKind == JsonValueKind.True))
                {
                    catalog = line;
                    await writer.WriteLineAsync(usage.AsMemory(), token);
                }
                break;
            }
            catch (JsonException) { }
        }
        writer.Close();
        var events = await reader.ReadToEndAsync(token);
        return catalog == null ? null : catalog + "\n" + events;
    }

    internal static ClaudeCliUsage? Parse(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        string? limits = null;
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (Text(root, "type") == "result" && (Property(root, "is_error").ValueKind == JsonValueKind.True ||
                    Property(root, "num_turns") is { ValueKind: JsonValueKind.Number } turns &&
                    (!turns.TryGetInt32(out int count) || count != 0))) return null;
                if (Text(root, "type") != "assistant") continue;
                var rates = Property(Property(root, "usage_report"), "rate_limits");
                if (Property(rates, "limits").ValueKind == JsonValueKind.Array)
                    limits = rates.GetRawText();
            }
            catch (JsonException) { }
        }
        return limits == null ? null : new(limits, CliModelCatalog.ParseClaude(output));
    }

    private static JsonElement Property(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement element, string key) =>
        Property(element, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
