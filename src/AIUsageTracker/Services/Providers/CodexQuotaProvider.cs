using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AIUsageTracker.Helpers;
using AIUsageTracker.Models;

namespace AIUsageTracker.Services.Providers;

public sealed class CodexQuotaProvider : IQuotaProvider
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(7)
    };

    public QuotaProviderType ProviderType => QuotaProviderType.Codex;

    public async Task<IReadOnlyList<QuotaItem>> FetchQuotasAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (!settings.EnableCodex || (!settings.ShowCodexPrimary && !settings.ShowCodexSecondary))
        {
            return [];
        }

        string home = Path.GetDirectoryName(Path.GetFullPath(settings.GetEffectiveCodexAuthPath()))!;
        var models = CliModelCatalog.ReadCodex(home);

        // 1. Try live OAuth endpoint (wham/usage)
        var liveItems = await TryFetchFromLiveApiAsync(settings, models, cancellationToken);
        if (liveItems != null)
        {
            return liveItems;
        }

        // 2. Fallback to latest local Codex session JSONL log
        var localItems = TryFetchFromLocalSessions(home, models);
        if (localItems.Count > 0)
        {
            return Filter(localItems, settings);
        }

        return new[]
        {
            new QuotaItem
            {
                Id = settings.ShowCodexPrimary ? "codex.primary" : "codex.secondary",
                CliModels = models.Names.Values.ToArray(),
                Provider = QuotaProviderType.Codex,
                ProviderBadge = "CODEX",
                BadgeColorHex = "#10A37F",
                Title = "ChatGPT / Codex",
                UsedPercent = 0,
                IsAvailable = false,
                Subtitle = "Credenciais ou sessão não encontradas (~/.codex)",
                SortOrder = 10
            }
        };
    }

    private static async Task<IReadOnlyList<QuotaItem>?> TryFetchFromLiveApiAsync(AppSettings settings,
        CliModelCatalog.CodexModels models, CancellationToken cancellationToken)
    {
        try
        {
            string authPath = settings.GetEffectiveCodexAuthPath();
            if (!File.Exists(authPath))
            {
                return null;
            }

            string authJson = await File.ReadAllTextAsync(authPath, cancellationToken);
            using JsonDocument authDoc = JsonDocument.Parse(authJson);

            if (!authDoc.RootElement.TryGetProperty("tokens", out JsonElement tokensEl) ||
                !tokensEl.TryGetProperty("access_token", out JsonElement accessTokenEl))
            {
                return null;
            }

            string? accessToken = accessTokenEl.GetString();
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                return null;
            }

            string? accountId = tokensEl.TryGetProperty("account_id", out JsonElement accEl)
                ? accEl.GetString()
                : null;

            using var request = new HttpRequestMessage(HttpMethod.Get, "https://chatgpt.com/backend-api/wham/usage");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.UserAgent.ParseAdd("codex-cli/1.0");
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", accountId);
            }

            using HttpResponseMessage response = await Http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;

            // A valid live response can have only hidden windows. Never replace it with stale sessions.
            var available = ParseLimits(root, models);
            return available.Count == 0 ? null : Filter(available, settings);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyList<QuotaItem> Filter(IReadOnlyList<QuotaItem> items, AppSettings settings) =>
        items.Where(item => item.Id == "codex.primary" ? settings.ShowCodexPrimary : settings.ShowCodexSecondary).ToArray();

    internal static IReadOnlyList<QuotaItem> ParseLimits(JsonElement root,
        CliModelCatalog.CodexModels models, bool local = false, string? sessionModel = null)
    {
        if (root.ValueKind != JsonValueKind.Object) return [];
        JsonElement limits = root;
        if (!local && (!root.TryGetProperty("rate_limit", out limits) || limits.ValueKind != JsonValueKind.Object))
            return [];
        if (local && root.TryGetProperty("limit_id", out var limitId) &&
            limitId.ValueKind == JsonValueKind.String && limitId.GetString() != "codex") return [];

        string? plan = root.TryGetProperty("plan_type", out var planEl) && planEl.ValueKind == JsonValueKind.String
            ? planEl.GetString() : null;
        string? model = models.Display(sessionModel ?? models.Configured);
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(plan)) notes.Add($"Plano: {plan}");
        if (model != null) notes.Add(sessionModel == null ? $"Configurado: {model}" : $"Sessão: {model}");
        if (local) notes.Add("Cache de sessão local");
        var items = new List<QuotaItem>();
        AddWindow("primary", 10);
        AddWindow("secondary", 11);
        return items;

        void AddWindow(string key, int order)
        {
            if (!limits.TryGetProperty(local ? key : key + "_window", out var window) ||
                window.ValueKind != JsonValueKind.Object ||
                !window.TryGetProperty("used_percent", out var used) || used.ValueKind != JsonValueKind.Number ||
                !used.TryGetDouble(out double percent) || !double.IsFinite(percent) || percent is < 0 or > 100)
                return;

            int? seconds = window.TryGetProperty(local ? "window_minutes" : "limit_window_seconds", out var duration) &&
                duration.ValueKind == JsonValueKind.Number && duration.TryGetInt32(out int size) &&
                size > 0 && (!local || size <= int.MaxValue / 60) ? size * (local ? 60 : 1) : null;
            DateTimeOffset? reset = window.TryGetProperty(local ? "resets_at" : "reset_at", out var at) &&
                at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out long unix) && unix is > 0 and <= 253402300799
                ? DateTimeOffset.FromUnixTimeSeconds(unix) : null;
            if (local && reset <= DateTimeOffset.UtcNow) return;

            string subtitle = string.Join(" • ", notes);
            if (key == "primary" && root.TryGetProperty("rate_limit_reset_credits", out var credits) &&
                credits.ValueKind == JsonValueKind.Object && credits.TryGetProperty("available_count", out var available) &&
                available.ValueKind == JsonValueKind.Number && available.TryGetInt32(out int count) && count > 0)
                subtitle += $" • {count} reset extra";

            string tag = TimeFormatHelper.FormatWindowDuration(seconds);
            items.Add(new QuotaItem
            {
                Id = "codex." + key,
                Provider = QuotaProviderType.Codex,
                ProviderBadge = "CODEX",
                BadgeColorHex = "#10A37F",
                Title = string.IsNullOrEmpty(tag) ? "ChatGPT / Codex" : $"ChatGPT / Codex ({tag})",
                UsedPercent = percent,
                WindowDuration = seconds.HasValue ? TimeSpan.FromSeconds(seconds.Value) : null,
                AllowWindowDurationInference = false,
                ResetTime = reset,
                IsCached = local,
                Subtitle = subtitle,
                CliModels = models.Names.Values.ToArray(),
                SourceDetail = local ? "Codex CLI (JSONL)" : "ChatGPT OAuth API (wham/usage)",
                SortOrder = order
            });
        }
    }

    private static IReadOnlyList<QuotaItem> TryFetchFromLocalSessions(string home,
        CliModelCatalog.CodexModels models)
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(home, "sessions"));
            if (!dir.Exists) return [];
            foreach (var file in dir.EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                         .OrderByDescending(f => f.LastWriteTimeUtc).Take(5))
            {
                try
                {
                    var parsed = ParseSessionFile(file.FullName, models);
                    if (parsed.Count > 0) return parsed;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [];
    }

    private static IReadOnlyList<QuotaItem> ParseSessionFile(string path,
        CliModelCatalog.CodexModels models)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        const int tailBytes = 2 * 1024 * 1024;
        if (fs.Length > tailBytes) fs.Seek(-tailBytes, SeekOrigin.End);
        using var reader = new StreamReader(fs);
        if (fs.Position > 0) reader.ReadLine();
        string? sessionModel = null;
        IReadOnlyList<QuotaItem> last = [];
        while (reader.ReadLine() is { } line)
        {
            if (!line.Contains("\"rate_limits\"") && !line.Contains("\"turn_context\"")) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("payload", out var payload) ||
                    payload.ValueKind != JsonValueKind.Object) continue;
                if (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.ValueEquals("turn_context") &&
                    payload.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String)
                    sessionModel = model.GetString();
                if (!payload.TryGetProperty("rate_limits", out var limits)) continue;
                var parsed = ParseLimits(limits, models, local: true, sessionModel);
                if (parsed.Count > 0) last = parsed;
            }
            catch (JsonException) { } // A running CLI can still be writing the last event.
        }
        return last;
    }
}
