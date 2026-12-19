using System.Text;
using AIUsageTracker.Models;
using AIUsageTracker.Services;
using AIUsageTracker.Services.Providers;

namespace AIUsageTracker.Tests;

public class ClaudeCliUsageTests
{
    private const string Catalog = """
        {"type":"control_response","response":{"request_id":"catalog","subtype":"success","response":{"commands":[{"name":"usage","builtin":true}],"models":[{"value":"claude-fable-5-2","displayName":"Fable 5.2"},{"value":"fable","displayName":"Fable 5.1"}]}}}
        """;
    private const string Report = """
        {"type":"system","subtype":"init"}
        {"type":"assistant","usage_report":{"session":{"total_cost_usd":0},"rate_limits":{"limits":[{"kind":"weekly_all","percent":53,"resets_at":"2030-12-20T17:00:00Z","scope":null},{"kind":"weekly_scoped","percent":13,"resets_at":"2030-12-20T17:00:00Z","scope":{"model":{"display_name":"Fable"}},"is_active":false}]}}}
        {"type":"result","subtype":"success","is_error":false,"num_turns":0}
        """;
    private static readonly AppSettings Settings = new() { ShowClaudeSessionCostSubtitle = false };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendsOnlyTheBuiltinUsageCommand(bool builtin)
    {
        string response = (builtin ? Catalog : Catalog.Replace("true", "false")) + "\n" + Report;
        using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(response)));
        using var written = new MemoryStream();
        var writer = new StreamWriter(written, new UTF8Encoding(false), leaveOpen: true);
        var output = await ClaudeCliUsage.RequestReportAsync(reader, writer, CancellationToken.None);
        string requests = Encoding.UTF8.GetString(written.ToArray());
        Assert.Contains("initialize", requests);
        Assert.Equal(builtin, requests.Contains("\"/usage\""));
        Assert.Equal(builtin, ClaudeCliUsage.Parse(output) != null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("broken")]
    [InlineData("""{"type":"assistant","usage_report":{"rate_limits":null}}""")]
    [InlineData("""{"type":"assistant","usage_report":{"rate_limits":{"limits":null}}}""")]
    [InlineData("""{"type":"user","usage_report":{"rate_limits":{"limits":[]}}}""")]
    public void RejectsMissingOrUntrustedReports(string? json) => Assert.Null(ClaudeCliUsage.Parse(json));

    [Fact]
    public void RejectsFailedOrBillableResults()
    {
        Assert.Null(ClaudeCliUsage.Parse(Report.Replace("\"is_error\":false", "\"is_error\":true")));
        Assert.Null(ClaudeCliUsage.Parse(Report.Replace("\"num_turns\":0", "\"num_turns\":1")));
    }

    [Fact]
    public async Task RefreshesWeeklyAndSharedFableMetersWithoutReadingCredentials()
    {
        string payload = Catalog + "\n" + Report;
        var provider = new ClaudeCodeQuotaProvider((_, _) => Task.FromResult(new ClaudeAuthService.Status(true, "same")),
            (_, _) => Task.FromResult(ClaudeCliUsage.Parse(payload)));
        var items = await provider.FetchQuotasAsync(Settings);
        Assert.Equal(2, items.Count);
        Assert.Equal(53, Assert.Single(items, i => i.Id == "claude.weekly").UsedPercent);
        var fable = Assert.Single(items, i => i.Id == "claude.fable");
        Assert.Equal(13, fable.UsedPercent);
        Assert.Equal("Claude Fable (7d)", fable.Title);
        Assert.Equal(new[] { "Fable 5.2", "Fable 5.1" }, fable.CliModels);
        Assert.Equal("Claude Code CLI (/usage)", fable.SourceDetail);
        Assert.Equal(DateTimeOffset.Parse("2030-12-20T17:00:00Z"), fable.ResetTime);
        payload = payload.Replace("13,", "27,").Replace("53,", "59,");
        items = await provider.FetchQuotasAsync(Settings);
        Assert.Equal(27, Assert.Single(items, i => i.Id == "claude.fable").UsedPercent);
        Assert.Equal(59, Assert.Single(items, i => i.Id == "claude.weekly").UsedPercent);
        Assert.All(items, item => Assert.False(item.IsCached));
    }

    [Fact]
    public async Task LoggedOutOrUnconfirmedSessionsNeverStartAUsageRequest()
    {
        var status = new ClaudeAuthService.Status(false);
        var provider = new ClaudeCodeQuotaProvider((_, _) => Task.FromResult(status),
            (_, _) => throw new InvalidOperationException("Unexpected request"));
        Assert.All(await provider.FetchQuotasAsync(Settings), item => Assert.False(item.IsAvailable));
        status = new(null);
        Assert.All(await provider.FetchQuotasAsync(Settings), item => Assert.False(item.IsAvailable));
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.Parse("2030-12-20T16:55:00Z");
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory]
    [InlineData("another", 1)]
    [InlineData("same", 5)]
    [InlineData("same", 11)]
    public async Task NeverReusesCachedReadingsAcrossAccountsOrResets(string account, int minutes)
    {
        var status = new ClaudeAuthService.Status(true, "same");
        var usage = ClaudeCliUsage.Parse(Report);
        var clock = new Clock();
        var provider = new ClaudeCodeQuotaProvider((_, _) => Task.FromResult(status), (_, _) => Task.FromResult(usage), clock);
        await provider.FetchQuotasAsync(Settings);
        usage = null;
        var cached = await provider.FetchQuotasAsync(Settings);
        Assert.True(Assert.Single(cached, i => i.Id == "claude.fable").IsCached);
        status = new(true, account);
        clock.Now = clock.Now.AddMinutes(minutes);
        Assert.All(await provider.FetchQuotasAsync(Settings), item => Assert.False(item.IsAvailable));
    }

    [Fact]
    public async Task FreshEmptyReportDoesNotReuseOldFableQuota()
    {
        var usage = ClaudeCliUsage.Parse(Report);
        var provider = new ClaudeCodeQuotaProvider((_, _) => Task.FromResult(new ClaudeAuthService.Status(true, "same")),
            (_, _) => Task.FromResult(usage));
        await provider.FetchQuotasAsync(Settings);
        usage = ClaudeCliUsage.Parse("""{"type":"assistant","usage_report":{"rate_limits":{"limits":[]}}}""");
        Assert.NotNull(usage);
        var items = await provider.FetchQuotasAsync(Settings);
        Assert.False(Assert.Single(items, i => i.Id == "claude.fable").IsAvailable);
    }
}
