<div align="center">

# AI Usage Tracker

### Real-Time Desktop HUD & System Tray Quota Monitor for AI Coding Assistants

[![.NET 10.0](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011-0078D6?logo=windows&logoColor=white)](https://www.microsoft.com/windows)
[![Latest release](https://img.shields.io/github/v/release/LeGustaVinho/ai-usage-tracker)](https://github.com/LeGustaVinho/ai-usage-tracker/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![CI Build](https://github.com/LeGustaVinho/ai-usage-tracker/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/LeGustaVinho/ai-usage-tracker/actions/workflows/ci.yml)
[![PRs Welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)

<br/>

<img src="assets/screenshots/hud-preview.png" alt="Desktop HUD with the Gemini 5-hour quota expanded below the weekly quota" width="330" />
<img src="assets/screenshots/tray-preview.png" alt="Tray flyout with the Gemini 5-hour quota collapsed into usage and reset bars" width="334" />

<p><em>Desktop HUD and tray flyout in v1.2.0, shown with sample quotas.</em></p>

**[Download for Windows (x64)](https://github.com/LeGustaVinho/ai-usage-tracker/releases/latest)**

</div>

---

## Overview

Modern AI-assisted development tools like **OpenAI Codex / ChatGPT**, **Anthropic Claude Code**, and **Google Antigravity** employ session windows (e.g. 5-hour limits) and weekly quotas (7-day limits). Getting interrupted by an unexpected rate limit in the middle of a refactoring session or critical bug fix halts workflow and productivity.

**AI Usage Tracker** is a lightweight, high-performance **WPF (.NET 10)** desktop application for Windows that gives you unified, ambient visibility over all your AI quotas. It delivers a floating, customizable dark glass HUD on your screen and integrates cleanly into the Windows System Tray with native audio notifications on quota resets.

---

## ✨ Features

### 🎯 Multi-Provider Support Out of the Box
- **OpenAI Codex / ChatGPT**:
  - Live monitoring of 5-hour and 7-day windows when the `wham/usage` OAuth API reports them.
  - Automatically identifies current plan tier (`prolite`, `plus`, `pro`, etc.).
  - Precise reset countdown timers (`↻ 6d 14h`).
  - Reads the configured model and visible model names from the CLI's `config.toml` and `models_cache.json` under `CODEX_HOME` (default `~/.codex`). Both quota windows can fall back to recent JSONL events.
- **Anthropic Claude Code**:
  - Checks `claude auth status --json` and uses the `get_usage` control request with `skip_behaviors: true` to retrieve limits without scanning a week of local transcripts. The CLI manages authentication and renewal. Click **Reconectar** to start `claude auth login` if the CLI reports a signed-out account.
  - Reads plan limits and resets from `rate_limits`. Each `weekly_scoped` model quota, including Fable, uses its own percentage. When detailed rows are missing, the tracker also understands `model_scoped` and individual windows. Versions sharing one reported meter stay together. A weekly-only plan omits the 5-hour card.
  - Uses the model catalog returned by the same CLI session. With session subtitles enabled, recent local Claude Code session events supply the last model and estimated cost.
  - On a temporary report failure, the tracker can show a marked in-memory reading for the same account for up to ten minutes, until its reset. Signing out or changing profiles clears it.
- **Google Antigravity**:
  - Uses the local LanguageServer summary first. With CLI fallback enabled, the tracker runs `agy usage --json` and supports the older `agy -p "/usage" --output-format json` command. It reads `agy models` at most once every five minutes per executable.
  - Models sharing a quota appear together. Gemini and third-party models each have their own shared group when reported. A dedicated Carbon card appears only for a separate quota or an individual model reading.
  - If group data is unavailable, the tracker checks the compatible cache and then individual model balances. The cycle progress bar requires a reported window.

Hover over a quota to see its source. The Codex and Claude Code tooltips also show the CLI catalog when available. The catalog alone never creates a quota. Each shared group has one card with separate usage and reset values for each reported window. Hiding a model leaves the other group members and their shared balance intact.

---

### 🪟 Desktop HUD
- **Always on Top** keeps the HUD visible over other windows. Drag the widget to reposition it. The tracker remembers its position and width.
- **Click-Through Mode** passes clicks to the windows beneath the HUD. Use the tray menu to turn it off.
- **Compact Mode** hides card subtitles and shortens percentage labels. Full quota details remain available in the tooltip.
- **Display Mode Toggle** switches between **% Used** (default) and **% Remaining**.
- **Reset Progress** shows a countdown when the reset time is known. The cycle progress bar also needs a known window duration.
- **Collapsible 5-hour cards**: When matching 5-hour and 7-day quotas are both present, the session card sits inside the weekly card. Click **Cota de 5h** to collapse or expand it. The collapsed header shows two small, unlabeled bars for usage and reset progress when data is available. The HUD and tray flyout share the expanded state during the current app session. A 5-hour quota appears on its own when its matching weekly card is absent.

---

### 🔔 Native Audio & Toast Notifications
- **Sound on Reset / Recovery**: Receive a Windows native notification and system chime when a depleted quota resets or recovers, so you know immediately when you can code again.
- **Claude login alerts** are optional and off by default. The HUD and tray still show when reconnection is needed.

---

### 📌 System Tray & Flyout
- **Dynamic Tray Icon**: Displays status tooltips and quick visual health indicators.
- **Tray Flyout** opens with a left-click on the tracker icon and shows the same quota cards as the HUD.
- **Context Menu** opens with a right-click and includes Refresh, Settings, HUD visibility, Click-Through, and Exit.

---

### ⚙️ Rich Customization & Thresholds
- **Customizable Color Limits** use percentage consumed. The default warning threshold is 60% used and the critical threshold is 85% used.
- **Indicator Visibility** lets you choose which providers and quota cards to display.
- **Adjustable Polling Interval & Opacity** lets you tune background polling (10 to 3,600 seconds) and widget transparency.

---

### 🔒 Privacy and sign-in
The tracker runs locally and has no analytics service. It reads the configured Codex profile to query OpenAI over HTTPS. Claude Code and Antigravity handle their own sign-in and provider connections. See the [security policy](SECURITY.md) for details about credentials, caches, and local reports.

---

## 🏗️ Architecture

```mermaid
flowchart TD
    subgraph Providers ["AI Providers & Data Extraction"]
        A1["OpenAI Codex<br/>(~/.codex/auth.json & wham/usage)"]
        A2["Anthropic Claude Code<br/>(CLI /usage & model catalog)"]
        A3["Google Antigravity<br/>(LanguageServer RPC / agy CLI / Cache)"]
    end

    subgraph Core ["Core Engine & Services"]
        B["QuotaPollingService<br/>(Async Debounced Polling)"]
        C["ClaudeAuthService<br/>(CLI status & manual login)"]
        D["NotificationService<br/>(Windows Toasts & Audio Chimes)"]
        E["SettingsService<br/>(Persistent JSON & Registry)"]
    end

    subgraph UI ["User Interface (WPF / MVVM)"]
        F["Desktop HUD Window<br/>(Glassmorphism, Draggable, Click-Through)"]
        G["System Tray & Flyout<br/>(Dynamic Tooltips & Context Menu)"]
        H["Settings Window<br/>(Appearance, Thresholds, Indicators)"]
    end

    A1 --> B
    A2 --> B
    A3 --> B
    C --> B
    B --> D
    E --> B
    B --> F
    B --> G
    E --> H
```

---

## 🚀 Getting Started

### Run the portable release

1. Open the [latest release](https://github.com/LeGustaVinho/ai-usage-tracker/releases/latest) and download `AIUsageTracker-v<version>-win-x64.zip` from **Assets**.
2. Extract the ZIP to a folder you can write to and run `AIUsageTracker.exe`.
3. Use the AI Usage Tracker icon in the Windows notification area to open settings, refresh quotas, or exit.

The package targets Windows 10 (build 19041 or later) and Windows 11 on x64. It includes the .NET Desktop Runtime and runs directly from the extracted folder. Sign in to the provider tools you want to monitor with your existing accounts. The Antigravity fallback uses an authenticated `agy` CLI when available.

Claude monitoring requires an authenticated `claude.exe` on `PATH` or in `~/.local/bin`. If the CLI rejects `get_usage`, the tracker falls back to the [structured usage report](https://code.claude.com/docs/en/agent-sdk/typescript#sdkusagereport) only when the CLI advertises `/usage` as a built-in. The integration was verified with Claude Code 2.1.296. If neither report supplies a model limit, that reading is unavailable. The tracker never sends a model prompt to measure usage.

To update, exit from the tray and replace the files with the contents of the new ZIP. Keep the executable at the same path if you use **Start with Windows**. Settings are stored separately in `%APPDATA%\AIUsageTracker\settings.json`.

Each release includes a SHA-256 checksum. To verify a download, run `Get-FileHash -Algorithm SHA256 -LiteralPath <zip-path>` in PowerShell and compare the hash with the published checksum.

### Running from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows. From the repository root, run these commands in PowerShell.

```powershell
dotnet build AIUsageTracker.slnx --configuration Release
dotnet test AIUsageTracker.slnx --configuration Release --no-build
Start-Process -FilePath ".\src\AIUsageTracker\bin\Release\net10.0-windows\AIUsageTracker.exe"
```

The HUD opens and the tray icon appears. Exit the running app from the tray before rebuilding. The `run-tracker.bat` shortcut reuses an existing Release or Debug build, so rebuild after changing source files.

### Upgrading Claude Code monitoring

The tracker now uses the sign-in managed by Claude Code. Existing installations can keep their CLI session. The old automatic login preference is ignored. Scheduled refreshes run without a console window and never start a browser login. Select **Reconectar** to authorize a new session.

| Symptom | What to check |
| --- | --- |
| Claude Code shows **desconectado** | Run `claude auth status --json` in the same Windows profile. If `loggedIn` is false, use **Reconectar** or `claude auth login`. |
| The CLI is unavailable | Check `Get-Command claude.exe` and `claude --version`. Restart the tracker after changing `PATH` or `CLAUDE_CONFIG_DIR`. |
| The Fable card has no reading | Check the weekly Fable row in `/usage` and the **Mostrar cota semanal do Claude Fable** setting. A model can be listed in the catalog without a separate quota. |
| The HUD and CLI show different percentages | Compare the same window and check the HUD's used/remaining toggle. Hover over the card to see its source and whether the reading came from cache. |

### Building a Standalone Executable
To build the self-contained Windows x64 executable, run this command from the repository root:

```powershell
dotnet publish src/AIUsageTracker/AIUsageTracker.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./dist/publish
```
The executable is written to `./dist/publish/AIUsageTracker.exe`.

---

## 🧪 Verifying provider readings

After building Release, run a one-time check without launching another HUD. This uses the enabled providers and visibility settings from your local profile.

```powershell
$exe = ".\src\AIUsageTracker\bin\Release\net10.0-windows\AIUsageTracker.exe"
Start-Process -FilePath $exe -ArgumentList "--verify-providers", "providers-verification.json" -WorkingDirectory $PWD.Path -Wait
Get-Content -Raw .\providers-verification.json | ConvertFrom-Json |
    Select-Object Id, IsAvailable, IsCached, UsedPercent, RemainingPercent, ResetTime, SourceDetail
```

Check `IsAvailable` before interpreting the percentages. `IsCached` identifies a previous reading. A shared card can have separate rows for its 5-hour and 7-day windows. `CliModels` lists catalog entries, while `AssociatedModels` lists members shown together on a card. The report contains private usage data and Git ignores it by default.

---

## ⚙️ Configuration & Settings

Configuration is automatically stored in:
```
%APPDATA%\AIUsageTracker\settings.json
```

### Key Settings

| Property | Default | Description |
| :--- | :--- | :--- |
| `RefreshIntervalSeconds` | `60` | Polling interval in seconds (minimum 10s). |
| `ShowDesktopWidget` | `true` | Toggles display of the floating Desktop HUD. |
| `WidgetOpacity` | `0.92` | Opacity of the HUD window (from 0.3 to 1.0). |
| `ClickThrough` | `false` | Passes mouse clicks through the HUD. |
| `CompactMode` | `false` | Displays compact quota cards. |
| `ShowRemainingInsteadOfUsed` | `false` | Shows quota remaining instead of quota used. |
| `ShowResetCountdown` | `true` | Shows the reset countdown when the reset time is known, plus cycle progress when the window duration is known. |
| `WarningThresholdPercent` | `60.0` | Percentage used at which the progress bar turns yellow. |
| `CriticalThresholdPercent` | `85.0` | Percentage used at which the progress bar turns red. |
| `EnableResetNotifications` | `true` | Enables Windows tray notifications when quotas reset. |
| `PlaySoundOnNotification` | `true` | Plays a system sound when a notification fires. |
| `NotifyClaudeLoginRequired` | `false` | Enables the optional Claude sign-in notification. |
| `ShowClaudeFable` | `true` | Shows the Claude Fable weekly quota card. |
| `ShowAntigravityCarbon` | `true` | Shows Gemini Carbon in the shared model list or as a dedicated indicator. |
| `ShowAntigravityFlash` | `true` | Shows the shared Gemini 5-hour quota. The saved key preserves preferences from previous versions. |
| `ShowAntigravityGeminiWeekly` | `true` | Shows the shared Gemini weekly quota. |
| `EnableAntigravityCliFallback` | `true` | Runs `agy usage --json` when the local Gemini quota summary is unavailable. |

---

## 🛠️ Tech Stack

- **Framework**: [.NET 10.0](https://dotnet.microsoft.com/) / Windows Presentation Foundation (WPF)
- **Language**: C# with nullable reference types and file-scoped namespaces
- **Architecture**: MVVM with WPF data binding
- **Serialization**: `System.Text.Json`
- **Native Interop**: P/Invoke for Win32 API (`user32.dll`, `dwmapi.dll`) for window styles, transparency, and tray messaging
- **Testing**: `xUnit` and `Microsoft.NET.Test.Sdk`

---

## 🤝 Contributing

Contributions, issues, and feature requests are welcome!
Feel free to check the [issues page](https://github.com/LeGustaVinho/ai-usage-tracker/issues) or read our [Contributing Guidelines](CONTRIBUTING.md).

1. Fork the Project
2. Create your Feature Branch (`git checkout -b feat/AmazingFeature`)
3. Commit your Changes (`git commit -m 'feat: add some amazing feature'`)
4. Push to the Branch (`git push origin feat/AmazingFeature`)
5. Open a Pull Request

---

## 📜 License

Distributed under the **MIT License**. See [`LICENSE`](LICENSE) for more information.

---

## 🙏 Acknowledgments

- [OpenAI](https://openai.com/) for Codex / ChatGPT tools.
- [Anthropic](https://anthropic.com/) for Claude Code and its structured usage report.
- [Google Cloud Code](https://cloud.google.com/code) & Antigravity team for `agy` CLI and model services.
