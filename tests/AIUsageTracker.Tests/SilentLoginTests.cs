using System.Diagnostics;
using System.Text.Json;
using AIUsageTracker.Models;
using AIUsageTracker.Services;

namespace AIUsageTracker.Tests;

public class SilentLoginTests
{
    [Fact]
    public void OldAutomaticLoginPreferenceDoesNotEnablePromptsOrAlerts()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{"AutoPromptClaudeLoginOnExpiration":true}""")!;
        Assert.False(settings.NotifyClaudeLoginRequired);
        Assert.DoesNotContain("AutoPromptClaudeLoginOnExpiration", JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void QueriesAndManualLoginUseHiddenProcessesWithoutShells()
    {
        string configDir = Path.Combine(Path.GetTempPath(), "custom Claude & test");
        var settings = new AppSettings { CustomClaudeCredentialsPath = Path.Combine(configDir, ".credentials.json") };
        var login = ClaudeAuthService.CreateCommand(settings, "claude.exe", "auth", "login");
        Assert.NotNull(login);
        Assert.Equal("claude.exe", login.FileName);
        Assert.Equal(new[] { "auth", "login" }, login.ArgumentList);
        Assert.Equal(configDir, login.Environment["CLAUDE_CONFIG_DIR"]);
        foreach (var process in new[] { login, CliProcess.CreateStartInfo("agy.exe", "usage", "--json"),
                     CliProcess.CreateStartInfo("claude.exe", "-p") })
        {
            Assert.True(process.CreateNoWindow);
            Assert.Equal(ProcessWindowStyle.Hidden, process.WindowStyle);
            Assert.False(process.UseShellExecute);
            Assert.True(process.RedirectStandardInput && process.RedirectStandardOutput && process.RedirectStandardError);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("not json", null)]
    [InlineData("{}", null)]
    [InlineData("""{"loggedIn":"false"}""", null)]
    [InlineData("""{"loggedIn":false}""", false)]
    [InlineData("""{"loggedIn":true,"authMethod":"claude.ai"}""", true)]
    public void OnlyExplicitLoginResultsChangeStatus(string? body, bool? expected)
    {
        var status = ClaudeAuthService.ParseStatus(body, "cli");
        Assert.Equal(expected, status.LoggedIn);
        var service = new ClaudeAuthService();
        service.Update(status);
        Assert.Equal(expected == false, service.NeedsLogin);
    }

    [Fact]
    public void LoginAlertIsRaisedOnceAndClearedByTheCli()
    {
        var auth = new ClaudeAuthService();
        var states = new List<bool>();
        auth.LoginRequiredChanged += (_, value) => states.Add(value);
        auth.Update(new(false));
        auth.Update(new(null));
        auth.Update(new(false));
        auth.Update(new(true));
        Assert.Equal(new[] { true, false }, states);
    }

    [Fact]
    public void CachedIdentityIsBoundToAccountOrganizationAndProfile()
    {
        const string user = """{"loggedIn":true,"email":"sample@example.invalid","orgId":"one"}""";
        var key = ClaudeAuthService.ParseStatus(user, "profile").AccountKey;
        Assert.NotNull(key);
        Assert.DoesNotContain("sample", key);
        Assert.NotEqual(key, ClaudeAuthService.ParseStatus(user.Replace("one", "two"), "profile").AccountKey);
        Assert.NotEqual(key, ClaudeAuthService.ParseStatus(user.Replace("sample", "other"), "profile").AccountKey);
        Assert.NotEqual(key, ClaudeAuthService.ParseStatus(user, "another").AccountKey);
    }
}
