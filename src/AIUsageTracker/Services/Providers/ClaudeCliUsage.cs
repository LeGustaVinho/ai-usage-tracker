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
        // /usage scans a week of transcripts for activity statistics. We only need plan limits.
        const string getUsage = """{"type":"control_request","request_id":"quota","request":{"subtype":"get_usage","skip_behaviors":true}}""";
        const string legacyUsage = """{"type":"user","message":{"role":"user","content":"/usage"}}""";
        var catalog = await RequestAsync(initialize, "catalog");
        if (Text(catalog.Response, "subtype") != "success")
        {
            writer.Close();
            return null;
        }

        var quota = await RequestAsync(getUsage, "quota");
        bool success = Text(quota.Response, "subtype") == "success";
        var commands = Property(Property(catalog.Response, "response"), "commands");
        // Only fall back to a slash command when the CLI explicitly advertises it as built in.
        bool fallback = Text(quota.Response, "subtype") == "error" && commands.ValueKind == JsonValueKind.Array &&
            commands.EnumerateArray().Any(command => Text(command, "name") == "usage" &&
                Property(command, "builtin").ValueKind == JsonValueKind.True);
        if (fallback) await writer.WriteLineAsync(legacyUsage.AsMemory(), token);
        writer.Close();
        var events = await reader.ReadToEndAsync(token);
        if (success) return catalog.Line + "\n" + quota.Line + "\n" + events;
        return fallback ? catalog.Line + "\n" + events : null;

        async Task<(string? Line, JsonElement Response)> RequestAsync(string request, string id)
        {
            await writer.WriteLineAsync(request.AsMemory(), token);
            await writer.FlushAsync(token);
            while (await reader.ReadLineAsync(token) is { } line)
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var response = Property(doc.RootElement, "response");
                    if (Text(doc.RootElement, "type") == "control_response" && Text(response, "request_id") == id)
                        return (line, response.Clone());
                }
                catch (JsonException) { }
            }
            return default;
        }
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
                var response = Property(root, "response");
                if (Text(root, "type") == "control_response" && Text(response, "request_id") == "quota")
                {
                    var data = Property(response, "response");
                    if (Text(response, "subtype") != "success" ||
                        Property(data, "rate_limits_available").ValueKind == JsonValueKind.False) return null;
                    var rates = Property(data, "rate_limits");
                    if (Property(rates, "limits").ValueKind != JsonValueKind.Array &&
                        Property(rates, "five_hour").ValueKind != JsonValueKind.Object &&
                        Property(rates, "seven_day").ValueKind != JsonValueKind.Object &&
                        Property(rates, "model_scoped").ValueKind != JsonValueKind.Array) return null;
                    limits = rates.GetRawText();
                }
                else if (limits == null && Text(root, "type") == "assistant")
                {
                    var rates = Property(Property(root, "usage_report"), "rate_limits");
                    if (Property(rates, "limits").ValueKind == JsonValueKind.Array)
                        limits = rates.GetRawText();
                }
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
