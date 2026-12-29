# CapsLock Lite 源码说明

版本：1.30.0
目标框架：.NET Framework 4.8  
界面：Windows Forms（自绘控件）  
构建方式：`build.ps1` 调用本机 .NET SDK 8 自带的 Roslyn `csc.dll`，目标仍为 .NET Framework 4.8。

## 构建

在 Windows 10/11 上运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

输出：

```text
dist\CapsLockLite.exe
```

`build.ps1` 自动寻找带 SDK 的 `dotnet.exe`（可用 `DOTNET_EXE` 环境变量指定），调用该 SDK 的 Roslyn 编译器；`/deterministic+` 使独立重建得到相同字节。编译器引用系统 .NET Framework 4.8 的运行时程序集（含 `System.Xml.dll`）。

如果系统没有 .NET Framework 4.8，请先安装运行库/开发包。

## 自检

```powershell
.\dist\CapsLockLite.exe --selftest
```

结果写入 `dist\selftest.log`。清理后的自检保留 147 项核心检查，只覆盖数据格式与核心路由：默认配置与导入导出、快捷键匹配/冲突/预设、组合键解析与输入钳制、指针固定与修饰键安全、插件 ID 与驱动安装器基础校验、高阶宏调度与导入导出、更新频率/版本解析、Release 双源选择、SHA-256/URL 白名单、`update.json` 清单、离线更新检查与回退、辅助更新清单与安装目录可写性。源码中保留 `SelfTest.cs`、`SelfTestHighOrder.cs`、`SelfTestUpdate.cs` 三个文件；历史上的一次性回归、UI 像素快照、按住节拍、宏 Runner 状态与合成注入账本专项测试已删除（需要时可在 git 历史中查回）。这些是面向开发维护的构建冒烟检查，正常启动时不会运行。注意 `TestDriverInstaller` 依赖 `%TEMP%` 下可创建嵌套目录，若宿主环境 ACL 限制 TEMP 写入会报环境性 UnauthorizedAccessException（其余测试在此之前已全部跑完）。

## 目录

```text
src/                   C# 源码
assets/                图标、Logo 与图标生成脚本
samples/plugins/       示例插件（输入法工具）
third_party/interception/  可选驱动后端的客户端库（x64 interception.dll）、许可与来源说明
app.manifest           DPI / Windows 版本清单
build.ps1              构建脚本
README.md              用户文档
PLUGIN.md              插件开发指南（对外契约）
LICENSE                MIT License
```

主要文件：

| 文件 | 作用 |
| --- | --- |
| `Program.cs` | 入口、单实例、DPI、异常处理 |
| `AppInfo.cs` | 用户可见版本号的唯一来源（`AppInfo.Version`） |
| `MainForm.cs` | 主界面、托盘、设置页、配置导入导出 |
| `MainFormKeyboard.cs` | 快捷键页的键盘区：修饰键筛选、键位选择与拖动搬运、收起动画、右键菜单 |
| `MousePad.cs` | 快捷键页右侧的鼠标卡片：直线多边形外框、五个热区、与键帽同源的状态/计数/右键菜单，以及与键盘之间的双向拖动 |
| `KeyboardPreview.cs` | 键盘布局模型（104 键、键位单位）、筛选规则、键帽文字适配、自绘键盘控件（含拖动浮层）。`MKeyboardView` 现在是带内边距的整张圆角卡片，`MKeyboardHeader` 作为子控件嵌在卡片内；卡片边距、标题区、折叠高度为内部常量，命中测试、拖动浮层夹取和动画裁切共用同一内容视口；折叠时保留紧凑标题条，键行自上而下显露。键距 `KeyGapUnit=0.055`，标准/加宽/加高键统一 `KeyVisual.CornerRadius` 的 8px 圆角，绘制键帽、阴影、落点环与幽灵共用该半径；数量徽标由 `KeyVisual.DrawBadge` 内缩到弧内。徽标字体由共享 `KeyVisual.CreateBadgeFont` 选 Segoe UI Semibold（约 `unit×0.155` 像素，回退 Segoe UI Bold），数字以 `GraphicsPath` 矢量轮廓抗锯齿填色并按轮廓边界居中；`KeyboardPreview.EnsureFonts` 不再另造字体 |
| `MPopupMenu.cs` | 自绘弹层菜单（`⋯` 菜单与下拉框共用） |
| `MainFormPlugins.cs` | 插件页：导入、重载、卸载、详情、设置页；设置页内未修饰的退格键等同「← 返回」（由 `PluginSettingsKeyboard` 判断，文本/数字/按键捕获控件与只读文本保留原语义） |
| `MappingEditorForm.cs` | 快捷键编辑、触发类型、动作参数 |
| `HotkeyManager.cs` | 低层键盘/鼠标钩子、Caps 层状态机、长按连发 |
| `ActionExecutor.cs` | 动作队列与具体动作 |
| `ActionCatalog.cs` | 动作目录（类目顺序、类型判定）、默认可连发能力、默认键位、插件动作注册 |
| `PluginApi.cs` | 插件对外契约：`IPlugin` / `IPluginAction` / `PluginContext` / `ActionParamKind` / 可选设置页接口 |
| `PluginRuntime.cs` | 插件目录、编译、校验、注册与执行 |
| `PluginSettings.cs` | 插件设置页的存储（每插件一个 JSON）与上下文实现；上下文实现可选 `IPluginThemedSettingsContext.Palette`，每次返回当前六主题的只读语义色快照 |
| `PluginSettingsSchema.cs` | 公开插件设置契约 v1/v2：`IPluginWithSettingsSchema`、Schema/Section/Field/Option/Action、`PluginSettingKind`（含 Slider/Color）、`PluginSettingEditor`、`IPluginSettingsSchemaController`、`IPluginSettingsPreview`、`IPluginThemeAware`、`PluginThemePalette`、`IPluginThemedSettingsContext`。v1 存储与控件行为保持；v2 只增加受控扩展 |
| `PluginSchemaSettingsView.cs` + `PluginSettingControls.cs` | v2 声明式插件设置的宿主验证与绘制：旧五类字段+MSlider/MColorField/MSegmented/底部 MButton 动作/PluginPreviewViewport 预览卡；宽页双列/窄页堆叠；`UseHostStorage=true` 写旧 settings.json，`false` 调控制器并规范化/失败回滚；动作成功通知 MainForm 重读动态 schema；逐回调隔离换肤通知。PluginSettingControls 承载 MSlider、色样与主题取色弹层、受边界约束的双缓冲预览视口 |
| `MScrollPanel.cs` | 插件设置页的滚动容器（自绘滚动条） |
| `Models.cs` | `AppSettings` / `KeyMapping` / `ShortcutPreset` 数据模型 |
| `ConfigStore.cs` | JSON 配置、日志、可写目录探测、字段归一化 |
| `FavoriteKeys.cs` | 记录级收藏规则：只有当前精确修饰组合标明且带动作的 `KeyMapping` 可收藏；按组合切换 `KeyMapping.Favorite`（同组合重复记录整组处理），保护查询与配置归一化；同主键其他组合互不影响 | 配套 `FavoriteLinks.cs` 定义规范化同步组目标、仅载荷复制、跨列表启用冲突预检；`MainFormFavoriteSync.cs` 负责原子启停、编辑穿透、删除计划/执行与 Undo；`MainFormHistory.cs` 对全局+全部预设做深快照，以稳定列表位置恢复当前实例，一次撤销覆盖所有受影响预设 |
| `FavoriteVisual.cs` | 「琥珀星描」绘制器（V1 配色）：深色静息低饱和拉丝黄铜、按住 Alt 才升为香槟金；浅色用透亮蜂蜜金、杏橙暖染与较轻的暖琥珀边影。`DrawBackdrop` 在文字/徽标前只铺半透明暖染与柔光，`DrawForeground` 再画细金线、星体、点亮环；规则键帽、不规则鼠标左右键轮廓裁切、肩部锚点、行内小星、星形光标、主题与减少动画均在此适配 |
| `Theme.cs` / `ThemeCatalog.cs` | 「潮汐层」六主题单一色源：`Theme.cs` 保留原深海曜石／晨雾瓷全部批准角色与标签令牌映射、`ClipToRounded`、字体/圆角/高度令牌和主题目录元数据；`ThemeCatalog.cs` 实现具名 `ApplyTheme` 及石墨／燕麦／赤陶／莓紫四套完整调色板，含每主题校准的 `KeyBoundFace`。`Theme.Choices` 与 `Theme.NextId` 按燕麦、石墨、晨雾瓷、深海曜石、赤陶、莓紫排列；`ThemeIds.Default`／无 ThemeId 的旧浅色迁移／新安装默认均为燕麦，已保存具名值不重写。`Theme.IsDark` 仅表示当前主题明度，不再是可选模式 |
| `ModernControls.cs` / `ModernInputs.cs` / `ListItems.cs` | 自绘按钮、开关、导航、分段、输入字段、提示条与所有列表变体的角色化绘制；导航活动态、选中行、语义标签与输入底全部取自 `Theme`。`MSegmented` 外轨半径 `RadiusControl`，内胶囊/悬停按外半径减 1.5px 同心；`MThemePicker` 是外观页六张主题自绘预览卡（各自真实色板、选中勾、悬停、方向键/Home/End） |
| `ModernInputs.cs` / `ModernDialog.cs` | 圆角输入框、数字框、多行文本、只读文本视图，以及替代系统提示框的提示/确认对话框 |
| `MouseKeys.cs` | 鼠标触发的伪键码（`0x0E01`–`0x0E05`），超出键盘钩子上报范围，不会与真实按键冲突 |
| `MouseHook.cs` | 低层鼠标钩子（`WH_MOUSE_LL`），只翻译左/右/中键与垂直滚轮，其余事件原样放行 |
| `MousePoint.cs` | 「鼠标点击」参数（按钮 + 虚拟屏幕坐标）、抓取坐标时的窗口移屏与按键确认 |
| `ModernList.cs` / `ListItems.cs` / `ListSelection.cs` | 自绘虚拟列表（多选、拖动排序、行内开关、右键菜单事件）、各页面的行与选择模型 |
| `KeyText.cs` | 键名格式化与解析（`Caps + Alt + E`）；方向键存为 `↑ ↓ ← →`，解析同时认字形与 `UP/DOWN/LEFT/RIGHT` 英文名；小键盘存为 `Num 7`，`TryParseNumpad` 同时认 `Num 7` / `Num7` / `NumPad7` / `小键盘 7` |
| `MappingConflicts.cs` | 重复组合键检测 |
| `MainFormSettings.cs` | 设置页（外观 / 行为 / 启动与数据；「注入驱动」行提供驱动的下载安装与卸载入口） |
| `MainFormMacros.cs` | 宏动作页：列表、新建/编辑、导入导出、运行与结束 |
| `MainFormHistory.cs` | 快捷键页的撤回/重做快照栈（`Ctrl+Z` / `Ctrl+Y`，键盘与列表共用） |
| `MainFormPresets.cs` | 快捷键页的程序预设：预设选择器（挂在内容区右上角）、切换、新建/仅复制全局收藏、绑定与解绑、删除、前台程序提示 |
| `ShortcutPresets.cs` | 前台程序识别（`ForegroundApp`）与「当前用哪张快捷键表」的判定（`ShortcutSets`） |
| `ProgramPickerForm.cs` | 绑定程序对话框：运行中的窗口列表 + 搜索 + 浏览 exe |
| `MacroEditorFormNew.cs` | 当前宏编辑页：标准宏一份步骤列表；高阶宏的三个阶段卡及各自步骤列表，共用剪切/复制/粘贴、拖动排序、步骤注释、撤回/重做、执行后返回鼠标原位置 |
| `MacroEditorForm.cs` | `LegacyMacroEditorForm`：旧标准宏编辑页，保留但不再实例化 |
| `HighOrderMacroSession.cs` | 高阶宏纯状态机（无 UI、无注入、无 IO）：Press → Hold → Release 时序、等待首按、松开挂起与循环节拍 |
| `Macros.cs` | 宏文件（`.clmacro`）读写及 v1/v2 兼容、依赖导出、整批导入重映射、命名/绑定计数/嵌套校验 |
| `MacroRunner.cs` | 宏执行器：标准帧栈、延时与次数、嵌套保护；高阶宏的输入线程调度及阶段状态通知 |
| `Models.cs` / `ConfigStore.cs` 中的 `Macro` / `MacroStep` | 宏与步骤的数据模型，以及配置归一化 |
| `ConfigDialogs.cs` / `ActionPickerForm.cs` | 配置文本 / 导入导出对话框、动作选择器（原生·插件·宏筛选） |
| `Native.cs` | Win32 P/Invoke、SendInput 批量结构、窗口工具 |
| `InputSink.cs` | 注入抽象：`IInputSink`、系统注入实现 `SendInputSink`、选择与回退路由 `InputPipeline` |
| `InterceptionSink.cs` | 可选的驱动注入后端（Interception 过滤驱动，动态查找 `third_party/interception/x64/interception.dll`，发布时随包放在 exe 旁） |
| `DriverInstaller.cs` | 按需下载并安装 Interception 驱动：固定 URL + SHA-256 校验、解压后以管理员权限运行安装器、临时目录用完即删（发布包不带安装文件，见 `PACKAGING.md`） |
| `SyntheticLedger.cs` | 「本程序注入的按键」账本：驱动注入没有 `dwExtraInfo` 标记，靠它避免 Caps 层吃掉自己的输出 |
| `StartupManager.cs` / `ScheduledTaskCom.cs` | 计划任务启动规则、COM 注册/回读、旧 Run 项迁移、校验与固定用途 UAC 辅助模式 |
| `SelfTest.cs` / `SelfTestHighOrder.cs` / `SelfTestUpdate.cs` | 无界面核心自检：默认映射、配置导入导出、快捷键匹配/冲突/预设、按键文本与输入钳制、指针固定与修饰键对账、插件/驱动基础校验；高阶宏调度、嵌套与导入导出；更新频率与版本解析、Release 双源选择、SHA-256/URL 白名单、`update.json` 清单、离线更新检查与回退、辅助更新清单读写。一次性回归、UI 像素快照、按住节拍、合成注入账本与 Runner 状态专项测试已清理 |
| `HoldCadence.cs` | 宏步骤按住节奏的共享调度。首个按下已由调用方发出；从首次按下起每 33ms 重发一次按下，到 `holdMs` 停止，迟到就把下一拍重排为当前时间 +33ms，不补发错过的节拍。只负责主输入重复，唯一抬起和修饰键由 `ActionExecutor` 的调用层 `finally` 收尾；支持 `Func<bool>` 取消判断提前结束。 |
| `HoldInterrupt.cs` | 线程安全的按住取消信号：`Cancel()` 幂等并唤醒 `Wait(ms)`，让钩子线程的松开能立即唤醒输入线程上正在重复按住的步骤 |

## 维护要点

### 触发类型

每个 `KeyMapping` 有：

```csharp
public string TriggerMode { get; set; } // "once" 或 "hold"
```

- `once`：按下单发，按住不重复。
- `hold`：按住约 450ms 后每 33ms（每秒 30 发）重复一次，松开主键或 Caps Lock 停止。`input.keys` 走物理长按：`HotkeyManager` 抛 `HoldStarted`/`HoldRepeated`/`HoldEnded`，`ActionExecutor.BeginKeyHold` 只发 keydown（先按 Ctrl/Alt/Shift/Win 修饰，再按主键），`RepeatKeyHold` 只补 keydown，`EndKeyHold` 才发唯一一次 keyup——两条路径共用 `Native.SendKeyState`（单条 SendInput，不带 KEYEVENTF_KEYUP 或带）。其他可连发动作仍走 `ActionTriggered` 重复执行。节奏不能交给 `System.Windows.Forms.Timer` 的 `Interval`：系统时钟粒度约 15.6ms，`Interval=33` 实际会落到 46.8ms（每秒 21 发）。连发阶段用 `timeBeginPeriod(1)` 提高时钟精度，定时器只负责唤醒（`Interval=1`），是否到期由 `Stopwatch` 累加 33ms 判定，退出连发时 `timeEndPeriod(1)` 还原。
- `ActionDef.Repeatable` 表示动作是否具备连发能力；不适用的动作在编辑器里置灰。
- 归一化逻辑在 `ConfigStore.Normalize`：可连发动作缺省为 `hold`，不可连发动作强制为 `once`；滚轮主键没有抬起事件，`NormalizeMappings` 也会把它强制成 `once`，编辑页在 `UpdateModeState` 里同样会置灰“按住连发”。

### 快捷键页的键盘区

键盘区是快捷键页的主体，不再是独立页面：工具栏（搜索 / 新增 / ⋯）→ 键盘区 → 列表。

- 布局在 `KeyboardLayout.Create()` 里用「键位单位」描述（1 = 一个标准键宽，整块键盘 22.5 × 6 单位），控件按自身宽度等比缩放，104 个键的相对位置只有这一份数据；改布局只改这里。
- `MKeyboardView` 只负责绘制与命中：外部通过 `SetMappings` / `SetFilter` / `SetSelectedKey` 喂数据，事件（`SelectionChanged` / `KeyActivated` / `ModifierToggleRequested` / `KeyContextRequested`）回到 `MainForm`。控件里不要直接读 `_settings`。
- 筛选语义是「精确组合」：选中后只有五个布尔值与所选完全一致的映射才命中，所以只选 Caps 不会点亮 `Caps + Alt` 的键，每个键位同一时刻至多一条动作。键盘用 `KeyboardFilter.Exact`，列表用 `KeyboardFilter.Matches`（空选仍显示全部）——两处语义不同是有意的，别合并。
- 五个修饰键就是筛选开关（没有额外的复选框行）：键位命中只看 `KeyMapping.Key & Keys.KeyCode`（`\` 键额外接受 `OemBackslash`，兼容 ISO 布局）。选中的修饰键画斜线遮罩，与「该键位有快捷键」的实色高亮区分，两者不要共用一个画法。点选修饰键同样是一次新的选择：`ToggleKeyboardFilter` 会先把 `_selectedKey` 清空并去掉键帽选中环，再刷新列表，这样「点修饰键」和「点另一个主键」的手感一致。
- 空选不是空白：`Recompute` 同时统计 `_capAllCounts`（该键所有组合的数量，供总览）与 `_capCounts` / `_capEnabled`（当前精确组合的命中数与启用数）。总览给用到的键加一层浅强调底色，所有键（含 Space）统一在右下角画 `DrawCountBadge` **正圆**小徽标写数量（`_unit < 34` 时徽标隐藏，避免压住 1u 键的字母，只保留底色）。这个状态可以点选主键把列表筛到该键；双击不进入编辑，两次点击都执行切换（`ApplyLeftClick` 只在已选修饰键时才保护第二次点击），右键直接返回，编辑仍要先选修饰键。
- 停用（`Enabled == false`）的组合键：`_capDisabled` 为真时画灰底 + `DrawDisabledMask` 的**反向**斜线（修饰键是 `/`，停用是 `\`），动作名也跟着变灰；不要复用 `DrawModifierMask`，也不要用实色强调，否则和「启用」分不开。
- 键盘区可以收起/展开：`KeyboardContentHeight` 算自然高度，`LayoutKeyboard` 读 `_keyboardProgress`（弹簧 openness，0=收起，1=稳定打开）并应用 `CardFoldMotion.Frame/KeyboardTrailDown/KeyboardVeil`。`CardFoldSpring`（ω₀=24、ζ=0.82）由 `Motion.AnimateSpring` 在唯一 UI 计时器上按真实经过时间积分子步；`ApplyKeyboardProgress` 每帧只重排快捷键页，标题的 `ChevronProgress`、边框速度提示光与底缘渐隐同步。再次触发会把当前值与速度交给新弹簧保留动量。键盘始终按完整 `LayoutHeight` 放在裁剪宿主内，位移仅至多 12 逻辑像素，不压扁键帽。减少动画时一次落到精确端点。
- 鼠标与键盘共用 `CardFoldMotion`：`_mouseProgress` 是 0=30px 停靠轨、1=展开的同一展开度；`LayoutKeysPage` 用 `Frame` 连续算宽（打开末段可轻微回弹）并把 `ContentFollow`、`MouseTrailRight` 交给 `MMousePad`。`MousePad` 的 `Openness/ContentFollow/TrailOffset/FoldEnergy/FoldInteractive` 驱动单张圆角卡、完整尺寸轮廓的滞后、末段整图淡入、标题交叉淡化与固定右上折返箭头；旧的 `_mouseRailProgress` 二段队列已删除。两种表面均只有稳定打开才允许热区交互，窄窗隐藏鼠标不占列表宽度。
- 键盘只响应鼠标：键位不接受键盘输入，也不抢焦点（`TabStop = false`，`OnMouseDown` 不再 `Focus()`），所以不会和动作编辑器的按键捕获打架；随该功能一起删掉了 `Native.DetachInputMethod`。
- 键位拖动搬运：仅当已选修饰键、且该键在当前组合下有动作时，按下 `ArmDrag`（4px 阈值），超过后 `Capture = true`。卡片位置在 `OnMouseMove` 里直接等于指针（`_dragRender = _dragPoint`，不做插值）——任何平滑都会读成「不跟手」；重绘只失效「旧卡片 ∪ 新卡片 ∪ 源键 ∪ 目标键」的包围盒（`InvalidateDrag`/`DragDirtyBounds`），配合 `ControlStyles.Opaque` 避免整块键盘每帧重画。卡片就是源键的 `TopFace`：尺寸、圆角与键帽完全一致（`DragGhostRect` 直接返回该矩形），位置为「指针 − `_dragGrab`」（grab 以 face 为原点），不按文字宽度放大；键名行不画、但仍占高度，动作名用该键自己的 `KeyActionLayout`（`DrawActionKey(..., hideSymbol: true)`）在原位置、原字号绘制。绘制分三层：源键帽压 `Background` 170 蒙层、目标键 42 透明 `Accent` 填充 + 2px 边框、指针处画带 3px 阴影的卡片。松手要先把 `_dragFrom/_dragTo` 存成局部变量，再 `EndDrag()`，再 `RaiseKeyDrag(from, to)`——`EndDrag` 会清空字段，先读字段只能拿到 -1（表现为「拖了没反应」）。`OnMouseCaptureChanged` 捕获丢失按落位处理，`Esc` 由 `MainForm.ProcessCmdKey` 调 `CancelDrag()`。业务侧 `MoveKeyBindings` 只改 `KeyCode`；目标已有同组合时 `MDialog.Confirm` 确认后覆盖，然后 `SaveAndApply + RefreshList` 并提示搬运条数。
- 键位剪贴板：`MainFormKeyboard` 里的 `_keyClipboard` 保存 `KeyMapping.Clone()`（应用内剪贴板，不碰系统剪贴板）。`Ctrl+X/C/V` 由 `MainForm.ProcessCmdKey` 转到 `CutKeyBindings/CopyKeyBindings/PasteKeyBindings`，仅在快捷键页、已选修饰键与键位、且焦点不在搜索框时生效；列表里**自动选中**的那一行不会截走它，只有用户自己选中的行才优先（原因见下文「两条剪贴板」）。右键菜单在「编辑/停用/删除」后追加「剪切 / 复制 / 粘贴到 X」（`AddItem(text, shortcut, click, enabled)`，无内容或空剪贴板时置灰）。粘贴时逐条克隆并重新分配 `Id`、改 `KeyCode`，同时把修饰键改写成**当前筛选的组合**（`Caps = true`，`Ctrl/Alt/Shift/Win` 取 `_filter*`），所以能在 Caps 层复制、切到 Caps + Alt 再粘贴；`!_filterCaps` 时拒绝并提示。目标已有同组合先确认覆盖，然后 `SaveAndApply + RefreshList`，状态栏用落位后的 `TriggerText`。
- `Del` 和剪贴板一样是页面级命令：`MainForm.ProcessCmdKey` 在快捷键页（焦点不在搜索框）处理 `Keys.Delete`，有选中行走 `DeleteSelected()`，否则 `HasBindingTarget` 为真时走 `DeleteKeyBindings()` 删除当前键位上的全部组合并确认。`SwitchPage("keys")` 结尾会把焦点交回 `_list`——早期切页后焦点留在侧栏，`Del`/`Enter`/方向键全都不响应，只能先点一下列表。
- 快捷键页的撤回是**整页快照**：`MainFormHistory.cs`（`partial MainForm`）保存 `List<KeyMapping>` 深拷贝，`PushMappingUndo(label)` 在每个改动入口（新增、编辑、删除、启停、排序、搬运、剪切、粘贴、恢复默认、导入、重载）落栈，`Ctrl+Z` / `Ctrl+Y`（`Ctrl+Shift+Z` 同为重做）由 `ProcessCmdKey` 统一转给 `UndoMappings`/`RedoMappings`，列表与键盘共用一条历史。撤回时把快照克隆回 `MappingList`（当前预设的列表，见下一条）再 `SaveAndApply + RefreshList`，栈上限 50 条；导入、`ReloadFromDisk` 与切换预设会 `ClearMappingHistory()`，避免旧快照把另一张表的行复活。
- 程序预设就是「另一张快捷键表」：`AppSettings.Mappings` 仍是全局表，`Presets` 里每项是一个 `ShortcutPreset { Id, Name, Process, Mappings }`。`ShortcutSets.Active(settings)` 用前台窗口的进程名（`ForegroundApp`：`GetForegroundWindow` + `GetWindowThreadProcessId` + `Process.ProcessName`，按窗口句柄缓存）挑表：命中的预设表替换全局表，未命中或未绑定都回落到全局表；`HotkeyManager.FindCapsMapping` 走 `ShortcutSets.Active`，冲突统计走 `ShortcutSets.All`（全局 + 每个预设），宏的「绑定数」也按全部表累加。页面上的 `_activePreset` 只决定**正在编辑哪张表**（`MappingList`），与自动切换无关。进程名比较必须两侧都过 `ConfigStore.NormalizeProcessName`（去目录、去 `.exe`）且忽略大小写，`code.exe`、`Code.EXE`、完整路径才等价。
- 预设的归一化在 `ConfigStore.NormalizePresetList`：每项补齐 Id、名字裁剪到 60（空名字回落到进程名或「未命名预设」）、`Mappings` 复用 `NormalizeMappings`，同一个程序只允许一个预设——后来者保留快捷键但把 `Process` 清空（「解绑而不是丢表」）。`ConfigVersion` 因此升到 6，但没有旧数据迁移：老配置只是多一个空的 `Presets`。导入/导出整份 `AppSettings`，预设与绑定关系自然随行。
- 绑定程序的入口只有两个：新建预设时立刻弹 `ProgramPickerForm`（只复制全局表里的收藏快捷键、`Process` 留空，取消就保留一个未绑定预设），以及预设菜单里的「绑定 / 更换程序…」。对话框列出有主窗口的运行中进程（排除自己），并标注「已绑定「X」」；也接受「浏览…」选 exe。改绑到已被别的预设占用的程序要先确认，确认后旧预设解绑。对话框底部的页脚按钮**不能再用固定 `S(88)`**：宽度逐项 `Math.Max(S(88), Theme.Measure(文字, Theme.BodyStrong).Width + S(30))`，再按 `gap = S(8)` 从右往左排（`okLeft = right - okWidth`、`cancelLeft = okLeft - gap - cancelWidth`、`browseLeft = cancelLeft - gap - browseWidth`）；状态标签宽度由 `browseLeft` 反推（`browseLeft - S(12) - S(24)`，最小 `S(120)`）。固定宽度会让「浏览…」在字体稍宽时被 `EndEllipsis` 裁成残缺笔画，状态标签再按固定 `S(360)` 摆还会盖住按钮文字。`MacroEditorForm` 与 `MappingEditorForm` 里的「浏览…」按钮同样改成按实测宽度摆放。`MButton` 的 `Subtle` 样式现在填父级底色（`ParentSurface()` 向上找第一个不透明背景）而不是留透明：ClearType 画在透明控件上会留下彩色边纹、字形显得比同类细。
- 键帽上的动作名由 `KeyActionText.Layout` 逐键计算（104 个键都算，不是只算已有映射的键）：先用 `KeyLabel.Plan` 得到标签行，再按该键实际宽高从 `BuildLadder` 的像素字号阶梯（0.30u → 0.11u，不低于 6px）里挑最大的能放下整串的字号；整串放不下就用同一字号截断到最宽前缀 + `…`（`Ellipsize`），连 6px 动作行都排不下才整条不画。数字键的标签就是「符号 + 空格 + 数字」一个字符串，交给同一套居中标签绘制，动作名另起一行；多词键名（Page Up）仍可拆两行，必要时缩成一行。`EnsureLayouts` 只在尺寸/数据变化时重跑，绘制只读结果。
- 键帽文字的纵向排版按**实测行高**（`TextRenderer.MeasureText("国Ag", font).Height`）逐行累加，不能用 `Font.Height`（雅黑行框比 em 大 40%，用它排两块文字必然重叠或截断）。标签行与动作行之间不留额外间距：1u 键的总高度只差 1px，留了就会把本来能显示的动作名挤掉。动作名已预量宽度，绘制时不再用 `EndEllipsis`——GDI 对居中文本的省略号会切字。两行式键名（`Page Up`、`Page Down`、`Num Lock`）的行框同样必须等于实测行高：`MKeyboardView.TwoLineRowHeights` 返回两行各自的行高，整块在键面内居中；早期按「可用高度 × 0.42 / 0.58」切分，第一行只有 14px 左右，`g`、`q`、`p`、`y`、`j` 的下伸部分会被行框裁掉（`Page` 的 g 钩子缺一块就是这么来的），而 `TextFormatFlags.Top` 会在行框底部硬裁。
- 双击键位直接进入编辑：`KeyActivated` → `ActivateSelectedKey`，单条组合直接打开 `MappingEditorForm`，多条先弹 `MPopupMenu` 选择，键上没有组合时直接走 `AddMappingForKey`（新建到该键位）。双击窗口是 300ms 的短窗（`MKeyboardView.QuickDoubleClickMs`），第一次点击在 `OnMouseUp` 的 `ApplyLeftClick` 里记下「键帽 + 时间戳」，`OnMouseDoubleClick` 用 `IsQuickSecondClick` 只认这个标记（系统的 `WM_LBUTTONDBLCLK` 窗口约 500ms，太长）；`ApplyLeftClick` 的「第二次点击不切掉选中」也用同一个窗口。在选中修饰键的状态下，按在「有绑定」的键帽上会先 `ArmDrag`（按下不立刻算点击，松手没移动才算），因此 `ArmDrag` 绝不能清掉这份点击记录，否则第二次按下就接不上双击；记录只在拖动真正完成时（`OnMouseUp` 的 moved 分支、`OnMouseCaptureChanged` 补完 drop）清空。激活前 `ActivateCap` 会重新落一次选中：双击的第一下、或者拖动后残留的选中都可能已经被切掉，若不重设，`ActivateSelectedKey` 会拿着 `Keys.None` 直接返回（这就是「拖动搬移后双击没反应」的根因）。空选态（未选修饰键）双击仍是两次普通点选，不进入编辑。
- 编辑复用列表的 `MappingListItem`、`ToggleRow`、`DeleteRow`，新增走 `AddMappingWithDraft`（按当前修饰键与选中键位预填）。`RefreshList()` 末尾调用 `RefreshKeyboard()` + `UpdateKeyboardSummary()`，所有改动路径自动同步，不要在别处再写一遍。
- 键帽字号是**像素字号**、随键宽缩放（`KeyLabel.CreateFonts`，7.5/6/5 的老方案已废弃）：布局单位是像素，而点值字体会按系统 DPI 放大，在 120 dpi 上比键帽大 25%，必然截断。`KeyLabel.Plan` 按「完整 → 小一号 → 再小一号 → 空格换行 → 省略号」选择，自检 `KeyboardLabelAudit` 用同一套规则遍历 560–1600 像素页宽（每 20px 一档），任何一个键名落到省略号都算失败。
- 动作名有两条自检线：`KeyboardLabelAudit.ActionProblems` 按页宽扫描全部 104 个键的合成布局，`MKeyboardView.LayoutProblems` 再按控件的真实像素矩形复核一遍。只测其中一条会漏掉「审计按单位算、绘制按取整后的矩形算」这类偏差。
- 截图核对用 `--demo=keycaps`（Caps 筛选）、`keycombo`（Caps+Alt）、`keykey`（单键）、`keycollapsed`（收起）、`keymid`（动画中间态）、`keysmall`（最小窗口）、`keylarge`（大窗口）、`keymenu`（展开 ⋯ 菜单）；`--demo=min` 只缩窗口。这些入口只在 `DEBUG` 构建中编译（`build.ps1` 默认不定义），发布版解析不到 `--demo`，也不存在 `--demo=import`。

### 鼠标卡片

- 快捷键页的列表右侧是 200px 宽的鼠标卡片（`MMousePad`），与列表同高；列表相应收窄 200px。卡片可折叠成 30px 窄条，收起后列表恢复全宽；页面宽度不足 860 逻辑像素时卡片整体让位，不让列表被挤窄。
- 外框是 12 个顶点的直线多边形（`BodyOutline`，150×210 单位空间），左/右键的热区直接复用同一轮廓、整体内缩 2 单位，滚轮列在 57–93 之间按 2 单位缝分三格。几何在 `EnsureGeometry` 里按卡片尺寸等比缩放并缓存，命中测试用 `GraphicsPath.IsVisible`（斜肩不能按矩形判定）。
- 状态与键帽同源：`ComputeState` 统计该热区在当前修饰键组合下的总数/精确数/启用数；配色、文字色、停用斜线、悬停提亮、计数徽标统一走 `KeyVisual`（`KeyVisual.cs`），键帽的 `DrawKey` 与鼠标卡片调用同一组函数，因此两边的状态画法不会漂移。徽标直径/字号/内缩直接取键盘的键位单位（`BadgeUnit`），与键帽徽标分毫不差。选中环用 `TextPrimary`，拖放目标用 `Accent` 2px 环。
- 交互与键帽一致：点选筛选（第二次点选取消，双击的第二下保持选中）、双击编辑、右键菜单走同一个 `ShowKeyboardMenu`、Del/Enter/Ctrl+X/C/V 仍按 `_selectedKey` 生效。
- 3D 与文字：热区多边形当「格子」，可见键面 = 格子按 `min(格子高*0.10, max(1.5, 键位单位*0.06))` 削掉底部；阴影带 = 键面下移一个深度，只有键面被描边，所以阴影落在键面之外。标题/动作名直接复用键盘的 `KeyLabel.CreateFonts` + `KeyLabel.Plan` + `KeyActionText.Layout`（`KeyVisual.DrawLabel` / `DrawActionLayout`），字体阶梯、字重、两行/省略规则与键帽完全相同；动作名只在选中修饰键后绘制。
- 跨区拖动：拖动源在指针离开自己的范围后不再绘制浮卡（子控件只能画在自己范围内），改为每帧抛 `DragPointerMoved(title, action, screen, outside)`，页面把它转给指针所在的另一块界面（`SetExternalDrag`），由那一侧画同一张浮卡（阴影 + 面板 + `Accent` 2 边框 + 强调色标题/动作）。两个方向的落点仍然都调用 `MoveKeyBindings`。
- 双向拖动：键盘拖动时 `MKeyboardView.OnMouseMove` 发现指针离开板面就通过 `ExternalDropTarget` 问鼠标卡片落点，命中后 `SetExternalDrop` 高亮并抛 `ExternalTargetChanged`；松开走 `KeyDragDroppedExternal`。反向由 `MMousePad` 自己捕获鼠标、用 `ExternalDropTarget` 问 `KeyAtScreen`，键盘用 `SetExternalDropKey` 高亮。两个方向最终都调用同一个 `MoveKeyBindings(from, to)`，所以冲突确认、撤销快照、自动选中目标键的行为完全一致。
- 键盘的导航键区（PrtSc/Ins/Del 与方向键）在 15.25u 起排：左侧与主键区、右侧与数字小键盘都留 0.25u，之前从 15.5u 起排会贴着数字小键盘。

### 快捷键列表

`MListView` 是自绘列表（行自己画，滚动条画在控件内部）。交互事件：`ItemActivated`（左键双击 / Enter）、`ItemToggleRequested`（`Space` / 行尾开关，`ToggleHotspotIndex` 指出被点的那一行）、`ItemDeleteRequested`（`Del`）、`ItemContextRequested`（右键）、`EmptyContextRequested`（右键落在空白处）、`ItemsReordered`（拖动结束，参数是 `MListReorderEventArgs`）。右键先选中该行再抛 `ItemContextRequested`，由 `MainForm.ShowListMenu` 弹出与键盘同一套 `MPopupMenu`（编辑… / 停用·启用 / 删除 / 新增快捷键，多选时换成「…选中 (n)」一组）。

- 多选由 `ListSelection.cs` 的 `MListSelection` 维护：Ctrl 点选切换、Shift 连选、Ctrl+A 全选、方向键配合 Shift 扩展；`MultiSelect` 与 `AllowReorder` 默认关闭，只有快捷键页与插件页打开，`ActionPickerForm` / `ConfigDialogs` 这类选择框仍是单选。
- 拖动排序：按在选中行上移动超过 4px 才进入拖动；整块跟随指针（15ms Timer + 插值），其余行动画让位，插入位置用强调色横线标出，靠近上下边缘自动滚动。**拖动只存在于左键按住期间**：`StartDrag` 设 `Capture`，`CommitDrag` / `CancelDrag` 释放；动画帧里还会查 `Control.MouseButtons`，鼠标被别的窗口抢走或松开事件丢失时立刻落位，`OnMouseCaptureChanged` 与失焦也提交。松手点（`OnMouseUp` 的 `e.Location`）就是落点。纯算法放在 `MListReorder`（`TargetStart` / `MoveIndex` / `Move<T>`），动画与命中都在 `MListView`。
- 行尾开关只作用于该行（`ToggleHotspotIndex`），不会把多选里的其它行一起翻掉；批量启停走右键菜单。
- 两条剪贴板（`MainForm.ProcessCmdKey`）：**用户自己选中的行**优先（`CopySelectedRows` / `CutSelectedRows` / `PasteRows`，纯逻辑在 `MappingClipboard`）；否则有键位选中时走键位剪贴板（`CopyKeyBindings` / `CutKeyBindings` / `PasteKeyBindings`）；两者都没有才落到「列表自动选中的那一行」。所以必须区分「用户选中」与「自动选中」（`_listSelectionFromUser`；`RefreshList` 重填选择时用 `_listRefilling` 屏蔽自己触发的 `SelectionChanged`）：键盘是纯鼠标控件，从不抢焦点（`TabStop = false`），点完键帽焦点仍在列表，而 `RefreshList` 又总会自动选中第一行——若那一行也算数，键位上的 `Ctrl+C` 会被它截走，键位剪贴板永远填不上（历史 bug：键位上复制后粘贴提示「剪贴板是空的」）。行粘贴生成新 id、插在最后选中行之后（无选中时用剪切位置，再退化为末尾），`MappingClipboard.InsertIndex` 负责这个位置规则，自检 `row paste lands right after the anchor` 锁住。
- 右键是菜单手势，绝不能顺手切换开关或开始拖动滚动条：`OnMouseDown` 里右键分支必须在开关命中之前返回。
- 右键落在空白处（`IndexAt` 返回负数、且不在滚动条区域）时不改选择，只抛 `EmptyContextRequested`；快捷键页弹「新增快捷键 / 全选 / 搜索快捷键… / 刷新列表」，插件页弹「导入插件… / 重新加载插件 / 打开插件目录 / 全选」。
- **WinForms 的 `OnMouseDoubleClick` 对右键双击同样会触发**（`WM_RBUTTONDBLCLK` → `MouseDown(Clicks=2)` + `MouseDoubleClick(Button=Right)`），所以每个双击处理器都要先判 `e.Button == MouseButtons.Left`，否则右键双击会直接打开编辑页。

### 输入控件与对话框

界面里不再直接用原生 `TextBox` / `NumericUpDown` / `MessageBox`：原生输入框是方角、系统滚动条带箭头，原生数字框带系统上下箭头，和自绘界面放在一起非常割裂。

- `ModernInputs.cs`：`MTextBox`（圆角外壳 + 内嵌无边框 `TextBox`，聚焦时强调色描边）、`MTextArea`（多行，内嵌 `ScrollBars.None`，右侧自绘 6px 圆角滚动条，用 `EM_GETFIRSTVISIBLELINE` / `EM_LINECOUNT` / `EM_LINESCROLL` 同步滚动）、`MNumberBox`（完全自绘的数字框，右侧自绘上下箭头，支持滚轮、方向键与按住连续步进）、`MTextView`（只读换行文本 + 自绘滚动条，插件详情与 JSON 预览用）。
- **原生标题栏统一跟主题**：`MotionForm.OnHandleCreated` 在 `base.OnHandleCreated` 之后调用 `Native.SetDarkTitleBar(Handle, Theme.IsDark)`，覆盖所有继承它的主题对话框，包括标准/高阶宏编辑页、`MacroStepForm`、`MacroPickerForm` 和旧宏编辑器；新增带系统边框的对话框也应继承 `MotionForm`，不要另漏标题栏初始化。`MainForm` 有自己的句柄与换肤调用；`MPopupMenu` 与 `ColorPickerPopup` 都是 `FormBorderStyle.None`，没有原生标题栏。
- `ModernDialog.cs`：`MDialog.Tell` / `MDialog.Confirm` 替代 `MessageBox`，固定对话框、在 owner 居中、`Enter` 确认 `Esc` 取消、`Native.SetDarkTitleBar` + `SetRoundedCorners`；图标按 `MDialogKind` 画成着色圆底 + 字形。程序启动早期的异常提示仍用原生 `MessageBox`（那时主题和 win32 状态还没准备好）。
- 构造顺序有坑：`Height` 要在 `Controls.Add(_inner)` 之后再设，否则 `OnSizeChanged` 会在 `_inner` 还是 null 时被触发（`MTextArea` 就是这么崩过一次）；布局方法开头加 `if (_inner == null) return;` 兜底。
- `MTextView` 内部有 10px 内边距，不要把它塞进 20px 高的条里（会让正文被压成一条线）；对话框正文改由 `MTextLayout.Wrap` 预先换行、`OnPaint` 逐行 `TextRenderer.DrawText` 画。
- 对话框是平面板式（不套内嵌卡片）：`BackColor` 用 `Theme.Surface`，图标圆底 `Theme.S(36)` 在左、正文在右（间距 `Theme.S(16)`），正文与操作行之间一条 1px `Theme.Stroke` 细线（左右内缩 `Theme.S(24)`），按钮行在细线下 `Theme.S(14)`、右对齐（次要左、主操作右）。短对话框里再套一张卡片会像贴错位置的面板，已经明确弃用。
- 宿主容器与子控件的安全边距：`MappingEditorForm.ParamHostHeight(ActionParamKind.Text)` 必须比 `_area` 的高度至少多 `Theme.S(4)`（现在 `_area` 是 `Theme.S(96)`、宿主是 `Theme.S(100)`，`y = Theme.S(2)`）。子控件超出宿主矩形时 WinForms 会直接裁掉，圆角底边会缺一条。


### 弹层菜单

`MPopupMenu` 是自绘的置顶小窗体（圆角 + 1px 描边 + CS_DROPSHADOW），`⋯` 菜单、`MComboBox` 的下拉与右键菜单都用它；不要再给这些入口加 `ContextMenuStrip`，原生控件的方角与系统间距和界面割裂。菜单项 34px 高、左右 14px 内边距，选中项左侧有 3px 强调色竖条，快捷键右对齐用 `Theme.Caption`。

圆角只画描边是不够的：窗口本身仍是矩形，未填色的四角会把底色露成直角。`MPopupMenu` 在 `OnResize` 里把 `Region` 设成同一段圆角路径（窗口被真正裁掉），描边则用「整块底色 + 内缩 1px 的圆角填充」画成，边缘和裁剪曲线重合。区域裁剪没有抗锯齿，四角是台阶状，这是 WinForms 自绘弹层的正常代价。

首次显示不能把新建 HWND 直接交给 DWM：Windows 在新窗口还没提交第一帧时会先合成默认的白色表面，UI 线程一卡就会露成白块，`DoubleBuffered` 只能保证单次 `WM_PAINT` 内部的绘制完整。`MPopupMenu` 因此在 `OnHandleCreated`（句柄已建立但窗口仍隐藏）用 `DWMWA_CLOAK` 隐藏窗口，`Show` 仍按原路径显示但不会被合成到屏幕；`OnShown` 先以 `RedrawWindow` 的 `RDW_UPDATENOW` 同步画完首帧，再解除 cloak，`WM_PAINT` 处理完后也调用同一幂等兜底并防重入。**不要在 `OnPaint` 内提前解除 cloak**：WinForms 的双缓冲在 `OnPaint` 返回后才提交，提前解除仍可能露出旧表面。DWM 不支持或调用失败时退化为立即显示，不能因为 cloak 失败把菜单留在不可见状态。

### 动画与局部重绘

动画热路径不要调用整页布局：`ApplyKeyboardProgress` / `ApplyMouseProgress` 使用 `LayoutKeysAnimationFrame`，它只更新键盘、鼠标卡和列表及其下边界；按钮、标题、页脚和 `UpdateKeysHint` 的文本测量属于完整 `LayoutKeysPage`。边界赋值前先比较，避免每帧重复触发 Resize。

键盘折叠期间用 `MKeyboardView.BeginFoldTransition` 缓存一张完整展开态、无悬停/能量/淡出/位移的静止位图，`PaintFoldSnapshot` 每帧只做裁切、纵向位移、底部淡出和动态边框；`EndFoldTransition` 在动画完成时释放并重画交互帧，`DisposeKeyboardAnimation` 也会释放。缓存宽度或 `LayoutHeight` 改变即丢弃，不能在展开完成后的交互态继续使用旧快照。

折叠快照不能直接用 `Graphics.FromImage` 的位图捕获：TextRenderer 对 GDI+ 位图只能做灰度抗锯齿，ClearType 会消失，笔画比实时帧细且发糊（改成 `Format32bppRgb` 也一样）。`FoldCaptureSurface.Capture` 在真实的 32bpp 自上而下 GDI DIB 上用 `Graphics.FromHdc` 画完，再逐行复制到 `Format32bppRgb` 位图；整数位移下与实时 GDI 绘制只差约 900 个边框像素。实时帧与快照的纵向位移都要取整（`MainFormKeyboard.LayoutKeyboard` 用 `Math.Round`），否则会错开 1 px；不要改成 Bicubic/Bilinear 小数位移，文字会变虚。

键盘、列表的 `OnPaint` 必须按 `e.ClipRectangle` 过滤：键盘按扩展 20 px 的可见键帽矩形跳过装饰不可能进入脏区的键帽，列表把 `e.ClipRectangle` 与行视口相交后再决定 `PaintRow`/页眉/滚动条。悬停使用 `InvalidateCaps`（键帽外扩 12×14）和 `InvalidateZones`，导航使用 `InvalidateNavIndicator`；不要恢复成整控件 `Invalidate()` 或 `_sidebar.Invalidate(true)`，那会让剪裁失效并把整块文字绘制重新塞回每帧。

### 内置动作

`ActionCatalog.BuildActions()` 是唯一清单，id 形如 `system.show`。新增一个动作要同步三处：`ActionCatalog`（定义）、`ActionExecutor.Execute` 的 switch（实现）、需要宿主能力时再加到 `IAppHost`。`system.show`（打开主界面）就是通过 `IAppHost.ShowMainWindow` 实现的，托盘菜单的「打开设置」复用同一个方法。

快捷键列表的「类型」列由 `ListItems.MappingListItem` 现查 `ActionCatalog.Get(mapping.Action)`：`IsMacro` → 「宏」，`IsPlugin` → 「插件」，其余（含 `Missing` 的插件占位）算「原生」。不要在映射数据里另存类型字段，否则插件卸载后旧行会显示错误来源。

清单顺序就是动作选择器的默认顺序：`启动与输入`、`鼠标`、`其他` 三类排在最前（`none` 也放在最前面定义），其余按光标 / 选择 / 删除 / 剪贴板 / 窗口 / 系统的顺序。动作选择器顶部有 `MSegmented` 做的「全部 / 原生 / 插件 / 宏」筛选，插件动作的分类在 `ActionPickerForm.RefreshList` 里统一加「插件 · 」前缀。打开对话框时按当前动作选中一行；之后改筛选或搜索只保留仍然可见的选中项，找不到就清空选择，不自动跳第一行（焦点交给列表，↓ 再选）。筛选与搜索、冲突检测都不需要改动作数据。

`ActionCatalog.Describe` 对 `Missing` 的动作要按类型分支：宏（`IsMacro`）显示「宏动作不存在」，插件才显示「插件动作未加载：id」，否则删掉的宏会在快捷键列表里被误报成插件问题。

单键动作已合并进 `input.keys`（1.14.1）：行首/行尾、翻页、选中到行首/行尾/页首/页尾、Backspace/Delete、Ctrl+Backspace/Delete、Enter、撤销/重做、标签页切换、复制/剪切/粘贴都不再是独立动作。`ActionCatalog.KeySendReplacements` 保存旧 id → 组合键的对照表，`MigrateKeySendAction` / `MigrateKeySendStep` 在 `ConfigStore.Normalize` 与宏归一化里把旧配置和旧 `.clmacro` 改写成 `input.keys`，用户原来的按键不变。保留独立动作的只有两类：需要多步组合的（清空当前行、删除全部、删除到行首/行尾、选中当前单词/行）和本身不是按键的（窗口、系统、启动、鼠标）。

1.14.4 又退役了两个动作：`edit.insert.line.below`（向下插入一行，原本是「行尾 + 回车」两步）与 `system.reload`（重新加载，原本由程序自己重载配置）。它们都进入 `KeySendReplacements`（→ `Enter` / `F5`，注释分别为「回车」「刷新」），旧配置在归一化时自动降级成普通按键发送，不会变成空动作。`CreateDefaultMappings` 同时换成一份按用户实际使用习惯整理的 57 条清单：`Add(...)` 增加了 `triggerMode` 参数，每条默认项自带 `hold` / `once` 与注释，`SelfTest.CheckDefaults` 看住条数、重复组合、已退役动作和三种注释（含 `Caps+Alt+Enter` 被修正为普通回车）。

`ActionExecutor.Enqueue` 入队后把一次 `Drain` Post 到输入线程的消息循环（`Control.BeginInvoke`），单发动作的延迟从「等一个 15ms 的 `WM_TIMER`」降到约 1ms；队列空闲时不保留常驻定时器，`Drain` 每批最多处理 12 条，队列仍有待办时再投递一次。执行在输入线程，仍受 25ms 同 id 节流约束。

`mouse.click` 是第一个带自定义参数编辑器的普通动作：参数串是 `L;x;y[;CASW]`（按钮;虚拟屏 X;虚拟屏 Y;可选修饰键，按 Ctrl、Alt、Shift、Win 顺序拼字母），由 `MousePoint.cs` 的 `MouseClickPoint` 解析、`MMousePointField` 编辑（行首标签是「点击设置」；第一行四个修饰键开关 + 第二行分段按钮与「抓取坐标」 + 第三行两个数字框），参数行的标签用 `AutoSize`，编辑控件列的起点按标签实测宽度后移（'点击设置' 四个字在 125%/150% 缩放下也不裁字）；快捷键编辑页与宏步骤页共用同一个控件。旧数据里可能带第 4 段（历史「返回原位」标记），解析时忽略没有 `C/A/S/W` 字母的段。执行时 `ActionExecutor.ClickAt` 先按下勾选的修饰键再移动光标（让目标窗口的 hover 状态看到修饰键）、点击，最后在 `finally` 里逆序松开，即使移动失败也不会把修饰键留在按下状态。抓取坐标时 `MousePointCapture` 把窗口移到屏幕外（不 Hide，避免模态对话框的 Show/Hide 状态被破坏），由软件已有的键盘钩子等待 CapsLock（Esc 取消），确认后把当前光标位置写回数字框并恢复窗口。

### 主题

`Theme.Apply(bool dark)` 切换静态调色板。切换后 `MainForm.ApplyTheme()` 调用 `RebuildUi()` 销毁并重建 UI，保证所有自绘控件立即更新。新增控件时不要硬编码颜色，统一使用 `Theme.*`。

### 多显示器与 DPI

- 进程声明 PerMonitorV2；缩放因子只放在 `Theme.SetDpi` / `Theme.S`，**子窗口构造时不要再调用 `Theme.SetDpi`**，否则会把全局缩放改写回主屏值。
- `MainForm` 处理 `WM_DPICHANGED`：先应用系统给出的建议窗口矩形，再 `Theme.SetDpi` 并 `RebuildUi()`；重建推迟到下一次消息循环，避免在 `WndProc` 里销毁正在派发消息的控件。
- 构造期的 `DeviceDpi` 通常是主屏的，`EnsureDpi()` 在窗口首次显示时校正一次。
- `--demo=dpi150` 可以在不改显示设置的前提下按 144 DPI 重建界面，用于截图核对。

### 重复组合键

`MappingConflicts.FindShadowed` 按「Caps 层 + 修饰键 + 主键」判定重复：同签名只有列表首条生效，后面的重复项永远不会触发。列表会给这些行标「重复」，`HotkeyManager.ReportConflicts` 在启动时汇总提示（同一条提示不重复弹）并写日志。1.8.0 起不再注册系统级全局热键；`ConfigStore.Normalize` 会把历史 `Caps=false` 的映射补齐 Caps 层，避免升级后静默失效。

### 键盘钩子

- `HotkeyManager` 安装 `WH_KEYBOARD_LL`。
- 被 Caps 层消费的键会加入 `_swallowedKeys`，其系统自动重复被抑制。
- Caps Lock 按下时，先按住的修饰键已经发给目标窗口了，Caps 层必须把它们收回来：`SuppressHeldModifiers` 对每个「已送达」的修饰键补一次 keyup 并记进 `_suppressedModifiers`，于是 Caps+Alt+Q 这类绑定发送 F4 时不会变成 Alt+F4 关掉目标程序；用户松开该修饰键时对应的 keyup 被吞掉（不会补第二次 up），松开 Caps 时 `RestoreSuppressedModifiers` 把仍按住的修饰键补一次 keydown 还给目标。Caps 按下之后才按的修饰键本来就被吞掉（`_swallowedModifiers`），不需要回收与恢复。
- 修饰键归属以整次物理按住为单位，`_suppressedModifiers` 与 `_swallowedModifiers` 必须分开且互斥：先于 Caps 按下并已送达的修饰键在 `SuppressHeldModifiers` 后只进 suppressed；它在 Caps 期间的自动重复 down 仍有 `_capsDown`，但必须先识别 suppressed 而不能再加入 swallowed。Caps 内才按下的修饰键在 swallowed 里，Windows 在 Caps 已松开后的自动重复 down 也必须命中 swallowed 早退（该判断要早于 `_capsDown` 分支），否则重复会漏给目标而物理 up 仍被 swallowed 吞掉，留下一直按下的修饰键；`RestoreSuppressedModifiers` 补回 down 与 up 清理旧标记时都要移除同名 swallowed，避免两个所有权状态重叠。Hold 直通只放行其他主键，修饰键仍走此生命周期。
- 长按连发由 `_repeatTimer` 主动驱动，不依赖系统自动重复；主键或 Caps Lock 松开时停止。
- 多键叠加按「最后按下为准」，但**每个按下的键都保持按住**：`_chordEntries` 记录 Caps 层里仍按着的主键（键、映射、是否已在目标上按住）。`DeliverChord` 启动新组合时只调 `StopRepeatOnly()`（停连发，不触发 `HoldEnded`），旧键的 `HeldOnTarget` 保持不变；只有用户的物理 keyup 才 `ReleaseChordHold` 补一次 `HoldEnded`。`ActionExecutor` 因此维护 `List<HeldKey> _holds`（可同时按住多个键，`EndKeyHold(mapping)` 只松开对应映射，`EndKeyHold(null)` 全松），修饰键只在没有其它 hold 需要时才发送 keyup。松开最新的键时 `ResumeHeldChord` 只把连发交回仍按着的最新主键，不会重复 `HoldStarted`。Caps 松开、`ResetState`、退出应用都会调用 `ReleaseAllChords` 把所有 hold 放掉，避免键卡在目标程序里。
- 系统注入的按键带 `Native.SyntheticMarker`（`dwExtraInfo`），钩子凭标记放行，避免自触发；驱动注入没有这个标记，改由 `SyntheticLedger` 认领（见「注入方式与驱动后端」）。

### 鼠标触发

- 五种鼠标触发（左键、右键、中键、滚轮上滑、滚轮下滑）复用 `KeyMapping.Key`：`MouseKeys` 提供 `0x0E01`–`0x0E05` 五个伪键码。键盘钩子上报的是 0–255 的虚拟键码，所以这些值不会被真实按键命中，`ConfigStore` 的配置格式与 `ConfigVersion` 都不用改，`MappingConflicts` 照常按 `Key & 0xFFFF` 判重。
- `MouseHook` 只在 Caps 层存在的期间安装：`OnHookKey` 的 Caps down 分支调 `EnsureMouseHook` 挂上 `WH_MOUSE_LL`，Caps up 和 `Stop`/`ResetState` 时卸载，所以平时的鼠标输入完全不经过本程序。它只翻译 `WM_LBUTTONDOWN/UP`、`WM_RBUTTONDOWN/UP`、`WM_MBUTTONDOWN/UP`、`WM_MOUSEWHEEL`；鼠标移动、横向滚轮、X 键一律放行。`KeyboardHook` 安装失败仍然中止启动；`MouseHook` 失败只写一次日志并继续（键盘是核心功能，鼠标触发可以没有）。
- `HotkeyManager.OnHookMouse` 通常只在 `_capsDown` 时介入，而且**只在找到绑定动作时才吞事件**：没有绑定的鼠标键照常点击、滚动，不会因为按住 Caps 就把鼠标弄死；高阶宏 Hold 期间的其他鼠标主键和滚轮则走下面「高阶宏按住时只保留触发主键」所述的直通闸门。被吞的按下会记进 `_swallowedMouseButtons`，对应的抬起也一并吞掉，避免目标程序收到没有配对的 button-up。
- 鼠标键复用键盘的 `_downKeys` / `_chordEntries` / `DeliverChord`，所以「按住连发」「多键叠加」「目标程序里保持按住」的行为与键盘完全一致。滚轮没有抬起事件，`HandleWheel` 按 `WheelStep`（默认 120，可调 40–1200）累计后触发（精度触摸板会发很多小数 delta），单条消息最多补 `MaxNotchesPerMessage`（50）次，方向改变或停顿 800ms 会重置累计；滚轮永远不会进入 `_repeatTimer`，编辑页在 `UpdateModeState` 里把「按住连发」置灰并在保存时强制 `once`。
- 录制鼠标键由 `MKeyCapture.AllowMouse` 控制（默认关闭，`MKeyComboField` 的「发送按键」参数仍然是纯键盘捕获）。获得焦点时 `ArmMouse` 安装一个临时 `MouseHook`，录到第一个按下/滚轮后 `_mouseArmed=false` 但保留钩子：之后的点击原样放行，对话框按钮可以正常点；再点一下主键框（`OnMouseDown`）重新进入录制。失去焦点或 `AllowMouse=false` 时卸载钩子。
- 「鼠标点击」动作通过 `mouse_event` 发合成点击时把 `dwExtraInfo` 设成 `Native.SyntheticMarker`，`MouseHook` 在回调里直接放行带该标记的事件，避免动作自己的点击又被当成 `Caps + 鼠标左键` 触发。
- 键盘页不渲染鼠标触发：`KeyboardPreview.Recompute` 用 `IndexOfKey` 找键帽，伪键码找不到对应键帽就自然跳过，不需要额外的黑名单。

### 注入方式与驱动后端

- 所有合成输入只走 `InputPipeline`（`SendStrokes` / `SendCombo` / `SendKeyState` / `Tap` / `SendText` / `MouseButton` / `MouseWheel`），不再直接调 `Native.SendInput`：`ActionExecutor` 的每个动作、`HotkeyManager` 的双击动作与修饰键回收都经过它。新增发键路径时必须走这里，否则驱动后端会漏掉那条路径。
- `InputPipeline.Apply` 按 `AppSettings.InputBackend` 选后端：`system` 恒用 `SendInput`；`driver` 每次强制探测驱动，失败时明确报错；`auto` 只在探测成功时切驱动，失败视为正常情况。`MainForm.RestartEngine` 在 `_engine.Stop()` 之后才切换后端，保证旧后端按住的键由旧后端松开；`EnsureRuntime` 在启动前应用一次。
- 驱动后端拒绝一次发送（键没有扫描码、驱动被卸载）时，`InputPipeline` 会先 `SyntheticLedger.Forget` 掉这批声明，再回退到 `SendInput` 重发，快捷键不会因为驱动掉线而丢失。
- 驱动按**扫描码**发送，扩展键必须带 `E0`（`Native.IsExtendedKey`，与 SendInput 的 `KEYEVENTF_EXTENDEDKEY` 共用一张表）。漏掉 E0 的后果不是报错而是**静默变成别的键或消失**：`Win` 键漏了 E0 时 `Win + Space`（双击切换输入法）直接失效，这就是一次真实回归。新增「发送按键」可用键时务必确认它是否需要 E0；`Pause` 需要 `E1`，此模型表达不了，`ToKeyStroke` 直接返回 false 让管线回退到 SendInput。
- `InterceptionSink` 只做「发送」，不做拦截：捕获始终由 `WH_KEYBOARD_LL` / `WH_MOUSE_LL` 负责，Caps 层状态机完全不受注入方式影响。它按扫描码发送（`MapVirtualKey(vk, 0)` + 扩展键的 `E0` 位），没有 Unicode 通道，所以文本仍由 `SendInput` 打；`interception.dll` 缺失、位数不符或驱动未安装时探测失败，错误文字显示在状态栏。
- **驱动安装/卸载内置在设置页，但安装文件不进发布包**（`DriverInstaller.cs` + 「设置 → 行为 → 注入驱动」）：按钮按 `DriverInstaller.GetState` 的状态切换文案——未安装显示「安装驱动…」，已安装显示「卸载驱动…」，两者共用 `RunInstaller(bool uninstall, Action<string> progress)`：从 `DriverInstaller.ReleaseUrl` 下载固定版本（`Interception.zip`），用 `ReleaseSha256` 常量校验整包哈希，不符就丢弃且绝不执行；解压后找到 `install-interception.exe`，以 `runas` 提权运行 `/install` 或 `/uninstall` 并等待退出（UAC 取消时报 1223），临时目录无论成败都会删除。`GetState` **先查 `driver\keyboard.sys` + `mouse.sys` 是否存在**：卸载后已加载的上下文要重启才消失，只按探测结果会把「已卸载」误报成「已加载可用」。卸载流程会先 `PauseEngine()`，成功后 `InterceptionSink.ResetProbe()` 丢掉缓存上下文、必要时把 `InputBackend` 切回 `BackendAuto` 并 `RestartEngine()`。升级上游时 URL 与哈希必须一起改，`PACKAGING.md` 的「第三方组件」一节说明了为什么安装文件、驱动 `.sys` 一律不随包。
- **三个线程各管一段**（`DispatcherThread.cs`：STA + 自己的消息循环 + 锚点 `Control`）：①**钩子线程**装 `WH_KEYBOARD_LL`/`WH_MOUSE_LL`，只跑 Caps 层状态机（回调运行在安装它的线程上，系统要等它返回才放行事件；以前装在 UI 线程，UI 一忙注入就被压住——实测 UI 忙 50ms 时按键要 65–78ms 才到目标）；钩子回调不发送输入也不等待，需要发键的（修饰键回收）改由 `ModifierGuard.ReconcileDeferred` 投递到线程池补抬，双击动作及滚轮等触发通过 `ActionTriggered` 交给 `ActionExecutor.Enqueue` 投递到输入线程；②**输入线程**（`CapsLockLite.Input`）跑 `ActionExecutor` 与 `MacroRunner`，串行注入、等送达、驱动步骤节奏，按住类事件经 `ActionExecutor.Post` 进入；③**UI 线程**只做展示，坐标抓取、状态栏与宏状态经 `HotkeyManager.UiPost` / `UiHost` 派回主窗。新增回调或动作时先问一句：它必须在哪条线程上跑？

- **桌面注入只剩一条线程干活，鼠标动作靠“等送达 + 下一拍”拆成两半**：驱动把键盘与鼠标写到两条独立的设备栈，跨设备顺序本来没有保证；另外本程序的低级键盘钩子若被 UI 线程的忙阻塞，也会把注入的键盘笔画压住（早期钩子装在 UI 线程时实测：UI 线程空闲时键盘 3.3 ms、鼠标 2.8 ms；UI 线程忙 50 ms 时键盘 65–78 ms、鼠标仍 1–3 ms）。现在捕获与注入已分属钩子线程和输入线程，下面这些约束仍然是输入线程内的规矩：
- 因此**不要**把动作交给第二个线程执行（试过：修饰键顺序对了，但步骤之间互相超车，宏还会在自己的最后一次点击落地前就宣布结束、并先把光标还原）。现在的规矩是：
  - 所有注入仍在**同一条线程**（输入线程）上按步骤串行发出，`SendInput` 的批次顺序天然保留；
  - 带修饰键的鼠标动作拆成两拍：先在当前这一拍按下修饰键，鼠标事件交给 `ActionExecutor` 的 `_pending` 队列；待办唤醒用锚点 `BeginInvoke` + 1 ms 精确睡眠循环，在**账本里没有未认领笔画**时才发鼠标事件 —— 也就是修饰键真的到了目标之后。队列上限 `DeliveryWindowMs` 超时兜底，钩子停掉也不会卡死；
  - 修饰键必须**覆盖整个点击**，不只是“先到”：点击抬起与修饰键抬起走两条设备栈，谁先到不确定；`HoldModifiersAfterClick` 用 `InputPipeline.WaitMouseState` 等按键状态真的变成抬起，再补 `ModifierHoldMs` 的兜底，然后才松开修饰键。目标端顺序因此稳定为 `Ctrl↓ → 点击↓(Ctrl) → 点击↑(Ctrl) → Ctrl↑`。
  - `Busy` 同时覆盖「队列非空」与「自己还有笔画未被认领」，`MacroRunner` 用它当步骤栅栏，**并且宏结束前也要等它**（否则光标会先还原、最后一次点击才落地——这是一次真实故障），延时从这一步真正结束的时刻开始计算；
  - 新增注入路径时：不要另起线程，也不要用固定 sleep 代替「等账本清空」。
- **鼠标声明只在鼠标钩子在位时才记**（`SyntheticLedger.MouseClaimsActive`）：Caps 松开后鼠标钩子会卸载，此时没有任何东西能认领鼠标笔画；留着声明会在 2 秒内把用户自己的点击认领成「本程序发的」，也会让送达栅栏一直等到超时。
- `SyntheticLedger` 是驱动后端的配套：驱动注入发生在 `dwExtraInfo` 之下，钩子看到的事件与真实硬件无异。每次发送前记一条声明（FIFO 匹配、约 2 秒过期）用于识别「自己发的」；另按「当前按住的键」记一条按住记录，释放时只把它标成「已发出释放」，等这条释放真的被消费掉才清掉（另加 1 秒兜底，防止注入丢失后永久认领）。没有定时尾巴：曾经用 150ms 尾巴接住仍在队列里的重复，结果把用户「快速再按一次同一个键」也一起吃掉了。
- 两条铁律，改动这块时不要破：**抬起永不认领**——本程序发出的每个抬起都已登记，没登记过的抬起就是用户在松手，必须进入状态机结束 hold（曾经在这里把物理抬起当成了自己的事件，结果松掉主键后动作一直重复到松 Caps）；**重复的下压不当作新组合键**——按住记录只用来标记「这个键是我按住的」，由 `OnHookKey` 在 `_swallowedKeys` 之后调用 `IsHeldRepeat` 吞掉，且只在该键不是用户仍按着（`wasDown`）时生效。过期与回退（`Forget`）都要配对清理按住记录，否则一次失败的发送会永久吃掉那个真实按键。
- 自检除冒烟项外，保留指针钉住（放行/拦截/释放/宏内保持/自过期与 `IsPinnedHint` 快速路径）和修饰键对账（补发抬起、物理按住不误修、settle 窗口、`ReleaseAll`）的关键回归，以及驱动安装器的纯逻辑检查（`driver installer found in the extracted release`、`driver installer missing file is reported`、`driver installer hash`、`driver release pin is a complete sha-256`），不联网、不提权。

### 标准宏与高阶宏

- **同一份模型，两种步骤集合**：`Macro.Kind` 为 `standard` 或 `highOrder`。标准宏只用 `Steps`；高阶宏用 `PressSteps`、`HoldSteps`、`ReleaseSteps`，三段可空但至少一段非空。校验、计数、导入/导出引用遍历统一走 `AllSteps`，不要只看 `Steps`。旧 JSON 没有 `Kind` 时归一化成 `standard`；配置已升到 Version 8。`.clmacro` 的 `MacroFile.Version` 在仅标准宏时为 1、含高阶宏时为 2；读取接受 1/2 并拒绝未来版本。
- **嵌套规则只有一套**：`MacroLibrary.ValidateNesting` 是保存、导入、触发的统一闸门。标准宏只能含标准宏；高阶宏的三段也只能含标准宏，任何路径都不能嵌套高阶宏，也不允许循环（最深 8 层）。每个宏最多 500 步，标准宏一次运行 10000 步上限；高阶宏的每次 Press、每轮 Hold、每次 Release 各自重置 10000 步预算。`CollectForExport` 递归补齐高阶宏引用的标准宏并报告缺失；`PrepareImport` 对文件内全部项建立旧 ID→新 ID 映射、重写内部引用并整批校验，失败时不留半批。
- **宏步骤的一次按住不是快捷键长按**：`ActionExecutor.SendCustomKeys` 的键盘主键在 `holdMs > 0` 时先发首次按下 → `WaitHolding` → `HoldCadence.Finish` 周期性重发「按下」→ `finally` 发唯一一次抬起。`WaitHolding` 用 `Stopwatch` 计单调时间，并在这段按住期间 `timeBeginPeriod(1)`，结束无论成败都 `timeEndPeriod(1)`；它没有 450ms 首延迟。鼠标左/中/右键（`input.keys` 的鼠标按钮和 `mouse.click`）都走 `ClickButton`：`holdMs > 0` 时先发一次按下 → `WaitHoldingOnce` → `finally` 发唯一一次抬起，**不能重发按下**，因为鼠标没有键盘式自动连发，重复按下就是连续点击。`WaitHoldingOnce` 同样使用 `Stopwatch`、`timeBeginPeriod(1)`，并支持 `HoldInterrupt` 提前唤醒；没有重发回调。修饰键仍只在整步开始按一次、结束后松一次；滚轮发单次就返回；纯修饰键分支保持单次按住等待。首次按下失败时键盘节拍不重发、鼠标不会重按，二者仍等到时长结束并尝试一次抬起。`0ms` 路径保留单次组合发送。按下时长上限由 `MacroStep.MaxHoldMs` 统一定义为 600000ms，编辑框、保存与配置归一化都以它为准；`DelayMs` 的上限仍是 60000ms。`MNumberBox.Append` 的输入位数不能写死，要跟当前 `Maximum` 的十进制位数一致，这样第六位才能键入 600000，超过位数的按键则继续忽略。这些规则同时服务标准宏和高阶宏内的步骤，不改变 `HotkeyManager` 的快捷键 450ms 连发，也不改变 `HighOrderMacroSession` 的阶段节拍。
- **高阶宏 Hold 时只保留触发主键**：`MacroRunner.IsHighOrderHolding` 在 `_highOrderGate` 内读取当前会话的 `Stage == Hold && !ReleaseRequested`；`HighOrderMacroSession.Stage` 的底层字段是 `volatile`，`HotkeyManager.HighOrderHoldProbe` 由 `MainForm.EnsureRuntime` 在 Runner 建好后接到该方法。钩子线程只在已有 `_highOrderToken` 且当前主键不是 `_highOrderKey` 时同步查询探针，不依赖 UI 线程的 StateChanged。探针为真时，键盘其他主键（包括 Hold 前已被吞下、仍按着的键）与鼠标左/中/右键的 down/repeat/up 都继续返回 false 放行：保留 `_downKeys`，跳过 `FindCapsMapping`、`DeliverChord` 与连发，不加入 `_swallowedKeys`，并用 `_passedThroughKeys` / `_passedThroughMouseButtons` 让跨出 Hold 的同一手势一直放行到松开；键盘 down 的 `_passedThroughKeys` 早退必须排在 `_swallowedKeys` 连发吞掉分支之前。滚轮直通时清空 `_wheelAccum` 与 `_wheelSign`，避免 Hold 结束后补触发。修饰键与 Caps 的处理顺序不变；触发主键始终被拦截，Press/Release 阶段及已经排队的动作不受闸门影响。探针只持锁读状态，不要在低级钩子线程做 UI 投递、等待或重活。
- **在按住阶段松开要立刻生效**：快捷键在低级钩子线程收到抬起时直接调用 `MacroRunner.RequestHighOrderRelease`，不再把请求排到正被同步按住占用的输入线程之后。Runner 在 `_highOrderGate` 内核对当前 token，调用 `RequestRelease()` 和 `HoldInterrupt.Cancel()`，再 `executor.Post` 一个 `OnTick` 唤醒。`HoldInterrupt` 用 `Monitor.PulseAll` 唤醒 `WaitHolding` 里的 `HoldCadence` 或 `WaitHoldingOnce` 的鼠标按住等待；`OnTick` 在 Hold 阶段看到取消后先让 `ActionExecutor.FinishCancelledHold` 清理排队的点击、修饰键和指针钉住，再清空本轮的帧栈、延迟和次数，调用 `AbortInFlightHold()` 并马上进入 Release。取消清理只等待带当前取消信号的队列项，不要让无关项拖住释放。不要在等待或执行动作时持有 `_highOrderGate`。松开可能早于排队启动的 `StartHighOrder` 到达：Runner 记住该 token，在发布新会话时消费，保证按下仍执行、按住跳过、抬起不丢。只有 Hold 阶段可被打断；Press 阶段收到松开仍等当前整段结束，停止/复位等取消路径不执行 Release。
- **输入线程上只做串行调度**：`MacroRunner.ContinueHighOrder` 每次从 `HighOrderMacroSession.Poll(now, out steps, out waitMs)` 拿“开始哪一段 / 等到何时 / 已结束”，再用现有帧栈执行标准步骤。首次 Hold 在最初按下满 450 ms 时开始，之后 `_nextHoldAt = Math.Max(_nextHoldAt + 33, now + 33)`，上一轮超时不补发错过的拍。Press 执行中的松开只调用 `RequestRelease()` 登记，等当前整段结束后跳过 Hold；Hold 执行中的松开由 `RequestHighOrderRelease` 立即唤醒并中止当前轮，清掉剩余步骤后执行一次 Release；首次 Hold 前的等待里松开则直接 Release。Stop、Caps 复位、禁用映射、退出走取消，不执行 Release。
- **不要直接在 UI 线程等待节拍**：`Wait` 分支用 `SetTick(waitMs > 15 ? 15 : ...)` 加 `_timer.Start()`；没有 Hold 段时停 timer 只等释放。只有阶段真正改变才 `RaiseState()`——Press 结束进入 450 ms 等待时也显示 Hold，但不会每个 15 ms tick 刷一次状态。`_highOrderToken` 隔离旧触发迟到的抬起，`FinishRun` 先释放指针钉住和修饰键再恢复光标。
- **编辑与入口**：`MacroEditorFormNew` 按 `Kind` 建标准或高阶编辑器；高阶默认打开首个非空阶段，阶段切换只换编辑的列表、不丢内容，增删/粘贴/撤回后所有阶段卡计数一起刷新。动作选择器对标准步骤和所有高阶阶段都传 `allowHighOrder:false`，因此高阶宏不出现在可选列表里。只提供「添加动作…」，标准宏就是动作库里的一个选项。高阶宏不能手工运行，也不绑定次数/按住模式；快捷键只按单次触发。
- **列表与气泡**：`ListItems.cs` 的 `MacroListItem` 仅在 `IsHighOrder` 时把「高阶」画在名称之后，标准宏不加类型标识；`MacroEditorFormNew` 在嵌套标准宏的行里把「标准宏」气泡放在动作名称之后，两者都不能占右侧的动作数/绑定/运行状态列。`MainForm.cs` 把高阶绑定的 Press/Canceled 转成带令牌的输入线程消息，Released 则在低级钩子线程直接调用 `RequestHighOrderRelease` 以便立刻唤醒按住；`MainFormMacros.cs` 刷新当前阶段的界面状态。

### 插件

- 对外契约在 `PluginApi.cs` 与 `PluginSettingsSchema.cs` 里，全部类型为 `public`；改这里等于改 ABI，必须同步 `PLUGIN.md`。新插件设置只提供 schema 数据，由宿主绘制；旧 `CreateView` 自绘入口仅为兼容保留，必须使用 `PluginThemePalette` 语义色。
- 插件在运行时用 .NET Framework 的 `csc.exe` 编译（引用宿主 exe），编译产物落在 `plugins\.build\` 并在加载后删除；编译进程的 `TEMP` 被指向该目录，避免受限环境写系统临时目录失败。
- 编译或校验失败只让**该文件**失败，其余插件继续加载；错误文字会显示在插件页详情里。
- 动作注册进 `ActionCatalog`，ID 为 `plugin.<插件 Id>.<动作 Id>`；重载时先 `UnregisterPluginActions()` 再注册。
- 未加载的插件动作由 `ActionDef.ForMissing` 提供占位定义：`ConfigStore.Normalize` 对 `Missing` 的动作**不**归一化参数与触发类型，避免插件临时缺失时改写用户配置。
- 导入统一走 `PluginRuntime.ImportPaths`：`.cs` 以及 `.zip` 内的每个 `.cs` 都先在 `plugins\.import\` 里**只编译并检查元数据**（不实例化、不调用 `Initialize`/`CreateActions`），通过后复制到 `plugins\.pending\<sha256>\`；用户确认信任后才写入 `trusted.txt` 并加载，失败/拒绝信任时删除待启用文件。导入对话框与窗口拖放共用这个入口。
- 信任模型：没有总开关，信任是唯一闸门；`Reload` 只加载 `trusted.txt` 中记录 SHA-256 的文件，文件被修改后哈希不匹配会自动降级为「未信任」并且不执行。`PluginRuntime.UntrustFile(path)`/`UntrustHashes(hashes)` 删除信任记录并重载：插件页右键「取消信任…」走前者，卸载插件时 `RemovePlugin` 先收集被删文件的哈希、删除成功后调 `UntrustHashes`，所以再次导入同一文件需要重走信任流程。`trusted.txt` 与插件目录都在每用户配置目录下；`ConfigStore.IsConfigDirectoryPrivate` 会检查 ACL，发现 Everyone/Users/Authenticated Users 等可写时拒绝加载插件。
- 目录结构：每个插件一个文件夹。`Reload` 使用自定义递归扫描，跳过 `.build` / `.import` / `settings` 目录和重解析点；本来在 `plugins\` 根下或 `.pending\` 中的已信任文件在**加载成功后**由 `MigrateIntoFolder` 移入自己的目录，失败则保持原样并记日志。
- 插件动作通过 `PluginDispatcher` 在专用 STA 线程执行（有消息循环，支持 WinForms/剪贴板）；`PluginRuntime.Dispatch` 只入队，不阻塞键盘钩子/UI 线程。重载/卸载前调用可选的 `IPluginLifecycle.Shutdown()`，并尝试 `IDisposable.Dispose()`；卸载已加载插件时 UI 会退出程序，确保代码停止。
- 编译使用系统 `csc.exe` 直接进程（不经过 `cmd.exe`），超时 30 秒；忽略 `CSC` 环境变量覆盖。
- 「卸载」会删除插件源文件与它自己的目录（`plugins\<id>\`），且只在该目录确实位于插件根下、名字等于插件 Id 时才递归删除；否则只删源文件。
