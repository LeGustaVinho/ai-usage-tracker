using System.Globalization;
using System.IO;
using System.Text.Json;
using AIUsageTracker.Models;

namespace AIUsageTracker.Services.Providers;

public sealed class ClaudeCodeQuotaProvider : IQuotaProvider
{
    private const string Source = "Claude Code CLI (/usage)";
    private static readonly TimeSpan MaxCacheAge = TimeSpan.FromMinutes(10);
    private readonly Func<AppSettings, CancellationToken, Task<ClaudeAuthService.Status>> _readStatus;
    private readonly Func<AppSettings, CancellationToken, Task<ClaudeCliUsage?>> _readUsage;
    private readonly TimeProvider _clock;
    private sealed record Snapshot(string AccountKey, DateTimeOffset Time, ClaudeCliUsage Usage);
    private Snapshot? _last;

    public QuotaProviderType ProviderType => QuotaProviderType.ClaudeCode;
    internal ClaudeAuthService.Status Status { get; private set; } = new(null);

    public ClaudeCodeQuotaProvider() : this(ClaudeAuthService.ReadStatusAsync, ClaudeCliUsage.ReadAsync) { }

    internal ClaudeCodeQuotaProvider(
        Func<AppSettings, CancellationToken, Task<ClaudeAuthService.Status>> readStatus,
        Func<AppSettings, CancellationToken, Task<ClaudeCliUsage?>> readUsage,
        TimeProvider? clock = null)
    {
        _readStatus = readStatus;
        _readUsage = readUsage;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<QuotaItem>> FetchQuotasAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (!settings.EnableClaudeCode) return [];

        Status = await _readStatus(settings, cancellationToken);
        if (Status.AccountKey == null || Status.AccountKey != _last?.AccountKey)
            _last = null;

        var usage = Status.LoggedIn == true ? await _readUsage(settings, cancellationToken) : null;
        var now = _clock.GetUtcNow();
        bool cached = false;
        if (usage != null && Status.AccountKey != null)
        {
            // An explicit empty report also replaces the previous limits.
            _last = new(Status.AccountKey, now, usage);
        }
        else if (usage == null && _last != null && now >= _last.Time && now - _last.Time <= MaxCacheAge)
        {
            usage = _last.Usage;
            cached = true;
        }

        var session = settings.ShowClaudeSessionCostSubtitle && usage != null ? TryGetLatestSessionDetails(settings) : default;
        var items = SynthesizeQuotas(settings, usage?.LimitsJson, session, cached, usage?.Models);
        string reason = Status.LoggedIn switch
        {
            false => "Reconecte o Claude Code",
            null => "Claude Code CLI indisponível",
            true => "Cota não reportada pela CLI"
        };
        return items.Select(item => usage == null || cached && item.ResetTime <= now
            ? item with { IsAvailable = false, UnavailableMessage = reason, ResetTime = null,
                Subtitle = null, UsedPercent = 0, IsCached = false, SourceDetail = Source }
            : item).ToArray();
    }

    private static IEnumerable<JsonElement> Limits(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("limits", out var limits) &&
            limits.ValueKind == JsonValueKind.Array)
            foreach (var limit in limits.EnumerateArray())
                if (limit.ValueKind == JsonValueKind.Object) yield return limit;
    }

    private static bool TryReadUsageWindow(JsonElement root, string key, out double usedPercent, out DateTimeOffset? reset)
    {
        JsonElement window = root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value)
            ? value : default;
        if (TryReadWindowValues(window, "utilization", out usedPercent, out reset)) return true;
        string kind = key == "five_hour" ? "session" : "weekly_all";
        foreach (var limit in Limits(root))
        {
            if (ReadStringProperty(limit, "kind") == kind &&
                (!limit.TryGetProperty("scope", out var scope) || scope.ValueKind == JsonValueKind.Null) &&
                TryReadWindowValues(limit, "percent", out usedPercent, out reset)) return true;
        }
        return false;
    }

    private sealed record ModelWindow(string Key, string Name, double Used, DateTimeOffset? Reset, string? Scope = null)
    {
        public string Family => Key.Split('-')[0];

        public static ModelWindow? FromModel(JsonElement model, double used, DateTimeOffset? reset, string? scope = null)
        {
            string? id = ReadStringProperty(model, "id")?.Trim();
            string? label = ReadStringProperty(model, "display_name")?.Trim();
            if (string.IsNullOrWhiteSpace(label)) label = id;
            if (string.IsNullOrWhiteSpace(label)) return null;
            if (label.StartsWith("Claude ", StringComparison.OrdinalIgnoreCase)) label = label[7..];
            string name = CliModelCatalog.ClaudeName(label);
            string key = (string.IsNullOrWhiteSpace(id) ? name : id).ToLowerInvariant();
            if (key.StartsWith("claude-", StringComparison.Ordinal)) key = key[7..];
            return key.Length == 0 ? null : new(key.Replace(' ', '-'), name, used, reset, scope);
        }
    }

    private static IEnumerable<ModelWindow> ReadModelWindows(JsonElement root)
    {
        var scopedFamilies = new HashSet<string>();
        foreach (var limit in Limits(root))
        {
            if (ReadStringProperty(limit, "kind") != "weekly_scoped" ||
                !limit.TryGetProperty("scope", out var scope) || scope.ValueKind != JsonValueKind.Object ||
                !scope.TryGetProperty("model", out var model) ||
                !TryReadWindowValues(limit, "percent", out var used, out var reset)) continue;

            var entry = ModelWindow.FromModel(model, used, reset, ReadStringProperty(limit, "scope_key"));
            if (entry == null) continue;
            scopedFamilies.Add(entry.Family);
            yield return entry;
        }

        if (root.ValueKind != JsonValueKind.Object) yield break;
        // get_usage can return model buckets even when the server omits the detailed rows.
        if (root.TryGetProperty("model_scoped", out var buckets) && buckets.ValueKind == JsonValueKind.Array)
        {
            var detailedFamilies = new HashSet<string>(scopedFamilies);
            foreach (var bucket in buckets.EnumerateArray())
            {
                if (!TryReadWindowValues(bucket, "utilization", out var used, out var reset)) continue;
                var window = ModelWindow.FromModel(bucket, used, reset);
                if (window == null || detailedFamilies.Contains(window.Family)) continue;
                scopedFamilies.Add(window.Family);
                yield return window;
            }
        }

        foreach (string key in new[] { "opus", "sonnet", "fable" })
        {
            if (!scopedFamilies.Contains(key) && root.TryGetProperty("seven_day_" + key, out var window) &&
                TryReadWindowValues(window, "utilization", out var used, out var reset))
                yield return new(key, CliModelCatalog.ClaudeName(key), used, reset);
        }
    }

    private static string? ReadStringProperty(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;

    private static bool TryReadWindowValues(JsonElement window, string percentKey, out double usedPercent, out DateTimeOffset? reset)
    {
        usedPercent = 0;
        reset = null;
        if (window.ValueKind != JsonValueKind.Object ||
            !window.TryGetProperty(percentKey, out JsonElement utilization) || utilization.ValueKind != JsonValueKind.Number ||
            !utilization.TryGetDouble(out double value) || !double.IsFinite(value) || value < 0 || value > 100)
            return false;

        usedPercent = value;
        if (window.TryGetProperty("resets_at", out JsonElement resetElement) &&
            resetElement.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(resetElement.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed))
            reset = parsed;

        return true;
    }

    internal static List<QuotaItem> SynthesizeQuotas(
        AppSettings settings, string? limitsJson, SessionDetails session = default,
        bool cached = false, IReadOnlyDictionary<string, string>? cliModels = null)
    {
        var items = new List<QuotaItem>();
        JsonElement root = default;
        if (!string.IsNullOrWhiteSpace(limitsJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(limitsJson);
                root = doc.RootElement.Clone();
            }
            catch (JsonException) { }
        }

        string source = cached ? "Cache do Claude Code CLI (/usage)" : Source;
        bool hasSession = TryReadUsageWindow(root, "five_hour", out var sessionUsed, out var sessionReset);
        bool hasWeekly = TryReadUsageWindow(root, "seven_day", out var weeklyUsed, out var weeklyReset);
        bool hasRows = Limits(root).Any();
        if (settings.ShowClaudeSession5h && (hasSession || !hasWeekly && !hasRows))
        {
            string? subtitle = settings.ShowClaudeSessionCostSubtitle ? session.Subtitle : null;
            if (sessionUsed >= 100) subtitle = "Limite de sessão atingido";
            items.Add(Shared("session", "5h", TimeSpan.FromHours(5), hasSession, sessionUsed, sessionReset,
                subtitle ?? "Janela de sessão de 5 horas", 20));
        }
        if (settings.ShowClaudeWeekly7d && (hasWeekly || !hasRows))
        {
            string subtitle = "Limite semanal consolidado";
            if (settings.ShowClaudeSessionCostSubtitle && session.ModelName is { } model)
                subtitle += $" • Último modelo: {model}";
            items.Add(Shared("weekly", "7d", TimeSpan.FromDays(7), hasWeekly, weeklyUsed, weeklyReset, subtitle, 21));
        }

        QuotaItem Shared(string key, string label, TimeSpan duration, bool available, double used,
            DateTimeOffset? reset, string subtitle, int order) => new()
        {
            Id = "claude." + key,
            Provider = QuotaProviderType.ClaudeCode,
            ProviderBadge = "CLAUDE",
            BadgeColorHex = "#D97757",
            Title = $"Claude Code ({label})",
            UsedPercent = used,
            ResetTime = reset,
            WindowDuration = duration,
            Subtitle = cached ? "Última cota conhecida • " + subtitle : subtitle,
            SourceDetail = source,
            CliModels = cliModels?.Values.Distinct().ToArray(),
            IsAvailable = available,
            IsCached = available && cached,
            UnavailableMessage = available ? null : "Cota não reportada pela CLI",
            SortOrder = order
        };

        // Scoped limits describe independent quotas. The catalog only supplies labels.
        var windows = ReadModelWindows(root).ToArray();
        var families = windows.ToLookup(window => window.Family);
        foreach (var group in windows.GroupBy(w => string.IsNullOrWhiteSpace(w.Scope) ? w.Key : w.Scope))
        {
            var window = group.First();
            string family = window.Family;
            string[] names = group.Where(w => Visible(w.Family)).Select(ModelLabel).Distinct().ToArray();
            if (names.Length == 0) continue;
            if (group.Any(w => w.Key != window.Key))
            {
                items.Add(Dedicated("scope." + group.Key, "Cota compartilhada", window) with
                {
                    AssociatedModels = names.Select(name => $"Claude {name}").ToArray()
                });
                continue;
            }

            bool knownFamily = family is "opus" or "sonnet" or "fable";
            string key = knownFamily && families[family].Count() == 1 ? family : "model." + group.Key;
            items.Add(Dedicated(key, names[0], window));
        }

        string ModelLabel(ModelWindow window)
        {
            if (cliModels == null || !window.Name.Equals(window.Family, StringComparison.OrdinalIgnoreCase))
                return window.Name;
            var variants = FamilyModels(window.Name);
            return variants.Length == 1 ? variants[0] : window.Name;
        }

        string[] FamilyModels(string family) => cliModels?.Values.Where(name =>
            name.Equals(family, StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith(family + " ", StringComparison.OrdinalIgnoreCase)).Distinct().ToArray() ?? [];

        foreach (string key in new[] { "opus", "sonnet", "fable" })
        {
            if (!Visible(key) || families.Contains(key) ||
                (key != "fable" && !settings.ShowClaudeDedicatedEvenIfEmpty)) continue;
            items.Add(Dedicated(key, CliModelCatalog.ClaudeName(key), null));
        }
        return items;

        bool Visible(string family) => family switch
        {
            "opus" => settings.ShowClaudeOpus,
            "sonnet" => settings.ShowClaudeSonnet,
            "fable" => settings.ShowClaudeFable,
            _ => true
        };

        QuotaItem Dedicated(string key, string name, ModelWindow? window) => new()
        {
            Id = "claude." + key,
            Provider = QuotaProviderType.ClaudeCode,
            ProviderBadge = "CLAUDE",
            BadgeColorHex = "#D97757",
            Title = $"Claude {name} (7d)",
            UsedPercent = window?.Used ?? 0,
            ResetTime = window?.Reset,
            WindowDuration = TimeSpan.FromDays(7),
            Subtitle = window != null && cached ? "Última cota conhecida" : null,
            SourceDetail = source,
            CliModels = window == null ? null : FamilyModels(window.Name),
            IsAvailable = window != null,
            IsCached = window != null && cached,
            UnavailableMessage = window != null ? null : "Sem cota disponível",
            SortOrder = key switch { "opus" => 22, "sonnet" => 23, "fable" => 24, _ => 25 }
        };
    }

    internal readonly record struct SessionDetails(string? Subtitle, string? ModelName);

    // Optional local context for the subtitle only. Balances and resets always come from /usage.
    internal static SessionDetails TryGetLatestSessionDetails(AppSettings settings)
    {
        try
        {
            var projects = new DirectoryInfo(Path.Combine(settings.GetClaudeConfigDirectory(), "projects"));
            if (!projects.Exists) return default;
            var files = projects.EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                .Where(file => file.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-2))
                .OrderByDescending(file => file.LastWriteTimeUtc).Take(12);
            foreach (var file in files)
            {
                try
                {
                    using var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    const int tailBytes = 1024 * 1024;
                    if (fs.Length > tailBytes) fs.Seek(-tailBytes, SeekOrigin.End);
                    using var reader = new StreamReader(fs);
                    if (fs.Position > 0) reader.ReadLine();
                    string? model = null;
                    string? billedModel = null;
                    double? cost = null;
                    while (reader.ReadLine() is { } line)
                    {
                        if (!line.Contains("\"cost-state\"") && !line.Contains("\"model\"")) continue;
                        try
                        {
                            using var doc = JsonDocument.Parse(line);
                            var root = doc.RootElement;
                            switch (ReadStringProperty(root, "type"))
                            {
                                case "assistant" when root.TryGetProperty("message", out var message) &&
                                    ReadStringProperty(message, "model") is { Length: > 0 } id && !id.StartsWith('<'):
                                    model = CliModelCatalog.ClaudeName(id);
                                    break;
                                case "cost-state":
                                    if (root.TryGetProperty("totalCostUSD", out var usd) && usd.ValueKind == JsonValueKind.Number &&
                                        usd.TryGetDouble(out var amount) && double.IsFinite(amount)) cost = amount;
                                    if (root.TryGetProperty("modelUsage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                                        billedModel = usage.EnumerateObject().Select(prop => CliModelCatalog.ClaudeName(prop.Name)).FirstOrDefault();
                                    break;
                            }
                        }
                        catch (JsonException) { }
                    }
                    model ??= billedModel;
                    if (model != null)
                        return new(cost.HasValue ? FormattableString.Invariant($"Última sessão: USD {cost:F2} • {model}") : model, model);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return default;
    }
}
