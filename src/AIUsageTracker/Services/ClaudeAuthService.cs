using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIUsageTracker.Models;

namespace AIUsageTracker.Services;

public sealed class ClaudeAuthService
{
    private static readonly SemaphoreSlim ManualLoginGate = new(1, 1);
    internal sealed record Status(bool? LoggedIn, string? AccountKey = null);
    public bool NeedsLogin { get; private set; }
    public event EventHandler<bool>? LoginRequiredChanged;

    internal void Update(Status status)
    {
        // A timeout or a missing executable says nothing about the user's login.
        if (status.LoggedIn is not bool loggedIn) return;
        bool required = !loggedIn;
        if (NeedsLogin == required) return;
        NeedsLogin = required;
        LoginRequiredChanged?.Invoke(this, NeedsLogin);
    }

    internal static ProcessStartInfo CreateCommand(AppSettings settings, string executable, params string[] args)
    {
        var info = CliProcess.CreateStartInfo(executable, args);
        if (!string.IsNullOrWhiteSpace(settings.CustomClaudeCredentialsPath))
            info.Environment["CLAUDE_CONFIG_DIR"] = settings.GetClaudeConfigDirectory();
        return info;
    }

    internal static async Task<Status> ReadStatusAsync(AppSettings settings, CancellationToken token)
    {
        var exe = CliProcess.FindClaude();
        if (exe == null) return new(null);
        var info = CreateCommand(settings, exe, "auth", "status", "--json");
        // Claude exits with 1 and prints loggedIn=false for a signed-out user.
        var json = await CliProcess.RunAsync(info, TimeSpan.FromSeconds(8), token, acceptExitOne: true);
        return ParseStatus(json, settings.GetClaudeConfigDirectory());
    }

    internal static Status ParseStatus(string? json, string config)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(null);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("loggedIn", out var login) ||
                login.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return new(null);
            if (!login.GetBoolean()) return new(false);

            string? Field(string name) => root.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            string? email = Field("email");
            if (string.IsNullOrWhiteSpace(email)) return new(true);
            string identity = string.Join("\n", config, Field("orgId"), email, Field("authMethod"));
            return new(true, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))));
        }
        catch (JsonException) { return new(null); }
    }

    // Only an explicit Reconnect action may start browser authorization.
    internal static async Task<bool> ReconnectAsync(AppSettings settings)
    {
        if (!await ManualLoginGate.WaitAsync(0)) return false;
        try
        {
            string? exe = CliProcess.FindClaude();
            if (exe == null) return false;
            var info = CreateCommand(settings, exe, "auth", "login");
            return await CliProcess.RunAsync(info, TimeSpan.FromMinutes(5), CancellationToken.None,
                keepInputOpen: true) != null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Claude login failed: {ex.Message}");
            return false;
        }
        finally { ManualLoginGate.Release(); }
    }
}
