# Security Policy

## Local-First Privacy Model

- QuotaLens does **not** run any backend server or send telemetry.
- Local CLI credential files (e.g., `~/.codex/auth.json`, `~/.gemini/oauth_creds.json`) are only read locally when the user enables the corresponding provider.
- Manually entered tokens or keys are encrypted on disk using Windows DPAPI (`DataProtectionScope.CurrentUser`) at `%LOCALAPPDATA%\QuotaLens\secrets.bin`.

## Reporting a Vulnerability

Please do **not** open public issues containing real tokens, cookies, emails, API keys, or exploitable security details. Instead, report privately via GitHub Security Advisories once enabled on the repository.
