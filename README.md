# Windows 灵动岛原型

使用 C# / WPF 实现的 Windows 桌面状态浮窗原型，包含通知监听、微信任务栏/可选 OCR 监测和 Agent 事件展示相关源码。

**状态：暂停开发；2026-10-09 整理公开源码。** 本次仅检查源码归档，没有重新构建、运行、安装或验证系统通知权限。

## 源码入口

| 文件 | 用途 |
| --- | --- |
| `LiveIsland.Probe.csproj` | 项目和构建配置 |
| `MainWindow.xaml` / `MainWindow.xaml.cs` | 浮窗界面与交互 |
| `NotificationListenerService.cs` | 通知监听相关实现 |
| `WechatTaskbarMonitor.cs` / `WechatOcrPreviewService.cs` | 微信状态与可选 OCR 相关实现 |
| `AgentEventMonitor.cs` / `emit-agent-event.ps1` | Agent 事件读取和演示输入 |
| `PrivacyStateMonitor.cs` / `LiveIslandSettings.cs` | 隐私状态和设置相关实现 |

## 恢复开发

1. 在 Windows 上安装与 `.csproj` 的目标框架匹配的 .NET SDK / Windows SDK。
2. 用 Visual Studio 打开 `LiveIsland.Probe.csproj`，还原依赖并按项目配置构建。
3. 也可在项目目录尝试 `dotnet restore`、`dotnet build`，但本次没有验证这些命令的结果。
4. 通知监听、OCR 和安装包注册可能需要系统权限及正确的应用身份；源码存在不代表这些权限已配置。

## 安装脚本与数据

安装脚本保留供恢复时参考，制品路径已改为本项目 `artifacts/` 下的相对位置；签名证书、MSIX 和编译产物不在此公开仓库。不要在缺少对应制品或不了解用途时运行需要提升权限的脚本。本次没有导入证书或执行安装。

聊天内容、通知记录、OCR 结果、用户配置和原始 Git 历史不作为公开源码上传。完整本地归档独立保存。

## 归档与授权

见 [公开归档说明](PUBLIC-ARCHIVE.md) 和 `SOURCE-MANIFEST.json`。公开副本中的机器专属路径已通用化。第三方依赖遵循各自许可证，本次未自动添加统一开源许可证。
