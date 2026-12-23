# Contributing to AI Usage Tracker

Thank you for considering contributing to **AI Usage Tracker**! We welcome bug fixes, documentation improvements, new AI provider integrations, and UI enhancements.

## Development Setup

### Prerequisites
- **Windows 10 / 11 (64-bit)**
- **[.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**
- A code editor or IDE that supports the .NET 10 SDK

### Building and Running
1. Clone the repository:
   ```bash
   git clone https://github.com/LeGustaVinho/ai-usage-tracker.git
   cd ai-usage-tracker
   ```
2. Restore dependencies:
   ```bash
   dotnet restore
   ```
3. Build the solution:
   ```bash
   dotnet build
   ```
4. Run the automated unit tests:
   ```bash
   dotnet test
   ```
5. Run the application:
   ```bash
   dotnet run --project src/AIUsageTracker
   ```

## Testing provider changes

Run `dotnet test` on Windows. The environment smoke test can query enabled providers through the locally installed tools. For deterministic parser tests, use synthetic CLI events and fixed timestamps. Cover missing usage, zero consumption, shared windows, and a change of account.

For Claude Code, keep authentication in the CLI and request `get_usage` with `skip_behaviors: true`. Use `rate_limits.limits` for detailed rows and test individual windows and `model_scoped` when rows are absent. Only send the fallback `/usage` command if the CLI advertises it as built in. A catalog entry alone cannot establish a balance.

Follow the [provider verification steps](README.md#-verifying-provider-readings) for a live check. Exclude account identifiers, local reports, credentials, and real session logs from patches and issue descriptions.

## Pull Request Guidelines

1. **Branch Naming**: Use descriptive branch names like `feat/support-ollama` or `fix/claude-usage-report`.
2. **Coding Standards**:
   - Use nullable reference types and file-scoped namespaces.
   - Follow the existing MVVM pattern and WPF data bindings.
   - Preserve non-blocking async operations — never block the UI thread (`Dispatcher`).
3. **Tests**: Ensure that existing unit tests pass (`dotnet test`) and write new tests for bug fixes or new quota providers.
4. **Clean Commits**: Keep commit messages concise, descriptive, and written in English (e.g., `feat: ...`, `fix: ...`, `docs: ...`).

## Reporting Bugs & Suggesting Features

- Use GitHub Issues to submit bug reports and feature requests.
- Please provide as much context as possible (environment details, provider versions, reproduction steps).

Thank you for helping make AI Usage Tracker better!
