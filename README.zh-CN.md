# QuotaLens · AI 额度视窗

[English](README.md) | **简体中文**

基于 **.NET 10 (LTS) + WPF + Win32 Interop** 打造的原生、轻量、开源 Windows 桌面工具，实时展示 AI 编码订阅额度、重置倒计时与消耗节奏。

> 兼顾 Windows 10 / 11 强兼容性、纯本地零遥测、DPAPI 加密凭据存储，并提供 4 种可自由切换与组合的桌面形态。

---

## 核心特性

- **4 种桌面形态（可单选，也可自由组合多开）**
  - **系统托盘**：GDI 动态绘制百分比进度环图标，左键弹出详单面板，右键快速切换形态/语言/刷新。
  - **桌面悬浮窗**：半透明圆角无边框窗口，支持拖拽、边缘磁吸、置顶、不透明度调节与**鼠标点击穿透（`Ctrl+Alt+Shift+Q` 随时显隐或解锁穿透）**。
  - **贴边 Dock**：吸附屏幕左/右/上边缘，支持移出自动收起为细触发条，或启用 **AppBar 预留桌面工作区**。
  - **任务栏嵌入条**：使用轻量 Win32 定位覆盖方案（避开 Win11 已失效的 `IDeskBand`），贴紧通知区域左侧显示，支持 Explorer 重启自恢复与全屏游戏/演示自动退避。
- **消耗节奏与防浪费提醒**
  - 进度条叠加 **时间进度刻度线**，一眼判断当前消耗是跑在时间前面还是后面。
  - 自动标注 `富余 / 稳健 / 偏快 / 已耗尽`，估算重置前是否会提前见底，并在多账号场景下推荐优先使用项。
  - 支持带冷却防抖的低额度、临重置闲置浪费与凭据失效通知。
- **中英文热切换 & 深浅主题**
  - 支持跟随系统、简体中文、English 实时切换；深色 / 浅色 / 跟随系统主题即时生效。
- **纯本地安全设计**
  - 无后端、无遥测；手动填写的 Token 一律通过 Windows DPAPI（`CurrentUser`）加密存储。

---

## 支持的服务商

| 服务商 | 采集通道 | 状态 |
| :--- | :--- | :--- |
| **ChatGPT / Codex** | 自动读取 `~/.codex/auth.json`（或 DPAPI Token 覆盖） | 已实现 |
| **Gemini / Antigravity** | 优先调用官方 `agy usage --json`，自动回退至 `~/.gemini/oauth_creds.json` | 已实现 |
| **Claude Code** | 自动读取 `~/.claude/.credentials.json`（或 DPAPI Token 覆盖） | 已实现 |
| **DeepSeek API** | 官方余额接口（DPAPI API Key） | 已实现 |
| **OpenRouter** | 官方 Credits 额度接口（DPAPI API Key） | 已实现 |
| **GLM Coding Plan** | 智谱官方额度限制接口（DPAPI API Key） | 已实现 |
| **Kimi API** | Moonshot 官方余额接口（DPAPI API Key） | 已实现 |

> 在设置页勾选 **显示演示服务商数据** 即可在没有登录态时预览全部界面与形态。

---

## 下载与快速使用（普通用户）

前往仓库右侧 [**Releases**](https://github.com/muyeqingfeng/AIUsageWindow/releases) 页面下载 Windows x64 压缩包：

| 安装包 | 是否需要安装运行环境 | 适用场景 |
| :--- | :--- | :--- |
| `QuotaLens-v*-win-x64-portable.zip` | **不需要**（独立单文件，内置运行时） | 推荐大多数用户，解压双击 `QuotaLens.exe` 即用 |
| `QuotaLens-v*-win-x64-fdd.zip` | 需 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) | 极小体积（<1 MB），适合已有 .NET 10 环境的用户 |

> **使用方式**：双击运行 `QuotaLens.exe` 后会驻留系统托盘并默认显示悬浮窗。右键托盘图标可自由切换或组合 **桌面悬浮窗 / 贴边 Dock / 任务栏嵌入条** 以及 **简体中文 / English**；按 `Ctrl+Alt+Shift+Q` 可一键显隐或解除鼠标穿透。

> **关于 Windows 安全提示**：未做商业代码签名的开源软件首次运行时可能触发 SmartScreen 拦截，可核对 Release 中的 `SHA256SUMS.txt` 后点击「更多信息 → 仍要运行」。

---

## 从源码构建（开发者）

环境要求：Windows 10（21H2+ / LTSC）或 Windows 11，以及 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
dotnet restore QuotaLens.sln
dotnet build QuotaLens.sln -c Release
dotnet test QuotaLens.sln -c Release
```

发布极简依赖版（~3 MB）或便携单文件版：

```powershell
# 框架依赖版（需安装 .NET 10 Desktop Runtime）
dotnet publish src/QuotaLens.App/QuotaLens.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/win-x64-fdd

# 便携独立单文件版
dotnet publish src/QuotaLens.App/QuotaLens.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o artifacts/win-x64-portable
```

---

## 项目结构

```text
src/
├── QuotaLens.Core             # 领域模型、速率预测、提醒评估、调度器、JSON 原子存储
├── QuotaLens.Providers        # ChatGPT/Codex、Gemini/Antigravity、演示服务商与注册表
├── QuotaLens.Platform.Win32   # DPAPI 凭据、DWM 圆角暗色、任务栏定位、AppBar、热键、全屏检测
└── QuotaLens.App              # WPF MVVM 界面、4 种桌面形态窗口、托盘进度环、中英文资源
tests/
└── QuotaLens.Tests            # 核心算法、提醒冷却、JSON 解析与调度隔离 xUnit 测试
```

---

## 参与贡献

欢迎提交 PR 贡献新的 `IQuotaProvider` 适配器或体验改进，详见 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [SECURITY.md](SECURITY.md)。

## 开源协议

基于 [MIT License](LICENSE) 开源。
