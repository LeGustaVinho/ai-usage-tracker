# Security Policy

## Privacy & Security Model

AI Usage Tracker runs locally. It does not operate a backend or send usage data to an analytics service. Each provider uses its own connection and authentication method.

- **Codex** reads the selected Codex profile for the OpenAI usage request. The tracker also reads the CLI model catalog, configuration, and recent session limits when needed.
- **Claude Code** manages its own credentials and refreshes. The tracker calls the installed CLI to check sign-in and read the built-in usage report. It keeps the latest limits in memory for up to ten minutes, keyed by a hash of the signed-in account, organization, profile, and authentication method. A sign-out or profile change invalidates that reading. Optional subtitles use recent local session events for the model and estimated cost.
- **Antigravity** provides quota data through its local language server or the authenticated `agy` CLI. The tracker saves last-known balances locally for offline display.

Treat generated usage reports, screenshots, settings, and cache files as private. Before reporting a bug, remove account identifiers, local paths, plan information, and usage figures you do not want to share. Never include credentials or raw session logs.

## Reporting a Vulnerability

If you discover a potential security vulnerability in AI Usage Tracker, please do not report it publicly on GitHub Issues.

Instead, please send an email or open a private security advisory through GitHub:
- Submit via [GitHub Security Advisory](https://github.com/LeGustaVinho/ai-usage-tracker/security/advisories)
- Or contact the maintainer directly through GitHub profile.

Please include:
- A clear description of the issue
- Steps or a minimal proof of concept to reproduce it
- Impact analysis

We will investigate and respond as quickly as possible.
