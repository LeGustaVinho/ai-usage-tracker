using System.Text.Json;
using AIUsageTracker.Models;
using AIUsageTracker.Services.Providers;
using AIUsageTracker.ViewModels;

namespace AIUsageTracker.Tests;

public class CliUsageTests
{
    private const string Groups = """
        {"status":"SUCCESS","command":{"name":"usage","data":{"groups":[
          {"name":"Gemini Models","description":"Models within this group: Gemini Neon, Gemini Carbon, Gemini Helium, Gemini Hydrogen, Orchestrator (Neon), Orchestrator (Carbon)",
           "buckets":[{"id":"gemini-weekly","remaining_fraction":0.24},{"id":"gemini-5h","remaining_fraction":1}]},
          {"name":"Claude and GPT models","description":"Models within this group: Claude Opus 7.2, Claude Sonnet 7.1",
           "buckets":[{"id":"3p-weekly","remaining_fraction":0.24},{"id":"3p-5h","remaining_fraction":0.85}]}
        ]}}}
        """;

    [Fact]
    public void SharedWindowsStayTogetherAcrossVersionsAndEffortLevels()
    {
        const string catalog = """
            gemini-4-neon-high	Gemini Neon (High)
            gemini-4-carbon-medium	Gemini Carbon (Medium)
            gemini-helium-xhigh	Gemini Helium (XHigh)
            gemini-helium-high	Gemini Helium (High)
            gemini-4-hydrogen-low	Gemini Hydrogen (Low)
            claude-opus-7-2-low	Claude Opus 7.2 (Low)
            claude-sonnet-7-1-high	Claude Sonnet 7.1 (High)
            """;
        var settings = new AppSettings { GroupAntigravityEffortLevels = false };
        var items = AntigravityQuotaProvider.ParseCliQuotaResponse(Groups, settings, catalog);
        Assert.Equal(4, items.Count);
        Assert.All(items, item => Assert.True(item.IsAvailable));
        var cards = QuotaCardViewModel.Group(items.Select(item => new QuotaBarViewModel(item, settings)), new HashSet<string>());
        Assert.Equal(2, cards.Count);
        var gemini = Assert.Single(cards, c => c.Quota.Id == "agy.gemini_weekly");
        var thirdParty = Assert.Single(cards, c => c.Quota.Id == "agy.3p");
        Assert.Equal(76, gemini.Quota.UsedPercent, 6);
        Assert.Equal(76, thirdParty.Quota.UsedPercent, 6);
        Assert.Equal(0, Assert.Single(gemini.SessionQuotas).UsedPercent);
        Assert.Equal(15, Assert.Single(thirdParty.SessionQuotas).UsedPercent, 6);
        Assert.Equal("Gemini Neon · Gemini Carbon · Gemini Helium · Gemini Hydrogen · Orchestrator (Neon) · Orchestrator (Carbon)",
            gemini.Quota.Subtitle);
        Assert.Equal("Claude Opus 7.2 · Claude Sonnet 7.1", thirdParty.Quota.Subtitle);
    }

    [Fact]
    public void HidingOneMemberKeepsBothSharedReadings()
    {
        var settings = new AppSettings { ShowAntigravityClaudeOpus = false, ShowAntigravityCarbon = false };
        var items = AntigravityQuotaProvider.ParseCliQuotaResponse(Groups, settings);
        Assert.Equal(4, items.Count);
        Assert.All(items.Where(i => i.Id.StartsWith("agy.3p")), item =>
            Assert.Equal(new[] { "Claude Sonnet 7.1" }, item.AssociatedModels));
        Assert.All(items, item => Assert.DoesNotContain("Gemini Carbon", item.AssociatedModels!));
        settings.ShowAntigravityClaudeSonnet = false;
        Assert.Equal(2, AntigravityQuotaProvider.ParseCliQuotaResponse(Groups, settings).Count);
    }

    [Fact]
    public void FutureGeminiModelsComeFromTheCatalogWhenTheGroupHasNoLabels()
    {
        const string quota = """
            {"command":{"data":{"groups":[{"buckets":[{"id":"gemini-weekly","remaining_fraction":0.3}]}]}}}
            """;
        const string catalog = "gemini-9-new-high\tGemini 9 New (High)\ngemini-9-new-low\tGemini 9 New (Low)";
        var weekly = Assert.Single(AntigravityQuotaProvider.ParseCliQuotaResponse(quota, new(), catalog));
        Assert.Equal(new[] { "Gemini 9 New" }, weekly.AssociatedModels);
    }

    [Fact]
    public void ClaudeUsesCatalogLabelsWithoutMakingPerModelQuotas()
    {
        var catalog = CliModelCatalog.ParseClaude("""
            not json
            {"type":"control_response","response":{"subtype":"success","response":{"models":[{"value":"default","displayName":"Default"},{"value":"future","displayName":"Future","description":"Future 8.2 · Example"},{"value":"fable","displayName":"Fable","description":"Fable 6.7 · Example"}]}}}
            """);
        const string api = """
            {"five_hour":null,"limits":[{"kind":"weekly_all","percent":52},
             {"kind":"weekly_scoped","percent":13,"scope":{"model":{"display_name":"Fable"}}}]}
            """;
        var items = ClaudeCodeQuotaProvider.SynthesizeQuotas(new(), api,
            new(null, "Future 8.2"), cliModels: catalog);
        Assert.Equal(2, items.Count);
        var weekly = Assert.Single(items, i => i.Id == "claude.weekly");
        Assert.Equal(52, weekly.UsedPercent);
        Assert.Equal(new[] { "Future 8.2", "Fable 6.7" }, weekly.CliModels);
        Assert.Contains("Future 8.2", weekly.Subtitle);
        var fable = Assert.Single(items, i => i.Id == "claude.fable");
        Assert.Equal("Claude Fable 6.7 (7d)", fable.Title);
        Assert.Equal(13, fable.UsedPercent);
    }

    [Fact]
    public void ClaudeScopedQuotasOverrideLegacyDuplicatesAndRespectVisibility()
    {
        const string api = """
            {"seven_day_opus":{"utilization":90},"limits":[
             {"kind":"session","percent":12},{"kind":"weekly_all","percent":60},
             {"kind":"weekly_scoped","percent":31,"scope":{"model":{"id":"claude-opus-7-4"}}},
             {"kind":"weekly_scoped","percent":20,"scope":{"model":{"display_name":"Claude Future 7.3"}}}]}
            """;
        var settings = new AppSettings { ShowClaudeFable = false };
        var items = ClaudeCodeQuotaProvider.SynthesizeQuotas(settings, api, cached: true);
        Assert.Equal(4, items.Count);
        Assert.All(items, i => Assert.True(i.IsCached));
        var sessionQuota = Assert.Single(items, i => i.Id == "claude.session");
        Assert.Equal(12, sessionQuota.UsedPercent);
        Assert.DoesNotContain("atingido", sessionQuota.Subtitle);
        Assert.Equal(31, Assert.Single(items, i => i.Id == "claude.opus").UsedPercent);
        Assert.Equal(20, Assert.Single(items, i => i.Title == "Claude Future 7.3 (7d)").UsedPercent);
        settings.ShowClaudeOpus = false;
        Assert.DoesNotContain(ClaudeCodeQuotaProvider.SynthesizeQuotas(settings, api),
            i => i.Title.Contains("Opus"));
    }

    [Fact]
    public void ClaudeGroupsByReportedScopeEvenWhenOneMemberIsHidden()
    {
        const string api = """
            {"seven_day":{"utilization":30},"limits":[
             {"kind":"weekly_scoped","scope_key":"shared","percent":40,"scope":{"model":{"display_name":"Opus"}}},
             {"kind":"weekly_scoped","scope_key":"shared","percent":40,"scope":{"model":{"display_name":"Sonnet"}}},
             {"kind":"weekly_scoped","scope_key":"fable","percent":40,"scope":{"model":{"display_name":"Fable"}}}]}
            """;
        var settings = new AppSettings();
        QuotaItem Shared()
        {
            var items = ClaudeCodeQuotaProvider.SynthesizeQuotas(settings, api);
            Assert.Equal(3, items.Count);
            return Assert.Single(items, i => i.Id == "claude.scope.shared");
        }
        Assert.Equal(new[] { "Claude Opus", "Claude Sonnet" }, Shared().AssociatedModels);
        settings.ShowClaudeOpus = false;
        Assert.Equal(new[] { "Claude Sonnet" }, Shared().AssociatedModels);
    }

    [Fact]
    public void ClaudeReadsTheLatestActualAssistantModelFromTheConfiguredDirectory()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var settings = new AppSettings { CustomClaudeCredentialsPath = Path.Combine(dir.FullName, ".credentials.json") };
            var projects = dir.CreateSubdirectory("projects");
            File.WriteAllText(Path.Combine(projects.FullName, "session.jsonl"), """
                {"type":"assistant","message":{"model":"claude-opus-4-6"}}
                {"type":"assistant","message":{"model":"claude-future-8-3-20261101"}}
                {"type":"assistant","message":{"model":"<synthetic>"}}
                """);
            Assert.Equal("Future 8.3", ClaudeCodeQuotaProvider.TryGetLatestSessionDetails(settings).ModelName);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task CodexOfflineReadsBothWindowsFromTheLastValidCliEvent()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "config.toml"), "model = 'configured'\n[other]\nmodel = 'other'");
            File.WriteAllText(Path.Combine(dir.FullName, "models_cache.json"), """
                {"models":[{"slug":"future","display_name":"Future Model","visibility":"list"},
                           {"slug":"internal","visibility":"hide"}]}
                """);
            var models = CliModelCatalog.ReadCodex(dir.FullName);
            Assert.Equal("configured", models.Configured);
            Assert.Equal("Future Model", Assert.Single(models.Names).Value);
            var sessions = dir.CreateSubdirectory("sessions");
            File.WriteAllText(Path.Combine(sessions.FullName, "one.jsonl"), """
                {"type":"turn_context","payload":{"model":"future"}}
                {"payload":{"rate_limits":{"limit_id":"codex","primary":{"used_percent":10,"window_minutes":300},"secondary":{"used_percent":61,"window_minutes":10080}}}}
                {"payload":{"rate_limits":{"limit_id":"other","primary":{"used_percent":96}}}}
                {"payload":{"rate_limits":null}}
                {"payload":{"rate_limits":
                """);
            var settings = new AppSettings { CustomCodexAuthPath = Path.Combine(dir.FullName, "auth.json") };
            var provider = new CodexQuotaProvider();
            var items = await provider.FetchQuotasAsync(settings);
            Assert.Equal(2, items.Count);
            Assert.All(items, i => { Assert.True(i.IsCached); Assert.Contains("Future Model", i.Subtitle); });
            Assert.Equal(TimeSpan.FromHours(5), items[0].WindowDuration);
            Assert.Equal(TimeSpan.FromDays(7), items[1].WindowDuration);
            settings.ShowCodexPrimary = false;
            Assert.Equal(61, Assert.Single(await provider.FetchQuotasAsync(settings)).UsedPercent);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void CodexSkipsInvalidWindowsAndDoesNotGuessTheDuration()
    {
        using var doc = JsonDocument.Parse("""
            {"rate_limit":{"primary_window":{"used_percent":null},"secondary_window":{"used_percent":0}}}
            """);
        var item = Assert.Single(CodexQuotaProvider.ParseLimits(doc.RootElement, new("next", [])));
        Assert.Equal("codex.secondary", item.Id);
        Assert.Equal(0, item.UsedPercent);
        Assert.Contains("next", item.Subtitle);
        Assert.Null(item.WindowDuration);
        Assert.False(item.AllowWindowDurationInference);
    }
}
