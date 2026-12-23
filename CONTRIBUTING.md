# Contributing to QuotaLens

Thank you for helping make QuotaLens better!

## Adding a New AI Provider Adapter

1. Create a folder under `src/QuotaLens.Providers/<ProviderName>/`.
2. Add a pure static parser class (easy to unit test without network access) and an adapter class implementing `IQuotaProvider`.
3. Never throw business/network errors out of `FetchQuotaAsync` — wrap them into `QuotaSnapshot` with the appropriate `ProviderFetchStatus`.
4. Never store API keys or tokens in `AppSettings` JSON. Always read/write secrets through `ISecretStore`.
5. Register the adapter in `QuotaProviderRegistry.CreateDefaultProviders()`.
6. Add xUnit tests in `tests/QuotaLens.Tests/` using strictly **synthetic/redacted** fixtures.

## Local Development Checks

```powershell
dotnet build QuotaLens.sln -c Release
dotnet test QuotaLens.sln -c Release
```

## Coding & Commit Conventions

- Follow `.editorconfig` formatting rules.
- Keep comments concise and written in Simplified Chinese with NumPy-style doc sections inside XML remarks.
- Use Conventional Commits in Simplified Chinese, e.g. `feat(providers): 新增 DeepSeek API 余额适配器`.
