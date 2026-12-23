# QuotaLens

**English** | [简体中文](README.zh-CN.md)

A native, lightweight, open-source Windows desktop companion built with **.NET 10 (LTS) + WPF + Win32 Interop** for tracking AI coding quotas, reset countdowns, and consumption pace in real time.

> Designed with strong Windows 10/11 compatibility, zero telemetry, DPAPI-encrypted local secret storage, and four freely combinable desktop display modes.

---

## Key Features

- **4 Combinable Display Modes**
  - **System Tray**: Dynamic GDI ring icon showing the tightest remaining quota percentage, plus a quick flyout panel and context menu.
  - **Floating Widget**: Translucent borderless card with drag-and-drop, edge snapping, always-on-top, opacity slider, and click-through (`WS_EX_TRANSPARENT`) unlocked anytime via `Ctrl+Alt+Shift+Q`.
  - **Edge Dock**: Snaps to the left, right, or top screen edge with auto-collapse into a thin trigger handle, or optional AppBar work-area reservation.
  - **Taskbar Overlay**: Lightweight Win32 tool strip docked beside the notification area (avoids broken `IDeskBand` COM APIs on Windows 11), with Explorer restart recovery and fullscreen auto-hide.
- **Pace & Reset Intelligence**
  - Progress bars include a **time-elapsed tick mark** so you can tell at a glance whether usage is ahead of or behind the reset clock.
  - Automatic pace badges (`Headroom` / `On pace` / `Fast` / `Exhausted`), ETA-to-empty estimation, and multi-account recommendation.
  - Cooldown-guarded notifications for low quota, upcoming resets with large unused balance, and expired credentials.
- **Bilingual (EN / 中文)**
  - Runtime hot-switching between Simplified Chinese and English (or auto-follow system UI language), with Dark / Light / System themes.
- **Local-First Security**
  - Zero backend, zero telemetry. Manual tokens/keys are encrypted with Windows DPAPI (`CurrentUser`).

---

## Supported Providers

| Provider | Channel | Status |
| :--- | :--- | :--- |
| **ChatGPT / Codex** | Auto-reads `~/.codex/auth.json` (or DPAPI token override) | Implemented |
| **Gemini / Antigravity** | Auto-detects official `agy usage --json` CLI, falls back to `~/.gemini/oauth_creds.json` | Implemented |
| **Claude Code** | Auto-reads `~/.claude/.credentials.json` (or DPAPI token override) | Implemented |
| **DeepSeek API** | Official balance API (DPAPI API key) | Implemented |
| **OpenRouter** | Official credits API (DPAPI API key) | Implemented |
| **GLM Coding Plan** | Official quota limit API (DPAPI API key) | Implemented |
| **Kimi API** | Official Moonshot balance API (DPAPI API key) | Implemented |

> Turn on **Enable demo providers** in Settings to preview all layouts without real credentials.

---

## Download & Quick Start (For Users)

Go to the [**Releases**](https://github.com/muyeqingfeng/AIUsageWindow/releases) page and download one of the Windows x64 packages:

| Package | Runtime Required | Best For |
| :--- | :--- | :--- |
| `QuotaLens-v*-win-x64-portable.zip` | **None** (single-file self-contained) | Most users — unzip and run `QuotaLens.exe` |
| `QuotaLens-v*-win-x64-fdd.zip` | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) | Ultra-compact download (<1 MB) |

> **Usage tip:** Double-click `QuotaLens.exe`. It sits in your system tray and shows a floating widget by default. Right-click the tray icon to switch or combine **Floating Widget / Edge Dock / Taskbar Overlay** and switch **English / 简体中文**. Press `Ctrl+Alt+Shift+Q` to toggle visibility or unlock click-through.

> **SmartScreen note:** Un-signed open-source builds may trigger Windows Defender SmartScreen on first launch. Click **More info → Run anyway** (or verify `SHA256SUMS.txt` from the release assets).

---

## Requirements & Build (For Developers)

- Windows 10 (21H2+ / LTSC) or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
dotnet restore QuotaLens.sln
dotnet build QuotaLens.sln -c Release
dotnet test QuotaLens.sln -c Release
```

Publish a compact framework-dependent build (~3 MB) or a self-contained portable package:

```powershell
# Framework-dependent (requires .NET 10 Desktop Runtime)
dotnet publish src/QuotaLens.App/QuotaLens.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/win-x64-fdd

# Self-contained portable build
dotnet publish src/QuotaLens.App/QuotaLens.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o artifacts/win-x64-portable
```

---

## Architecture

```text
src/
├── QuotaLens.Core             # Domain models, pace calculator, alert engine, scheduler, JSON store
├── QuotaLens.Providers        # ChatGPT/Codex, Gemini/Antigravity, demo providers & registry
├── QuotaLens.Platform.Win32   # DPAPI secrets, DWM prefs, taskbar tracker, AppBar, hotkey, fullscreen detect
└── QuotaLens.App              # WPF MVVM UI, 4 shell windows, tray ring icon, EN/ZH resources
tests/
└── QuotaLens.Tests            # xUnit tests for pace math, alerts, parsers & scheduler isolation
```

---

## Contributing

Contributions are welcome — especially new `IQuotaProvider` adapters! Please read [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md) before opening a PR.

## License

Released under the [MIT License](LICENSE).
