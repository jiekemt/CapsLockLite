# CapsLock Lite

[简体中文](README.md) · [English](README.en.md)

[![Release](https://img.shields.io/github/v/release/jiekemt/CapsLockLite?color=4c8bf5)](https://github.com/jiekemt/CapsLockLite/releases)
[![License](https://img.shields.io/github/license/jiekemt/CapsLockLite)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078d4)](#)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8-512bd4)](#环境要求与构建)

CapsLock Lite 是一个面向 Windows 10/11 的开源 Caps Lock 增强工具，使用 C# 与 Windows Forms 开发，运行于 .NET Framework 4.8。程序通过低层键盘/鼠标钩子实现 Caps Lock 前缀组合层，支持自定义动作、宏、C# 插件、程序预设、主题化自绘界面、本地 JSON 配置，以及带完整性校验和回滚的自动更新。

当前版本 **1.34.11**。本项目是独立实现，与 Capslock+ 作者无关联，不包含其代码或图标资源。

## 技术概览

- **输入与调度**：低层键盘/鼠标钩子实现 Caps 层状态机，不注册系统级全局热键；快捷键、预设、宏和插件动作由统一动作目录与执行器调度。
- **输入注入**：默认使用 `SendInput`，可选 Interception 驱动后端，并在不可用时回退系统注入。
- **界面**：WinForms 自绘控件与主题令牌，支持多显示器 DPI 变化和主题切换。
- **插件**：单文件 C#，导入时仅编译与检查元数据，按 SHA-256 确认信任后加载；插件动作在独立 STA 线程执行。
- **更新**：读取 GitHub/Gitee 仓库主分支的 `update.json` 判断版本（Gitee 优先、GitHub 备用），按版本号构造发行包地址并优先从 Gitee 下载；点击更新后不再弹确认框，自动下载、校验 zip 与程序版本、替换分发包内全部文件并重启，失败整批回滚。
- **数据**：本地 JSON 配置，无遥测；更新检查/下载与按需安装驱动时访问 GitHub/Gitee；插件市场优先读取 raw 直链，失败时依次回退 GitHub Contents API 与 jsDelivr CDN。

## 环境要求与构建

- Windows 10 / 11；可选驱动后端使用 64 位 `interception.dll`。
- .NET Framework 4.8（Windows 10/11 自带）。
- 构建需要带 Roslyn 的 .NET SDK；可通过 `DOTNET_EXE` 指定 `dotnet` 主机，无需 Visual Studio、MSBuild 或 NuGet。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\dist\CapsLockLite.exe --selftest
```

- 构建产物：`dist\CapsLockLite.exe`；`build.ps1 -OutputDir <dir>` 可指定输出目录。
- 源码以 `/langversion:12` 编译，并引用本机 .NET Framework 4.8 程序集。
- 自检无界面运行，结果写入 exe 同目录的 `selftest.log`（默认 `dist\selftest.log`）；失败时进程退出码非 0。
- 设置 `SIGN_CERT_SHA1` 后，`build.ps1` 会调用 `sign.ps1` 执行 Authenticode 签名。

### 打包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

默认 `-Version v1.34.11`，要求根目录 `update.json` 的 `version` 与之匹配且 `summary` 非空。输出包括 win64 发行包、源码包、输入法工具插件包、单文件 exe、`SHA256SUMS.txt`、`CapsLockLite-SHA256.txt` 与 `dist\update.json`。完整规则见 [PACKAGING.md](PACKAGING.md)。

## 项目结构

```text
src/                         C# 源码
assets/                      应用图标、Logo 与图标生成脚本
samples/plugins/             示例插件（CapsLockLiteImeTools.cs）
third_party/interception/    Interception 客户端库（x64）、许可与来源说明
docs/images/                 文档截图
.github/                     CI、Issue 与 PR 模板
app.manifest                 DPI / Windows 版本清单
build.ps1                    构建脚本
package.ps1                  发布打包脚本
sign.ps1                     Authenticode 签名脚本
update.json                  当前版本的更新概括清单
update.example.json          update.json 模板
```

### `src/` 模块

| 模块 | 主要文件 | 说明 |
| --- | --- | --- |
| 入口与版本 | `Program.cs`、`AppInfo.cs`、`AssemblyInfo.cs` | 入口、单实例、DPI、异常处理、CLI 辅助模式与版本号。 |
| 配置与数据 | `Models.cs`、`ConfigStore.cs`、`JsonPretty.cs` | 配置、快捷键与宏的数据模型；JSON 读写、日志、规范化与可写目录回退。 |
| 输入捕获与注入 | `HotkeyManager.cs`、`MouseHook.cs`、`MouseKeys.cs`、`ModifierGuard.cs`、`SyntheticLedger.cs`、`InputSink.cs`、`InterceptionSink.cs`、`DriverInstaller.cs`、`Native.cs` | Caps 层状态机、键鼠钩子、修饰键与注入账本、系统/驱动注入后端、驱动安装和 Win32 P/Invoke。 |
| 动作与映射 | `ActionCatalog.cs`、`ActionExecutor.cs`、`ActionPickerForm.cs`、`MappingEditorForm.cs`、`MappingClipboard.cs`、`MappingConflicts.cs` | 动作目录、执行队列、快捷键编辑与参数、键位剪贴板和冲突检测。 |
| 执行辅助 | `HoldCadence.cs`、`HoldInterrupt.cs`、`PointerPin.cs` | 按住连发节拍、可取消等待与宏鼠标动作期间的光标保护。 |
| 预设、收藏与历史 | `ShortcutPresets.cs`、`PresetRenameForm.cs`、`FavoriteKeys.cs`、`FavoriteLinks.cs`、`FavoriteVisual.cs` | 前台程序预设解析、收藏规则、跨列表同步与收藏绘制；对应编辑逻辑位于 `MainFormPresets.cs`、`MainFormFavoriteSync.cs`、`MainFormHistory.cs`。 |
| 宏 | `Macros.cs`、`HighOrderMacroSession.cs`、`MacroRunner.cs`、`MacroEditorFormNew.cs`、`MacroEditorForm.cs` | `.clmacro` v1/v2 读写校验、高阶宏阶段状态机、执行调度和宏编辑器；`MacroEditorForm.cs` 为保留的旧版标准宏编辑器。 |
| 主窗口（partial） | `MainForm.cs`、`MainFormKeyboard.cs`、`MainFormSettings.cs`、`MainFormPlugins.cs`、`MainFormMacros.cs`、`MainFormPresets.cs`、`MainFormAbout.cs`、`MainFormUpdate.cs`、`MainFormFavoriteSync.cs`、`MainFormHistory.cs`、`MainFormPluginMarket.cs` | 主界面外壳、托盘、配置导入导出，以及快捷键、设置、插件、宏、预设、关于、更新、插件市场页面逻辑。 |
| 插件市场 | `GitHubHttp.cs`、`PluginMarketService.cs`、`PluginMarketView.cs`、`MarketIcon.cs` | 单一名单 `plugins.json`（schema v2）的 ETag/缓存读取，内嵌完整清单、Star、发布时间与几何矢量图标，无逐插件 GitHub API 请求；按已审核版本下载源码并校验哈希、安装记录和更新状态；市场二级页、主题化图标绘制、排序筛选、分页与行控件。 |
| 通用 UI 与主题 | `Theme.cs`、`ThemeCatalog.cs`、`ModernControls.cs`、`ModernInputs.cs`、`ModernDialog.cs`、`ModernList.cs`、`ListItems.cs`、`ListSelection.cs`、`MPopupMenu.cs`、`MScrollPanel.cs`、`ChipToggle.cs`、`Motion.cs`、`BlankClickFocus.cs`、`PathDisplay.cs` | 主题令牌与切换、自绘控件、输入与对话框、虚拟列表、菜单、滚动面板和动效调度。 |
| 键盘/鼠标视图 | `KeyboardPreview.cs`、`KeyText.cs`、`KeyVisual.cs`、`MousePad.cs`、`MousePoint.cs`、`CardFoldMotion.cs`、`FoldCaptureSurface.cs`、`GhostPlacement.cs` | 键位布局与键名解析、键帽/鼠标热区绘制、拖动浮层、折叠动画与鼠标点击坐标控件。 |
| 辅助窗体与宿主接口 | `AboutControls.cs`、`BrandIcons.cs`、`ConfigDialogs.cs`、`ProgramPickerForm.cs`、`TextReportForm.cs`、`UiHost.cs` | 关于页控件与品牌图标、配置/程序选择/文本报告窗口，以及 `IAppHost` 适配。 |
| 插件系统 | `PluginApi.cs`、`PluginRuntime.cs`、`PluginDispatcher.cs`、`DispatcherThread.cs`、`PluginSettings.cs`、`PluginSettingsSchema.cs`、`PluginSchemaSettingsView.cs`、`PluginSettingControls.cs` | 插件对外契约、扫描/信任/编译与加载、独立 STA 调度、设置存储、声明式设置 schema 及控件。 |
| 自动更新 | `UpdateService.cs`、`SelfUpdater.cs` | Release 双源查询、下载校验与整包文件收集；辅助更新清单、备份替换和整批回滚。界面流程位于 `MainFormUpdate.cs`，点击更新后无需二次确认即可完成下载、安装与重启。 |
| 启动项与系统集成 | `StartupManager.cs`、`ScheduledTaskCom.cs` | 计划任务启动规则、COM 注册/回读、旧启动项迁移与固定用途 UAC 辅助模式。 |
| 自检 | `SelfTest.cs`、`SelfTestHighOrder.cs`、`SelfTestUpdate.cs` | 配置与快捷键匹配、高阶宏调度、更新检查/清单/替换回滚等无界面检查。 |

## 开发说明

- 运行数据目录默认是 `%APPDATA%\CapsLockLite\`；`%APPDATA%` 不可写时依次回退到 `%LOCALAPPDATA%\CapsLockLite` 和当前用户临时目录。`settings.json` 保存配置，`error.log` 保存日志，`plugins\` 保存已导入插件与 `trusted.txt`。
- CLI：`--selftest` 运行自检；`--minimized` 最小化启动；`--apply-update=<manifest>` 与 `--startup-task=<...>` 是内部辅助模式。DEBUG 构建额外支持 `--demo=<name>` 开发演示参数，发布构建会忽略它。
- 插件契约与编写规范见 [PLUGIN.md](PLUGIN.md)，完整示例见 [samples/plugins/CapsLockLiteImeTools.cs](samples/plugins/CapsLockLiteImeTools.cs)。修改插件对外契约时需同步更新文档。
- 插件市场名单仓库：[jiekemt/CapsLockLite-Plugins](https://github.com/jiekemt/CapsLockLite-Plugins)；`plugins.json`（schema v2）内嵌过审插件的 `name`、`repo`、`added_at`、`stars`、完整 `plugin.json` 清单字段（含来源为 `plugin.json.icon` 的几何矢量图标）、`published_at`。客户端刷新市场只请求一次 `plugins.json`，不逐插件调用 GitHub API；安装时只下载名单已审核版本 tag 的 `plugin.cs` 并校验哈希。官方市场每日自动同步 Star，新版本经人工重新审查并通过 `approve-plugin` 工作流后才写入名单、向客户端分发。插件仓库的 `icon.png` 仅作为旧版客户端兼容保留。市场缓存与安装记录位于 `ConfigDirectory\plugin-market\`。
- 自检是构建冒烟检查，正常启动不会执行；可通过 `--selftest` 单独运行。

## 文档

- [SOURCE.md](SOURCE.md)：子系统实现说明与维护要点。
- [PLUGIN.md](PLUGIN.md)：插件对外契约与开发规范。
- [PACKAGING.md](PACKAGING.md)：发布包、源码包、插件包的内容与打包规则。
- [DRIVER-SETUP.md](DRIVER-SETUP.md)：可选 Interception 驱动后端的安装与排查说明。
- [CONTRIBUTING.md](CONTRIBUTING.md)：参与开发、提交 Issue / Pull Request 的流程。
- [SECURITY.md](SECURITY.md)：安全模型与漏洞报告方式。
- [CHANGELOG.md](CHANGELOG.md)：版本变更记录。

## 参与贡献

欢迎提交 Issue 和 Pull Request；参与前请阅读 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)。安全问题请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开提交 Issue。

## 隐私与许可

- 程序不收集遥测；仅在主动检查/下载更新、访问插件市场、按需安装注入驱动时访问 GitHub/Gitee（GitHub 更新清单在直链与 API 不可用时回退 jsDelivr CDN；插件市场优先读取 raw 直链，失败时依次回退 GitHub Contents API 与 jsDelivr CDN），以及按用户操作通过默认浏览器打开链接。
- 本项目采用 [MIT License](LICENSE)。
- 功能方向参考了 [Capslock+ 官方文档](https://capslox.com/capslock-plus/)（作者陈俊凯）；本项目为独立实现，不包含其代码或图标资源。
