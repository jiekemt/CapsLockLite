# 回退后定向恢复的功能

日期：2026-12-23。

## 当前源码口径

当前工作树以「潮汐折页动画与工具栏精简」为底，保留原工程文件结构，并按需求重新应用了以下三组非无缝改动。**没有恢复** `SurfacePresenter`、`SeamlessChrome`、外部阴影 `DialogShadow`、caption 自绘按钮/壳层命中路由和 GPU 原生入口。初始回退过程见 [ROLLBACK.md](ROLLBACK.md)。

定向恢复完成时 `src/` 共 **78 个 `.cs` 文件**：初始回退后的 76 个，加上恢复计划任务新增的 `ScheduledTaskCom.cs`、`SelfTest.ScheduledStartup.cs`。随后按用户要求精简自检，移除五个专项扩展测试文件（含 `SelfTest.ScheduledStartup.cs`），当前为 **73 个 `.cs` 文件**，仅保留 `SelfTest.cs` 作核心冒烟；生产功能文件与下列三组行为均不受影响。

## 1. 插件标记缩短

- `ListItems.cs` 的能力气泡文案由「可设置」恢复为「设置」。
- 条件不变：仅 `_plugin.IsLoaded && _plugin.HasSettings` 时绘制标记并预留其宽度；样式/间距/长名称省略逻辑保持最新作者源码，真实七插件的识别规则未改。

## 2. 删除预设不穿透

- `FavoriteLinks.cs` 恢复 `RemovePresetLocally(AppSettings, ShortcutPreset)`：只按引用从设置中移除该预设自身。
- `MainFormPresets.cs` 恢复最新作者实现：不再因预设内含收藏而拒绝删除；确认文字明确告知其中的收藏项会随此预设一起删除，不要求逐条取消收藏。
- 删除不调用单条收藏删除的跨列表传播，不改全局或其他预设的收藏副本、动作载荷、星标或顺序；单条收藏删除、编辑同步与只读触发键保护保持原行为。
- 定向恢复时曾在 `SelfTest.HostV2.cs` 恢复四条对应回归：允许删除含保护收藏的预设、只移除目标自身、不传播到其他收藏载荷/星标/组/顺序、旧引用重复删除为无操作。随后精简自检时移除了该专项测试文件；删除预设的生产实现保留。

## 3. 开机启动改为计划任务（含权限与迁移）

- `StartupManager.cs`、`ScheduledTaskCom.cs` 恢复最新作者实现；`Program.cs` 恢复固定用途 `--startup-task=` 辅助入口，但不带回 GPU 条件入口。
- 根任务 `\CapsLockLite`，当前用户作者/SID，`InteractiveToken`、`RunLevel=LeastPrivilege`、不保存密码，Task XML schema 1.2；唯一启用的当前用户登录触发器、唯一 Exec 动作为当前 EXE，`StartMinimized` 决定 `--minimized` 参数。
- 通过 Windows Task Scheduler COM `Schedule.Service` 直接注册、删除、回读核对；不调用脚本宿主、shell 或 `schtasks`。旧 Run 键值/启动脚本仅在显式开启迁移成功或关闭时清理。
- 程序仍为 asInvoker。普通权限直接注册/删除被拒为 `E_ACCESSDENIED` 时，仅由同一 EXE 的固定操作 `--startup-task=register|remove` 经 `ProcessStartInfo.Verb = "runas"` 发起可见 UAC；不接收任意脚本/路径。取消/拒绝/超时则任务和勾选不变；名称相同但指向异程序/异路径的任务不覆盖不删除。
- 启动时只读识别当前 EXE 且结构兼容的普通权限手工任务并接管为已启用，不回写；旧安装路径任务只在显式开启时原位升级。
- `MainForm.cs` 恢复新 `SyncStartup(bool adoptExisting = true)`、自动接管、旧项清理/错误显示与导入配置时的任务关闭处理；`MainFormSettings.cs` 的计划任务说明与失败回滚勾选逻辑保持最新作者实现。
- `build.ps1` 补充 `System.Xml.dll` 引用，以支持任务 XML 的回读与安全处理。
- 定向恢复时曾在 `SelfTest.ScheduledStartup.cs` 保留 **18 条**计划任务规则回归（定义/权限/触发器/动作/匹配/接管/幂等/参数更新/失败回滚/异程序保护/旧路径升级）。原 `SelfTest.SeamlessStartup.cs` 中的无缝几何测试没有恢复，也未保留该文件名。随后精简自检时移除了该专项测试文件；`StartupManager.cs`、`ScheduledTaskCom.cs` 与计划任务启动逻辑保留。

## 验收

- 三组恢复完成时（精简自检前）`dist/CapsLockLite.exe`：**769,536 bytes**，SHA-256 `edfff4273331f8e7b5c7f0cb65aabc247b4e2cd39dbe9aa0583f8673a5406a4f`；当时 `--selftest` 为 **197 PASS / 0 FAIL / 1 FATAL**，包括原 175 项、4 项删除预设回归、18 项计划任务回归。
- 精简自检的当前 `dist/CapsLockLite.exe`：**724,992 bytes**，SHA-256 `775c6e3cb3f3684dbaa7a1db65e28eca1ed7e6025305b3458fbb32e61bf38f7f`；`--selftest` 为 **90 PASS / 0 FAIL / 1 FATAL**，退出码 1。先移除五个扩展回归文件（阶段值 106 PASS、731,648 bytes），再按要求移除字幕排版插件的临时呈现测试（不涉及生产功能）；同期保留的界面文案精简把提示语收敛为短句，未改收藏同步、预设删除等行为。唯一 FATAL 始终是既有本机 `%TEMP%` 驱动安装测试目录 ACL 问题；未据此宣称全绿。
- 未执行真实任务注册/删除或实际 UAC 交互，也没有启动重建 GUI 实点插件气泡、删除确认框或设置开关。计划任务逻辑的验证来自作者自测的假后端/规则覆盖；真实 COM 与可见 UAC 需要交付后由用户环境实测，不把自测通过说成已完成真实系统写入。

## 证据

- 当前构建、精简后自测日志与最终打包输出在 `../rollback-evidence/`；初始回退证据同目录保留。自检精简前的完整仓库备份在 `../capslock_lite_work-backup-before-selftest-trim/`，被移除的五个专项测试文件可从那里取回。
- 回退前最新作者源码备份 `../capslock_lite_work-backup-seamless-v6-20261223/` 仍未动，本次三组功能从该备份中精确挑选恢复，未恢复其中无缝相关文件或改动。
