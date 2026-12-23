# 初始回退记录（历史阶段）

> **后续状态：** 本文件记录最初把工作树退回到无缝主窗之前的过程与当时验证结果。之后已按需求重新应用插件标记缩短、删除预设不穿透、计划任务开机启动及权限迁移三组改动；当前源码、文件数和二进制指纹以 [REAPPLIED-CHANGES.md](REAPPLIED-CHANGES.md) 为准。下文关于「当前/最终」的表述仅代表初始回退阶段。

初始回退日期：2026-12-23。

## 最终采用的回退方式

第一次回退错误地把 `CapsLockLite-unpacked/source/CapsLockLite` 的 178 个 `.cs` 整体搬进了 `src/`。这些文件不是打包时掺入的，而是 ILSpy 按类型拆分产生的：ILSpy 8/11 均把原工程的嵌套类型、独立类、partial 类分成了单独文件。例如原工程 `CardFoldMotion.cs` 含弹簧等多段实现，反编译后却分成 `CardFoldSpring.cs`、`MotionEase.cs`、`MotionHandle.cs` 等小文件；原工程 `MainForm*.cs` 等多个 partial 文件被合并成反编译版的单个 `MainForm.cs`。所以不能把 178 个文件直接当作原源码，也不能只取同名文件——那样会丢掉原工程的 partial 类和其他源文件。

本次纠正后的源码以回退前的 **原始工程 82 个 `.cs` 文件**为底稿，逐项撤销无缝主窗时期及同批发布前的改动：

1. 从原工程删除添加无缝主窗之后新增的 6 个源文件：`DialogShadow.cs`、`ScheduledTaskCom.cs`、`SeamlessChrome.cs`、`SurfacePresenter.cs`、`SelfTest.SeamlessStartup.cs`、`SelfTest.SeamlessV5.cs`。
2. 对其余 76 个原有源文件逐项回退。**55 个文件与回退前备份逐字节相同，未动**；21 个文件按目标旧版行为恢复。
3. 旧版原二进制及其反编译只用作行为对照：小改动直接在原工程源文件上撤回；被后续版本大幅改写的例程（MainForm 的壳层布局、重建/释放、窗口尺寸/消息循环、启动同步，Theme 调色板/标题布局，旧版 StartupManager）按旧版反编译逻辑恢复。`StartupManager.cs` 使用项目公开上游早先的原始带注释实现，旧版反编译和自测均验证其行为一致。
4. 目标时点的部分原始文本没有备份，因此这些被改写的例程不保证变量名/注释/排版与当时作者原件逐字节一致；恢复的是原工程文件结构、原始命名文件以及目标版本的行为。没有把反编译产物再次作为完整源码树交付。

主要回退内容：

- 移除自绘标题栏路由、圆角壳层 `ShellSurfacePanel`、caption 按钮、正常窗口矩形修正、外部柔影窗、`SurfacePresenter` 呈现/挂接/释放、`HasUnifiedSurface` 分支。恢复原生带标题栏的主窗、`WS_EX_COMPOSITED`、原 `_divider` 侧栏分隔、原主题配色与标签宽度；恢复主窗构造/布局/重建及生命周期。
- 模态基类 `MotionForm` 恢复成原来的简单 150ms 淡入；移除 `MotionChromeCloseButton`、caption 路由、圆角区域裁切和自我绘阴影。各对话框 `FormBorderStyle` 恢复为 `FixedDialog`；`TextReportForm` 恢复固定标题宽度。
- `Theme.cs`、`ThemeCatalog.cs` 移除仅有外层壳使用的 `ShellText*`、`ShellIcon`、`ShellButton*` 令牌，恢复晨雾瓷/曜石/石墨/燕麦等原侧栏、导航和内部表面色值；`DialogHeader` 恢复原宽度/返回逻辑。自助测试的原色值期望同步恢复。
- `Native.cs` 移除仅为切换事务/外部阴影添加的 `LockWindowUpdate`、`RedrawWindow`、`SetTransitionsDisabled`、`SetTopmost`、`SetCloaked`、`DwmFlush`。
- `StartupManager.cs` 回到 Run 注册表/启动文件夹实现；`Program.cs` 移除 `--startup-task=` 提权辅助入口及其注释；`MainForm.cs` 移除计划任务自动接管、任务关闭失败分支，恢复导入配置时的 `SyncStartup()` 和设置页原本文案/行为。
- 恢复“含收藏组合的预设不可直接删除”的原语义：删除 `FavoriteLinks.RemovePresetLocally` 及其调用；`MainFormPresets.cs` 恢复原保护分支和提示，布局也不再为 caption 预留高度。`MainForm.cs` 的删除逻辑/自测恢复。
- `Program.cs` 清除后加的 GPU 原生条件入口残留与条件编译方法（普通发布从未定义 `GPU_NATIVE`，不属于目标版本源码）。
- `PluginListItem` 能力标签恢复为旧文案「可设置」。

## 最终指纹与验收

- 最终 [src](../repo/src) 为原工程结构：**76 个 `.cs` 文件**，其中 55 个未改、21 个回退。没有新增的 1KB 反编译拆分文件。
- [build.ps1](../repo/build.ps1) 使用本机 .NET SDK 8.0.427 的 Roslyn `csc.dll` 编译原工程源码（目标仍为 .NET Framework 4.8），显式启用 `/deterministic+`，构建退出码 **0**。独立再次构建得到逐字节相同的 EXE。
- 最终打包所用程序：[dist/CapsLockLite.exe](../repo/dist/CapsLockLite.exe)，**747,008 bytes**，SHA-256 `24fcc6d04ec53eaae19a116be9275bb601c8d714dfbe3ab836956451d1e77960`。另存于版本化 Windows 发行包、源码包校验记录和便携包中的可执行文件均为此内容。
- 最终 `--selftest`：**175 PASS / 0 FAIL / 1 FATAL**，退出码 1；175 条通过断言与旧版原二进制的有序基线逐项一致。唯一 FATAL 仍是旧版已有、本机 `%TEMP%` 下 Interception 驱动测试安装器目录 ACL 的 `UnauthorizedAccessException`，不把它写成全绿。
- 新运行日志为 [dist/selftest.log](../repo/dist/selftest.log)；`dist/CapsLockLite.zip` 中唯一 EXE 和 `dist/CapsLockLite-SHA256.txt` 均更新为上述最终二进制。
- **未验证**：没有启动重建 GUI 做交互/截图验收（原程序使用正式配置目录且本机已有正式旧版在运行）；结论限于源码结构、编译和自测。

## 打包试跑

- 已执行 `package.ps1` 一次完成全套正常流程并复查产物；脚本调用同一 `build.ps1`，随后生成带版本号的发行包、源码包、插件截图包与 SHA-256 列表。
- 为了让回滚说明随源码包可读，`package.ps1` 的源码暂存复制列表加入了 `ROLLBACK.md`。打包脚本没有复制 `dist/`、反编译目录或 `rollback-evidence/` 到源码包。
- `CapsLockLite-v1.28.0-source.zip` 中 `CapsLockLite-source/src/` 正好 **76 个 `.cs`**，名称与 `repo/src` 完全一致，无遗漏、无额外拆碎文件；另有 `samples/` 下 2 个随包示例插件 `.cs`，不属于产品源码。
- 发行包包含本次最终 EXE；源码包、发行包、插件包的 SHA-256 与 `dist/SHA256SUMS.txt` 相符，CRC 检查无坏条目。原 `dist/` 下的旧版本归档和外层 `CapsLockLite.zip` 仍保留，其中便携包已更新为最终 EXE。

## 保留与证据

- 用户提供的 `CapsLockLite-unpacked/` 原样保留，190 条 SHA-256 复核无不匹配；它只作对照，不是当前源码树。
- 回退前 v6 热修复完整作者源码/发行物备份仍在 `../capslock_lite_work-backup-seamless-v6-20261223/`（180 文件，SHA-256 清单在同级 `.sha256`），未被改动。
- 可复查证据在 [rollback-evidence](../rollback-evidence)：原始旧版基线自测日志、最终重建自测日志、构建日志及最终源码树档案哈希。
- `README.md`、`README.en.md`、`SOURCE.md`、`CHANGELOG.md` 保留较新版本正文作历史记录，顶部已有回退提示；当前行为以实际 `src/` 与本记录为准。
