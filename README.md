# Windows 灵动岛 (Windows Live Island)

> **Status: Archived Prototype** — 2026-10-09 整理公开源码归档（暂停开发，未在本次归档中重新构建或验收系统权限）。

使用 **C# / WPF** 实现的 Windows 桌面状态浮窗（灵动岛）原型，将系统通知监听、微信任务栏/可选 OCR 状态监测和 **AI Agent 事件展示** 收拢到一块轻量的桌面浮窗中。

## 核心能力（源码范围）

- **桌面浮窗 UI**：基于 WPF 的顶部状态浮窗与交互面板（`MainWindow.xaml` / `MainWindow.xaml.cs`）
- **系统通知监听**：`NotificationListenerService.cs`
- **微信状态监测**：任务栏监测与可选 OCR 预览（`WechatTaskbarMonitor.cs` / `WechatOcrPreviewService.cs`）
- **AI Agent 事件接入**：读取外部事件并通过演示脚本触发（`AgentEventMonitor.cs` / `emit-agent-event.ps1`）
- **隐私与配置**：`PrivacyStateMonitor.cs` / `LiveIslandSettings.cs`

## 快速浏览源码

| 文件 | 用途 |
| --- | --- |
| `LiveIsland.Probe.csproj` | 项目与构建配置 |
| `MainWindow.xaml` / `MainWindow.xaml.cs` | 浮窗界面与交互 |
| `NotificationListenerService.cs` | 通知监听实现 |
| `WechatTaskbarMonitor.cs` / `WechatOcrPreviewService.cs` | 微信状态与可选 OCR 实现 |
| `AgentEventMonitor.cs` / `emit-agent-event.ps1` | Agent 事件读取与演示输入 |
| `PrivacyStateMonitor.cs` / `LiveIslandSettings.cs` | 隐私状态与设置管理 |

## 恢复开发

1. 在 Windows 上安装与 `.csproj` 目标框架匹配的 .NET SDK / Windows SDK。
2. 用 Visual Studio 打开 `LiveIsland.Probe.csproj`，或尝试 `dotnet restore` / `dotnet build`。
3. 系统通知监听、OCR 与安装包注册依赖 Windows 权限及应用身份配置；仓库不包含签名证书、MSIX 或编译产物。

> 注意：仓库已移除聊天内容、通知记录、OCR 结果和机器专属路径，完整边界见 [PUBLIC-ARCHIVE.md](PUBLIC-ARCHIVE.md) 与 `SOURCE-MANIFEST.json`。第三方依赖遵循各自许可证。

## 开发历程

Windows 灵动岛从 2026-08-21 中午的浏览器预览原型起步，当天下午做出 0.1 安装包，随后加入微信任务栏提醒和 AI Agent 状态；08-22 的 0.5 加入默认关闭的微信本地正文预览；08-24 的 0.6 和 0.6.1 加入动态总览。仓库保存的是 0.6.1 的源码。

- [开发历程](docs/development-history.md)
- [隐私边界整理](docs/design/privacy-boundaries.md)
- 验收：[交接状态摘要（08-25）](docs/verification/handoff-status-2026-08-25.md) · [版本差异依据](docs/verification/version-evidence.md)
- 小部分：[浏览器预览页](docs/parts/preview-page.md) · [微信正文预览](docs/parts/wechat-ocr-preview.md) · [动态总览](docs/parts/overview-panel.md)
- 当时的截图：[`docs/history-assets/`](docs/history-assets/)

> 本仓库的归档源码直接放在根目录，校验值记录在 `SOURCE-MANIFEST.json`。新增的开发历程文档放在新建的 `docs/` 目录下，不改动清单中已有的文件，因此不会影响清单中的校验值。安装包和签名材料没有收录。
