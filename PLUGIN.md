# CapsLock Lite 插件开发指南

> 适用版本：CapsLock Lite **1.4.6** 及以上
> 契约版本：**1**（`PluginRuntime.ApiVersion`）
> 阅读本文件即可完成插件开发，**不需要阅读 CapsLock Lite 的源码**。

---

## 1. 插件是什么

插件是**一个 C# 源文件**，用来向 CapsLock Lite 添加若干条「可执行动作」。动作进入软件后与内置动作地位相同：

- 可以在「快捷键」页被绑定为 `Caps + 键` 或 `Caps + 修饰键 + 键`（只支持 Caps 层，不注册系统级全局热键）；
- 可以设置「按一次 / 按住连发」；
- 可以带一个参数（文本、文件夹、次数等），使用软件自带的输入界面；
- 修改插件后点「重新加载」即可生效，**不需要重启软件**。

一个插件文件 = 一个插件 = 任意多条动作。

### 插件做不到的事

| 限制 | 说明 |
| --- | --- |
| 不能新增导航页 | 插件不能往左侧导航加条目；需要配置界面时实现 `IPluginWithSettingsSchema`，只声明字段、由宿主统一绘制（见 4.5；旧 `IPluginWithSettings` 仅兼容） |
| 不能修改内置动作 | 插件动作强制带 `plugin.` 前缀，不会覆盖内置 ID |
| 不能拆成多个文件 | 一个 `.cs` 文件即一个插件；目录里每个**已信任**的 `.cs` 都会被当成独立插件单独编译 |
| 不能使用 C# 6+ 语法 | 宿主按 `langversion:5` 编译（无字符串插值、无 `?.`、无 `nameof`） |

---

## 2. 三十秒上手

1. 新建文件 `hello.cs`（UTF-8 编码）。
2. 粘贴第 12 节的「最小模板」。
3. 打开 CapsLock Lite →「插件」页 → 将 `hello.cs` 拖进窗口（或在插件列表/空白处右键选「导入插件…」）并阅读风险提示。
4. 确认框会显示文件名与 SHA-256；确认信任后，列表里出现该插件，状态「已加载」。
5. 去「快捷键」页 →「新增」→「执行动作」→ 选到「示例 · 打招呼」→ 绑定一个键 → 保存。
6. 按住 `Caps Lock` 再按该键，状态条会显示插件发出的消息。

---

## 3. 运行模型

### 3.1 文件位置

| 项目 | 值 |
| --- | --- |
| 根目录 | `<配置目录>\plugins\` |
| 每个插件的目录 | `<配置目录>\plugins\<插件 Id>\` |
| 信任库 | `<配置目录>\plugins\trusted.txt`（每行一个 SHA-256） |
| 配置目录（默认） | `%APPDATA%\CapsLockLite` |
| 配置目录（AppData 不可写时） | `%LOCALAPPDATA%\CapsLockLite`，再退到当前用户临时目录 |
| 文件匹配 | `*.cs`，**递归**扫描子目录（跳过 `.build`、`.import`、`settings`、重解析点） |

每个插件一个文件夹，源码与它自己的数据文件放在一起：

```text
plugins\
  trusted.txt             ← 已信任插件的 SHA-256
  com.capslocklite.ime.tools\
    CapsLockLiteImeTools.cs ← 插件源文件
    ime-tools.ini           ← 插件自己写的配置（插件决定）
    settings.json         ← 宿主存 context.Get/Set 的值（如果用了设置页的存储）
```

「插件」页会显示根目录，右上角「打开目录」可直接打开它。

导入方式有三种：

1. 把 `.cs` 或 `.zip` **直接拖进插件页窗口**；
2. 在插件列表或空白处右键 →「导入插件…」，选择 `.cs` 或 `.zip`；
3. 手工把 `.cs` 放进 `plugins\<插件 Id>\`，在插件行右键选择「信任此插件…」。

插件页工具条只保留「重新加载」和「打开目录」；信任、导入、设置、卸载不再各占一个页内按钮。右键菜单和拖放入口仍然可用；带设置页的插件在名称后会显示「设置」气泡，双击插件行进入设置。

规则：

- **默认禁用、显式信任**：启动时不会加载任何未在 `trusted.txt` 中记录哈希的 `.cs`；文件被修改后哈希不匹配，会自动停止加载。
- **目录权限检查**：配置/插件目录必须只允许当前用户（以及 SYSTEM/Administrators）写入；如果 ACL 允许 Everyone、Users、Authenticated Users 等宽泛主体写入，宿主会拒绝加载插件。
- **导入只编译、不执行**：导入时只编译并检查是否包含唯一一个 `IPlugin` 类型，不会调用构造函数、`Initialize` 或 `CreateActions`；确认信任后才实例化。
- **信任前不建最终目录**：候选文件先放在 `plugins\.pending\<hash>\`；未信任的暂存文件不会被扫描、出现在插件列表或执行。确认信任后哈希先写入信任库，文件在 `Initialize` 前移入 `plugins\<插件 Id>\` 并加载。
- **自动建目录与覆盖更新**：按插件 `Id` 移入 `plugins\<插件 Id>\`；同名文件直接覆盖，目录中该插件的旧 `.cs` 副本会一并清理（不触碰 `settings.json` 等数据文件），不会生成 `-2.cs` 冲突副本。更新插件需要重新信任新哈希；移出暂存目录后空目录立即删除。
- **结果如实反馈**：导入确认信任后会逐个检查插件是否真实加载成功：全部加载成功才提示成功；部分失败或未加载会弹出具体错误原因，并在插件列表对应行显示失败详情（信任库写入失败则直接报失败且不移动文件）。
- **旧文件自动归位**：直接放在 `plugins\` 根下、且已信任的 `.cs` 加载成功后自动移动到它自己的目录。
- `.zip` 包：扫描包内所有 `.cs`（忽略 `__MACOSX`），逐个编译识别；包内没有 `.cs` 会被拒绝。
- 单个源文件上限 512 KB，压缩包最多扫描 500 个条目、解压总量上限 16 MB；包内路径会被压平，只保留文件名。
- 一次导入多个插件时，各自独立成败；拒绝信任时所有待启用文件都会被删除。

### 3.1.1 插件市场（可选发布渠道）

插件仍可手动导入 `.cs` / `.zip`，也可以发布到 CapsLock Lite 插件市场供用户浏览、安装和更新。市场仓库固定为 [jiekemt/CapsLockLite-Plugins](https://github.com/jiekemt/CapsLockLite-Plugins)，其 `plugins.json`（schema v2）是客户端唯一的市场数据源：每条记录内嵌名称、仓库链接、UTC 收录时间、Star 数 `stars`、审核通过的完整 `plugin.json` 清单字段（`id`、`version`、`author`、`description`、`license`、`min_host_version`、`source_sha256`）、该 Release 的 `published_at` 与几何矢量图标 `icon`。

发布到市场的插件仓库需要：

- 仓库名符合 `capslocklite-plugin-<slug>`，并添加 `capslocklite-plugin` / `capslocklite` 主题；
- 根目录包含 `plugin.cs`（仍是单文件 C# 5 插件）、`plugin.json`、`README.md`、`LICENSE`，可选旧版兼容 `icon.png`；
- 每个版本发布与 `plugin.json.version` 一致的 `vX.Y.Z` tag 和正式 GitHub Release；
- `plugin.json` 记录 `id`、`name`、`version`、`author`、`description`、`license`、`min_host_version`、`source_sha256` 与新版市场矢量 `icon`；如保留旧版 `icon.png` 另记匹配的 `icon_sha256`。

**市场页面只需要一次 `plugins.json` 请求**：客户端不再逐插件调用 GitHub API 读取 Star、Release 或 `plugin.json`；官方市场通过定时工作流按名单统一爬取元数据与 Star，并自动更新非版本信息。官方同步对每个插件只调用 GitHub API 两次（仓库元数据取 Star、`releases/latest` 取 tag 与 `published_at`），版本号、名称、作者、简介、许可证、最低宿主版本、`source_sha256` 与 `icon` 全部来自该 Release 的一次 `plugin.json` 文件读取。插件有新版本时，自动同步只生成待审查 issue，不改写名单中的版本、哈希、发布时间或图标；维护者人工重新审查源码、权限与图标后，手动运行 `approve-plugin` 工作流才把审核通过版本的清单与 `icon` 一并写入 `plugins.json`。客户端安装/更新时只按名单里的已审核版本 tag 下载 `plugin.cs` 并校验 `source_sha256`，因此在作者发布新 Release 后，未通过重新审查的版本不会分发。**市场图标写在插件发行版的 `plugin.json.icon` 中**，是纯几何矢量数据，由客户端用当前主题的单一强调色绘制；修改图标必须提升插件版本并发布新 Release，与代码更新走同样的重新审查流程，不再向市场仓库单独提交图标文件。插件仓库的 `icon.png` 仅用于兼容 1.33.4 及更早版本，新版客户端不再请求。市场插件与手动导入插件共用同一套信任库、独立 STA 调度和插件目录规则；市场安装/更新默认要求用户确认新哈希，也允许用户在设置中显式开启自动更新。没有沙箱及 C# 5 的限制仍然适用。

完整约定、命名、申报、审查与更新规则见 [CapsLockLite-Plugins 文档](https://github.com/jiekemt/CapsLockLite-Plugins)；最小模板见 [examples/plugin-template](https://github.com/jiekemt/CapsLockLite-Plugins/tree/main/examples/plugin-template)。插件仓库发布新 Release 后需要经过市场官方同步发现与人工重新审查，审批通过写入 `plugins.json` 后客户端才会提供更新。

### 3.2 加载与编译

插件在以下时机加载：**启动时**、**导入并确认信任后**、**点击右上角「重新加载」时**。每次加载都会重新编译所有**已信任**插件：

> 宿主每次启动或「重新加载」都会重新加载全部已信任插件并调用 `Initialize`（若实现）；信任是持久闸门，除取消信任、卸载或文件被修改导致哈希不匹配外一直有效。因此需要长期运行的插件可以在 `Initialize` 中恢复自己保存的常驻状态——这是可选约定，只适合需要开机启动或长期运行的插件，见 4.9。

1. 用 .NET Framework 自带的 `csc.exe` 直接编译（不经过 `cmd.exe`），等价于：

   ```
   csc /target:library /langversion:5 /optimize+
       /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
       /r:"<CapsLockLite.exe 的完整路径>"
       "<插件文件>"
   ```

   也就是说：**插件直接对着正在运行的宿主编译**，宿主 API 有变化会在编译期暴露，而不是运行期崩溃。编译超过 30 秒会被终止。

2. 编译产物放在 `plugins\.build\`，加载进内存后立即删除；编译失败时的诊断文字会被软件读取并保存。

3. 软件通过反射在编译结果里寻找**唯一一个** `public` 且实现 `CapsLockLite.IPlugin` 的类，创建实例并调用 `CreateActions()`。这一步只在文件已信任后发生。

4. 动作注册进动作目录，随即出现在快捷键编辑器的「执行动作」列表中。

> 旧程序集无法从 .NET 进程卸载；反复「重新加载」会累积少量内存，重启软件可彻底释放。卸载已加载插件时宿主会退出，以确保其代码停止。

### 3.3 执行

触发快捷键后：键盘钩子 → 动作队列（每 15ms 泵一次，每个动作有 25ms 防抖）→ 专用插件 STA 线程上的 `IPluginAction.Execute`。

- `Execute` 在**专用 STA 线程**上调用，不在主界面/键盘钩子线程；可以直接使用 WinForms 和剪贴板，但不要依赖主窗口控件。
- 单次执行建议控制在 **200ms 以内**；耗时操作可自行开线程，`PluginContext.Report`/`Error` 可跨线程调用，软件会自动切回界面线程。
- 抛出的异常会被宿主捕获：状态条显示 `插件动作失败：…`，并写入日志，**不会导致软件退出**。
- 实现可选的 `IPluginLifecycle` 时，宿主会在重载、禁用、卸载前调用 `Shutdown()`；未实现时，后台线程可能运行到进程退出，卸载已加载插件会要求退出程序。

---

## 4. 接口契约

全部类型位于命名空间 `CapsLockLite`，随宿主编译。

### 4.1 `IPlugin` — 插件入口

```csharp
public interface IPlugin
{
    string Id { get; }            // 全局唯一，小写点分，见第 5 节
    string Name { get; }          // 显示名，不能为空
    string Version { get; }       // 版本号，建议语义化版本
    string Author { get; }        // 作者，可为空
    string Description { get; }   // 一句话说明，可为空
    IPluginAction[] CreateActions();   // 每次加载调用一次
}
```

要求：

- 实现类必须是 `public`、非抽象、有公共无参构造函数；
- 一个文件里**只能有一个** `IPlugin` 实现；
- `CreateActions` 不得返回 `null`，也不得返回空数组。

### 4.2 `IPluginAction` — 一条动作

```csharp
public interface IPluginAction
{
    string Id { get; }                  // 插件内唯一，小写
    string Category { get; }            // 动作选择器里的分组
    string Name { get; }                // 动作名，不能为空
    string Description { get; }         // 编辑器里显示的一行说明
    ActionParamKind ParamKind { get; }  // 需要哪种参数输入
    string DefaultParam { get; }        // 初次选择时的默认参数
    bool Repeatable { get; }            // 是否允许「按住连发」
    void Execute(PluginContext context);
}
```

`CreateActions` 返回的实例会被**长期复用**（每次触发都调用同一实例），所以动作类可以持有状态，但要注意线程安全。

### 4.3 `PluginContext` — 每次触发的上下文

```csharp
public sealed class PluginContext
{
    public string PluginId { get; }   // 你的插件 Id
    public string ActionId { get; }   // 完整动作 Id：plugin.<插件 Id>.<动作 Id>
    public string Param { get; }      // 用户配置的参数，非 null，可能为空串

    public void Report(string message);  // 状态条：普通消息
    public void Error(string message);   // 状态条：错误样式
    public void Log(string message);     // 追加到 error.log
}
```

- `Report` / `Error` 会覆盖状态条上的上一条消息（约 4 秒后自动隐藏）。
- 三个方法都可以在后台线程调用。

### 4.4 `ActionParamKind` — 参数类型

| 枚举值 | 编辑器控件 | 值语义 |
| --- | --- | --- |
| `None` | 无 | 参数恒为空串 |
| `Count` | 数字框（1–100） | 十进制整数 |
| `Path` | 单行输入 + 浏览文件 | 文件 / 程序路径 |
| `Folder` | 单行输入 + 浏览文件夹 | 文件夹路径 |
| `Url` | 单行输入 | 网址（可省略协议） |
| `Text` | 多行输入 | 任意文本 |
| `KeyCombo` | 内联组合键编辑（修饰键开关 + 按键捕获 + 预览） | 形如 `Ctrl + Shift + ←` |
| `MouseClick` | 鼠标点击设置（修饰键 + 左/中/右键 + 坐标） | 形如 `L;120;340`，带修饰键时 `L;120;340;CA` |
| `Select` | 下拉框（选项由插件声明） | 必须是插件列出的某个值，见 4.4.1 |

参数**始终以字符串传入**，请按 `ParamKind` 自行解析；`Param` 不会为 `null`。

### 4.4.1 下拉框（`ActionParamKind.Select`，1.25.2 起）

动作的 `ParamKind` 返回 `Select` 时，编辑器给的是**下拉框**，用户只能从你列出的值里挑，
`Param` 永远不会是别的字符串。选项在**另一个可选接口**里声明：

```csharp
using CapsLockLite;

public sealed class ThemeAction : IPluginAction, IPluginParamChoices
{
    public string Id { get { return "theme"; } }
    public string Category { get { return "外观"; } }
    public string Name { get { return "切换主题"; } }
    public string Description { get { return "按设定的深浅色切换。"; } }
    public ActionParamKind ParamKind { get { return ActionParamKind.Select; } }
    public string DefaultParam { get { return "dark"; } }
    public bool Repeatable { get { return false; } }

    // 每项是 "值" 或 "值|显示名"：显示名给用户看，值原样传进 Param。
    public string[] ParamChoices
    {
        get { return new[] { "dark|深色", "light|浅色", "auto|跟随系统" }; }
    }

    public void Execute(PluginContext context)
    {
        switch (context.Param)
        {
            case "light": /* ... */ break;
            case "auto": /* ... */ break;
            default: /* dark */ break;
        }
    }
}
```

规则：

- **不要改 `IPluginAction`**：给已有接口加成员会让所有旧插件编译失败，所以选项放在可选的
  `IPluginParamChoices` 上；不用下拉框的动作完全不用实现它。
- 选项里值为空或整项为空会被丢弃，不会出现空行。
- `DefaultParam` 命中某一项时，新绑定的快捷键默认选它；**没命中时用第一项**。
- 用户已经存下的值如果不在当前列表里（例如你换成版本后删了某个选项），宿主管不动它：
  快捷键仍保留原值，等你把它加回来就自动恢复；所以请保持值字符串稳定，显示名可以随时改。
- 第 1.25.2 版之前的宿主不认识 `Select`，插件文件在旧版上会编译失败（`CS0117`）。

### 4.4.2 自定义参数文案与列表摘要（`IPluginActionPresentation`，1.28.0 之后）

宿主的通用输入控件按 `ParamKind` 给默认标题和单位：`Count` 控件是「次数」和
「次」，快捷键/宏的列表行对 `Count` 使用 `动作名 ×数值`。这些是**按输入类型**
给的默认文案，不代表每个插件的参数语义。例如「目标字数」用 `Count` 承载时，
「次数／次／×24」会让用户误以为它表示重复执行 24 次。

需要改写这些**由宿主派生**的文案时，在动作类上额外实现可选接口：

```csharp
public interface IPluginActionPresentation
{
    string ParamLabel { get; }                 // 参数标题
    string ParamUnit { get; }                  // Count 数字框旁的单位
    string FormatSummary(string param);        // 列表行显示的整行文字
}
```

以每行目标字数为参数的动作可这样写（仍实现原来的 `IPluginAction`）：

```csharp
internal sealed class FormatAction : IPluginAction, IPluginActionPresentation
{
    public string Id { get { return "format"; } }
    public string Category { get { return "自动排版"; } }
    public string Name { get { return "一键字幕排版"; } }
    public string Description { get { return "按每行目标字数将文字排成短句列表。"; } }
    public ActionParamKind ParamKind { get { return ActionParamKind.Count; } }
    public string DefaultParam { get { return "20"; } }
    public bool Repeatable { get { return false; } }
    public void Execute(PluginContext context) { /* 读取 context.Param 排版 */ }

    public string ParamLabel { get { return "每行字数"; } }
    public string ParamUnit { get { return "字"; } }
    public string FormatSummary(string param)
    {
        return "一键字幕排版 · 每行约 " + param + " 字";
    }
}
```

编辑器显示「每行字数 [20] 字」，快捷键列表和宏步骤摘要显示
「一键字幕排版 · 每行约 20 字」，不再出现「次数」「次」或「×20」。规则：

- `ParamLabel`：对除了 `None` 以外的所有参数类型生效；返回 `null` 或空白时用
  上表的宿主默认标题。适合写清参数实际是什么，不建议填整句说明（说明用 `Description`）。
- `ParamUnit`：只影响 `Count` 的数字框；`null` 用默认「次」，空串或空白表示
  **不显示单位**，非空文字替换「次」。其它参数类型忽略该成员。
- `FormatSummary(param)`：返回快捷键列表、鼠标卡片以及宏步骤/摘要中该动作的
  **完整一行文字**，无需自己加省略号。返回 `null` 或空白则使用宿主默认格式。
  `param` 是规范化后的已存参数：`Count` 为 1–100 的十进制整数，`Select` 为选中项
  的值，其它类型为保存的文本；它仅用于展示，不会由回调写回配置。
- 宿主在加载动作时读取 `ParamLabel` / `ParamUnit`，在首次需要某参数的摘要时调用
  `FormatSummary` 并缓存结果。回调可能在 UI/重绘线程上执行，应快速、无副作用、
  可重入，不要在其中做重活或阻塞。抛异常、返回空白由宿主安全回退到默认文案。
- 展示文字会去除首尾空白、把换行/控制空白折叠为空格；标题/单位最长 24 个字符，
  摘要最长 120 个字符，超出会截断并加省略号。省略该接口的旧插件、使用其它
  `ParamKind` 的动作，以及内置动作的默认标题和摘要不变；宏步骤编辑器也会给
  `Count` 数字框显示同一单位（默认「次」，或插件给出的单位）。
- 该接口只改展示，不改参数类型、默认值、已存参数或传给 `Execute` 的
  `context.Param`；快捷方式和宏两个编辑器的 `Count` 数字框统一为 1–100。
  无需修改已保存的快捷键或宏。


### 4.5 可选：插件设置页（宿主统一绘制）

> 设置页属于 CapsLockLite 本体界面，不是插件的独立窗口。**新插件只描述配置元素，颜色、字体、圆角、间距、控件和绘制全部由宿主管理。**

> **主题适用范围（重要）**：本节（4.5.2 / 4.5.3 的配色约束、`PluginThemePalette` 与受控预览）只覆盖**插件设置页**，因为设置页是宿主界面的一部分。它**不适用于插件本体的界面**——悬浮指示器、镜片、独立窗口、弹窗等应使用插件自己的配色，默认不要跟随宿主主题；详见 4.8。只有确有必要（例如该窗口本身是宿主界面的延伸，或用户明确选择跟随主题）时才绑定，并应做成可关闭的选项。

#### 4.5.1 新契约：`IPluginWithSettingsSchema`

需要设置界面的新插件在实现 `IPlugin` 之外，**额外实现** `IPluginWithSettingsSchema`：

```csharp
public interface IPluginWithSettingsSchema
{
    PluginSettingsSchema CreateSettingsSchema();   // 返回 null 表示没有可配置项
}

public sealed class PluginSettingsSchema
{
    public string Title { get; set; }              // 省略时用插件名
    public string Description { get; set; }        // 可选：页面顶部的一句说明
    public List<PluginSettingsSection> Sections { get; set; }
}

public sealed class PluginSettingsSection
{
    public string Title { get; set; }
    public string Description { get; set; }        // 可选：分组说明
    public List<PluginSettingField> Fields { get; set; }
}

public enum PluginSettingKind { Toggle, Text, MultilineText, Number, Choice }

public sealed class PluginSettingField
{
    public string Key { get; set; }                // 必填，同一 schema 内唯一，建议用稳定英文键
    public string Label { get; set; }              // 必填，设置项名称
    public string Description { get; set; }        // 可选，说明效果；不要写颜色/样式标记
    public PluginSettingKind Kind { get; set; }
    public string DefaultValue { get; set; }       // 初始值；Toggle 用 "1" / "0"
    public string Placeholder { get; set; }        // Text 的输入提示，可选
    public string Unit { get; set; }               // Number 的后缀，如 "px"、"毫秒"
    public int Minimum { get; set; }               // Number 的闭区间，默认 0
    public int Maximum { get; set; }               // 默认 100，必须 >= Minimum
    public int Increment { get; set; }             // 步进，默认 1，必须 > 0
    public List<PluginSettingOption> Options { get; set; } // Choice 必填且至少一项
}

public sealed class PluginSettingOption
{
    public string Value { get; set; }              // 写回配置、传给插件动作的内部值
    public string Label { get; set; }              // 用户看到的文字
}
```

五种基本字段已经覆盖绝大多数插件选项：

| Kind | 宿主绘制的控件 | 存储的字符串 |
| --- | --- | --- |
| `Toggle` | 本体同款自绘开关 | `"1"` / `"0"` |
| `Text` | 单行主题输入框，可带 Placeholder | 原文 |
| `MultilineText` | 可内部滚动的多行主题文本域 | 原文（保留换行） |
| `Number` | 主题数字步进框 + 可选 Unit | 十进制整数；超出 Minimum/Maximum 时夹取 |
| `Choice` | 主题下拉菜单，显示 Option.Label | 选中项的 Option.Value |

最小示意（字段名和取值风格与随包示例 `samples/plugins/CapsLockLiteImeTools.cs` 一致，省略动作成员与 INI 控制器）：

```csharp
public sealed class ImeToolsSchemaExample : IPlugin, IPluginWithSettingsSchema
{
    public PluginSettingsSchema CreateSettingsSchema()
    {
        PluginSettingField style = new PluginSettingField
        {
            Key = "style", Label = "显示样式", Description = "选择中/英指示器的造型。",
            Kind = PluginSettingKind.Choice, DefaultValue = "ink"
        };
        style.Options.Add(new PluginSettingOption { Value = "ink", Label = "墨印" });
        style.Options.Add(new PluginSettingOption { Value = "capsule", Label = "胶囊" });

        PluginSettingsSection display = new PluginSettingsSection { Title = "样式与尺寸" };
        display.Fields.Add(style);
        display.Fields.Add(new PluginSettingField
        {
            Key = "size", Label = "显示尺寸", Kind = PluginSettingKind.Slider,
            DefaultValue = "120", Minimum = 80, Maximum = 200, Increment = 5, Unit = "%"
        });
        display.Fields.Add(new PluginSettingField
        {
            Key = "hideWithCursor", Label = "鼠标隐藏时同步隐藏",
            Description = "鼠标指针被系统或程序隐藏时让指示器淡出，指针恢复后淡入。",
            Kind = PluginSettingKind.Toggle, DefaultValue = "1"
        });

        PluginSettingsSchema schema = new PluginSettingsSchema
        {
            Title = "输入法工具",
            Description = "下面只调整指示器外观；配色只属于指示器，不随软件主题改变。"
        };
        schema.Sections.Add(display);
        return schema;
    }
    // 其余 IPlugin 成员照常实现……
}
```

宿主行为与校验：

- `CreateSettingsSchema()` 在打开设置页时调用；返回值只当作数据读取。Throw、返回无效 schema、Key 为空或重复（忽略大小写）、Label 为空、未知 Kind、Choice 没有 Options / Value 重复、Minimum > Maximum、Increment < 1 都会被捕获，状态栏提示具体原因，页面不会打开，主程序不受影响。
- 每个字段读写现有的插件键值存储（`plugins/<id>/settings.json`）。初次读取 Key 不存在时使用 DefaultValue；Toggle 缺省为关，Number 非整数或越界会安全回退/夹取，Choice 找不到存储值时用 DefaultValue 对应的选项，否则第一项。
- 每次有效编辑会写入并立即保存；离开页面时若仍有未保存改动，原有自动 `Save()` 规则照常执行。写入失败通过设置上下文报错。
- 页面由 `PluginSchemaSettingsView` 用本体的 `MCard`、`MToggle`、`MTextBox`、`MTextArea`、`MNumberBox`、`MComboBox` 绘制：间距、字体层级、圆角、焦点环、禁用态、滚动条、键盘操作、DPI 缩放全部继承宿主。改变主题后重建页面，已存值不丢。
- 插件**不能**在声明式页面里夹带自建 `Control`、GDI 绘制、颜色、字体名、图标文件或 HTML；这些字段表达不了的复杂可视化才考虑兼容接口，并先按下节约束设计。

#### 4.5.2 配色接口：给确实需要自绘的页面

旧契约继续可用，但已标为**兼容/自绘**。宿主在插件页二级标题明确显示「由 CapsLockLite 统一绘制」或「插件自绘设置页（旧接口）」。

`IPluginSettingsContext` 的旧成员不改；宿主上下文额外实现可选的：

```csharp
public interface IPluginThemedSettingsContext
{
    PluginThemePalette Palette { get; }            // 每次读取都是当前主题的不可变快照
}

public sealed class PluginThemePalette
{
    public string Id { get; }                      // obsidian / porcelain / graphite / oat / terracotta / mulberry
    public string Name { get; }                    // 深海曜石 / 晨雾瓷 / 石墨 / 燕麦 / 赤陶 / 莓紫
    public bool IsDark { get; }
    public int Dpi { get; }
    public Color Canvas { get; }                   // 页面背景
    public Color Surface { get; }                  // 卡片
    public Color SurfaceAlt { get; }               // 次级面 / 凹槽
    public Color SurfaceHover { get; }
    public Color SurfacePressed { get; }
    public Color Field { get; }                    // 输入井
    public Color Layer { get; }
    public Color Border { get; }                   // 常规描边
    public Color BorderStrong { get; }
    public Color TextPrimary { get; }
    public Color TextSecondary { get; }
    public Color TextMuted { get; }
    public Color Accent { get; }
    public Color AccentHover { get; }
    public Color AccentPressed { get; }
    public Color AccentSoft { get; }               // 选中/提示软底
    public Color AccentBorder { get; }
    public Color OnAccent { get; }                 // 强调实底上的文字
    public Color Success { get; }
    public Color Warning { get; }
    public Color Danger { get; }
    public Color DangerSoft { get; }
    public int RadiusCard { get; }                 // 已乘 DPI 的像素值
    public int RadiusControl { get; }
    public int RadiusChip { get; }
    public int ControlHeight { get; }
}
```

用法（旧式页面也可以只拿配色）：

```csharp
IPluginThemedSettingsContext themed = context as IPluginThemedSettingsContext;
if (themed != null)
{
    PluginThemePalette p = themed.Palette;
    view.BackColor = p.Canvas;
    card.BackColor = p.Surface;
    title.ForeColor = p.TextPrimary;
    hint.ForeColor = p.TextSecondary;
    button.BackColor = p.Accent;
    button.ForeColor = p.OnAccent;
    button.FlatAppearance.BorderColor = p.AccentBorder;
    // p.RadiusCard / p.RadiusControl / p.ControlHeight 已经按 p.Dpi 缩放
}
```

`PluginHostInfo.Theme` 是插件加载时的同型快照，供 `IPluginHosted.Initialize` 读取（主要用于设置页 / 设置预览等宿主界面，或用户明确选择跟随主题时）；设置页打开时应读取 `themed.Palette` 得到当时主题。**插件本体默认不要用它上色（见 4.8）。** `context.DarkMode` 与 `context.AccentColor` 仍保留给旧插件，分别等于 `Palette.IsDark` / `Palette.Accent`；新代码不要用布尔值自己拼第二套色板。

#### 4.5.3 设置页界面约束（规范）

1. **默认且优先使用 4.5.1 声明式接口。** 能用 Toggle / Text / MultilineText / Number / Choice 表达的设置，不得自绘、不得引入 WinForms 原生 `CheckBox` / `ComboBox` / `TextBox` 混搭。新插件提交若仍用旧接口自建整套页面，应改为 schema。
2. **自绘只用于声明式覆盖不了的真实可视化**（例如实时预览、拾色盘、波形或拖拽排序）。常规标题、说明、分组卡、保存/重置按钮仍服从宿主框架；不复制窗口标题栏、返回按钮、左侧导航或插件列表。
3. **设置页的颜色只能来自 `PluginThemePalette` 的语义角色。** 禁止写死十六进制、`Color.White/Black`、`SystemColors`、Windows 系统强调色、按 `DarkMode` 硬分支的两套手调色；不要假设某个主题的 Surface 一定是白或黑。需要透明叠色时从语义色 `Color.FromArgb(alpha, role)` 派生。语义色采用六套宿主主题：两套冷调元老（深海曜石／晨雾瓷）、低调研磨（石墨／燕麦）、大地暖色（赤陶）、烟莓暮色（莓紫）。**本条只约束设置页，不是插件本体的配色要求（见 4.8）。**
4. **控件几何服从宿主。** 卡片圆角用 `RadiusCard`、常规控件用 `RadiusControl`、胶囊/小标签用 `RadiusChip`；行高、控件高度、边距、图标和字体大小乘 `Dpi/96`，随 `ControlHeight` 对齐。不要在页面内固定像素导致 125%/150% 截断。
5. **材质克制。** 大面积使用 Canvas / Surface / SurfaceAlt 的静息面，Accent 只标焦点、主操作与开启状态，Success / Warning / Danger 只表达语义；不用霓虹发光、彩虹渐变、强投影、纯黑纯白硬边、每行独立色块或自带亮/暗模式切换。
6. **同一页面必须通过六套主题检查。** 文字在所属底色上保持足够对比（正文建议不低于 4.5:1，辅助说明不低于 3:1），焦点可通过键盘到达且有清晰焦点环；禁用、悬停、按下态不得只靠色相区分。页面宽度变化时应能换行或重排，不得横向裁掉控件。
7. **只用公开契约，不反射宿主私有成员。** 不遍历宿主控件树去强改 `Theme` 或 WinForms 属性；需要新增角色或控件类型时走可选接口与宿主实现，不让每个插件重复造轮子。

`IPluginWithSettings` / `IPluginSettingsPage.CreateView` 是兼容入口：旧的 `CreateView(context)` 会得到宿主提供的滚动容器和页面框架，离开时返回控件被销毁，页面 `IDisposable` 也会被释放。新页面不应再以该路径为起点。




#### 4.5.4 契约 v2：滑杆、配色、动作、受控预览与自管运行态

v2 是向后兼容的扩展：v1 的字段、键值存储、默认值与校验行为不变。新增成员都在 `PluginSettingsSchema.cs`，全部是公开契约。

```csharp
public enum PluginSettingKind { Toggle, Text, MultilineText, Number, Choice, Slider, Color }
public enum PluginSettingEditor { Automatic, Dropdown, Segmented } // 仅 Choice；默认 Automatic=下拉
public enum PluginSettingActionStyle { Secondary, Primary, Danger }

public sealed class PluginSettingField {
    public PluginSettingEditor Editor { get; set; } // Choice 可用 Segmented 画成分段选择
    // Slider 复用 Minimum / Maximum / Increment / Unit / DefaultValue，值存整数字符串
    // Color 存 "#RRGGBB"；DefaultValue 必须为六位 RGB；Options 是可选预设色样（Value 为颜色、Label 为名称）
}
public sealed class PluginSettingAction {
    public string Id, Label, Description; public PluginSettingActionStyle Style;
    public bool RequiresConfirmation; public string ConfirmationText;
}
public sealed class PluginSettingsSchema {
    public List<PluginSettingAction> Actions { get; set; } // 底部由宿主 MButton 绘制
    public bool UseHostStorage { get; set; }               // 默认 true，旧通用 settings.json
    public string PreviewTitle { get; set; } public int PreviewHeight { get; set; } // 逻辑像素，0=无预览
}
public interface IPluginSettingsSchemaController { // 可选，与 IPlugin 实现在同一个类上
    string ApplySetting(string key, string value);  // 校验→应用运行态→写自己的 INI→返回规范化值；抛异常=拒绝
    void RunSettingAction(string actionId);         // 成功返回后宿主重新调用 CreateSettingsSchema()
}
public interface IPluginSettingsPreview {            // 可选；仅 schema 声明 PreviewHeight>0 时创建视口
    void PaintPreview(Graphics g, Rectangle bounds, PluginThemePalette palette);
}
public interface IPluginThemeAware {                 // 可选；换主题或 DPI 重建时通知已加载实例
    void OnThemeChanged(PluginThemePalette palette);
}
```

**校验（打开页面时针对实例检查）**

- `Slider` 与 Number 一样要求 Minimum ≤ Maximum、Increment > 0；滑杆支持拖动、点击轨道、滚轮、方向键、PageUp/PageDown、Home/End，按 Increment 离散、夹取到闭区间并显示 Unit。Number 仍接受范围内的任意整数，不被强制吸附到步进点。
- `Color` 的默认值与每个预设色样必须是 `#RRGGBB`；控件显示预设圆形色样、独立当前色样与十六进制值，点击/空格/回车打开宿主主题取色弹层（预设格、可键盘编辑的十六进制值、应用/取消）。宿主不解释颜色语义；某色是否有特殊含义由插件控制器自己拒绝并回滚。
- `Editor != Automatic` 只能用于 Choice；`Segmented` 最多 8 项，超过请用下拉。
- `Actions` 不能为空项，Id 非空且不重复，Label 非空，Style 必须是已定义枚举值。危险样式或 `RequiresConfirmation=true` 时宿主显示主题确认框，文案用 `ConfirmationText`，缺省则询问是否执行该动作。
- `UseHostStorage=false` 或声明了动作，实例必须实现 `IPluginSettingsSchemaController`；`PreviewHeight` 必须在 0–800 且大于 0 时必须实现 `IPluginSettingsPreview`。不满足时按无效 schema 处理：页面不打开，状态栏说明原因。

**自管运行态（高级插件）**

- `UseHostStorage=true`（默认）：沿用 v1，每次有效编辑写入 `plugins/<id>/settings.json`；此时初始值来自该存储。
- `UseHostStorage=false`：宿主完全不读也不写该通用文件；初始/当前值来自 schema 的 DefaultValue（插件应从自己的实时配置生成它们）。每次控件提交调用 `ApplySetting(key, 规范化前值)`。插件负责验证、应用到内存运行态并写已有 INI；先写成功再替换内存，失败抛异常。返回值可以是规范化后的字符串（颜色大写/缩写、夹取结果等），宿主用其显示并作为下次值。抛异常（或返回 null）时宿主恢复旧控件值、在状态栏报告异常消息，不保存通用存储；插件必须保持旧运行态以及磁盘旧配置，不能部分应用。
- 动作 `RunSettingAction(actionId)` 成功返回后，宿主重建声明式页面并重读 `CreateSettingsSchema()`；因此“显示/隐藏指示器”的按钮文案、动态选项或显示器列表会随状态更新。抛异常则只提示，不刷新成半成功状态。按钮执行中不可重入刷新；页面本身在动作后关闭旧实例再重开。
- 即时回调只应在验证通过后应用；不要把同步回调排到后台线程再返回成功。宿主控件更新期间不重复提交（防止 `ValueChanged` 递归）。

**受控预览（唯一允许插件拿 Graphics 的声明式入口）**

- 只有 `PreviewHeight>0` 且实例实现 `IPluginSettingsPreview` 时，宿主才在页面顶部创建带标题的 `MCard` 与双缓冲、按 DPI 的只读 `PluginPreviewViewport`；插件只画传给它的 `bounds` 内的内容（例如指示器样式/颜色），用传入的只读 `palette` 取背景。不要创建控件、不清整页背景、不画卡片标题/按钮或页面边框；不要依赖具体窗口尺寸、读取宿主私有成员或把 Graphics 保存到回调之后。
- 宿主清理背景、建立裁剪并以异常隔离调用；插件绘制异常只记日志，不拖垮主程序。预览在每次成功提交后失效重绘；主题切换时宿主用新主题重建整页与新调色板快照。

**换肤通知与 DPI（可选，默认不要用于插件本体）**

```csharp
public sealed class ExampleSettingsAware : IPlugin, IPluginThemeAware {
    PluginThemePalette _palette;
    public void OnThemeChanged(PluginThemePalette palette) { _palette = palette; /* 重绘依赖宿主主题的设置页/预览，不要默认去改插件本体配色 */ }
}
```

`PluginThemePalette` 与 `IPluginThemedSettingsContext.Palette` 同型，含六套命名主题的语义色、IsDark、Dpi 与已按 DPI 缩放的圆角/控件高度。`PluginRuntime` 在宿主换肤/DPI 重建后逐个通知已加载且实现 `IPluginThemeAware` 的实例；每个回调独立 try/catch 并写日志，一个插件抛错不影响其他插件或主窗口。通知在 UI 线程调用；耗时工作仍自行排队。没有实现该接口的插件不受影响。

插件本体（悬浮指示器、镜片、独立窗口、弹窗）**默认不应**因为收到 `OnThemeChanged` 就把自己的配色换成宿主主题；该接口用于确实需要跟随宿主的界面（主要是设置页相关绘制，或用户主动选择「跟随宿主主题」的本体外观）。插件自绘本体应按自己的配色绘制，在自己的窗体里处理 DPI 变化即可——**DPI 适配是要求，跟随宿主配色不是**。

**随包分发的真实示例：输入法工具插件（`com.capslocklite.ime.tools`）**

完整源码见 `samples/plugins/CapsLockLiteImeTools.cs`，同时随发布包与插件包分发。它综合覆盖 schema v2 的声明式页面、控制器、受控预览与自管运行态，而且插件本体与宿主主题完全分开：

- **设置页**：三张宿主卡「样式与尺寸」「配色」「显示」，共 13 个字段，覆盖 `Choice`（含 `Segmented` 样式选择）、`Slider`、`Color`、`Toggle`。`UseHostStorage=false`；初始值由插件从自己的 `ime-tools.ini` 生成；`ApplySetting` 先校验、写盘成功后才替换运行态并通知悬浮层重绘，失败时抛异常由宿主回滚控件。没有自绘控件、自建页面或底部动作按钮。
- **受控预览**：`PreviewHeight=188`；`PaintPreview` 只用传入的 `PluginThemePalette` 画预览卡底板与说明字，指示器本体则用插件自己的 `ImePalette`（六套独立配色 + 自定义中文色，英文态固定暖白中性面）。宿主换肤或 DPI 变化只影响设置页，不会改变屏幕上的指示器配色。
- **自管运行态**：设置在 `ime-tools.ini`，与插件目录一起迁移；指示器开关 `enabled` 遵循 4.9 的可选约定，重启后恢复上次状态。旧的 `allowInjection` / `role.*` 配置键只做忽略，不再写出。
- **插件本体**：常驻悬浮层不使用宿主主题；五套指示器样式、语言切换动画、靠边换位缓动与渲染节流都独立实现，详见第 11 节。`IPluginThemeAware` 不参与本体配色。

> 本插件示范了 4.8 的边界：设置页融入宿主六套主题与 DPI，插件本体保持自己的视觉与设计自由。新插件应参考这一点，而不是把两个界面绑在同一套颜色上。

实现顺序建议：先只读描述与校验，再实现 `CreateSettingsSchema`；需要自管 INI 或动作时先做控制器与事务回滚，最后才实现受控预览/换肤。不要用旧 `IPluginWithSettings` 包一层新页面来绕过契约。

---

### 4.6 可选：插件自己的数据目录

插件文件位于 `plugins\<插件 Id>\`。如果插件需要在**宿主启动时**（设置页还没打开）读取自己的配置，
或想把数据文件放在源码旁边，实现可选的 `IPluginHosted`：

```csharp
public interface IPluginHosted
{
    void Initialize(PluginHostInfo host);
}

public sealed class PluginHostInfo
{
    public string PluginId { get; }        // com.capslocklite.ime.tools
    public string PluginFile { get; }      // …\plugins\com.capslocklite.ime.tools\CapsLockLiteImeTools.cs
    public string DataDirectory { get; }   // …\plugins\com.capslocklite.ime.tools（一定存在）
    public string PluginsRoot { get; }     // …\plugins
    public int Dpi { get; }
    public bool DarkMode { get; }
    public Color AccentColor { get; }
}
```

调用时机：实例创建之后、`CreateActions()` 之前，每次加载调用一次。

需要长期运行的开关型功能可以在 `Initialize` 中读取自己的配置并恢复开关状态；这是可选的约定，只适合需要开机启动 / 长期运行的插件，见 4.9。`PluginHostInfo` 里的 `Theme` / `DarkMode` / `AccentColor` 只用于确有必要跟随宿主主题的界面，插件本体默认不要用它们上色（见 4.8）。

> 导入阶段只编译检查元数据，**不会**创建插件实例或调用 `Initialize`；只有你确认信任、宿主真正加载插件时才会调用。
> 此时 `DataDirectory` 指向最终的 `plugins\<插件 Id>\`，可以在 `Initialize` 里读写自己的配置。

示例（输入法工具插件）：

```csharp
public sealed class ImeToolsHostedExample : IPlugin, IPluginHosted
{
    public void Initialize(PluginHostInfo host)
    {
        ImeToolsConfig.DataDirectory = host.DataDirectory;
    }
}
```

这样 `ime-tools.ini` 与 `CapsLockLiteImeTools.cs` 就在同一个目录，迁移或备份只需要拷一个文件夹。
旧版本把配置写在配置目录根下也没关系：插件可以在新位置缺失时读取一次旧文件，再保存到新位置。

### 4.7 可选：停止/清理

插件如果启动了自己的线程、定时器、键盘钩子或窗口，建议额外实现 `IPluginLifecycle`：

```csharp
public interface IPluginLifecycle
{
    void Shutdown();
}
```

宿主在重载、禁用、卸载插件前调用 `Shutdown()`；如果插件同时实现 `IDisposable`，宿主也会调用 `Dispose()`。
这是**尽力而为**的约定：插件在 `Shutdown` 之外启动的代码仍可能运行到进程退出，所以卸载一个已加载的插件时，
宿主会退出程序，重新启动后才算彻底停止。请不要在 `Shutdown` 里做长时间阻塞操作。

### 4.8 插件本体界面与宿主主题（规范）

4.5.2 / 4.5.3 的配色规则只约束**插件设置页**（设置页是宿主界面的一部分，必须随宿主六套主题融合）。插件**本体**的界面——悬浮指示器、镜片、独立窗口、弹窗、托盘图标等——属于插件自己的视觉，规范如下：

1. **默认不要绑定宿主主题。** 插件本体应使用自己的配色与视觉语言；需要用户选择时，由插件自己提供预设 / 自定义配色（例如常驻的输入法指示器应自带几套配色，与宿主主题无关）。
2. **不要把宿主主题当作唯一或默认色源。** 宿主主题是软件界面的选择，不代表用户希望所有常驻在屏幕上的插件外观都跟着变。把插件本体强绑定到宿主主题，会把宿主的几套主题强加给插件，牺牲插件的设计自由和用户的选择权。
3. **只有确有必要时才跟随宿主主题。** 例如该窗口本身就是宿主界面的延伸，或用户在插件设置里明确选择「跟随 CapsLock Lite 主题」。即使如此，也应把它做成可关闭 / 可覆盖的选项，并在所有宿主主题下保持可读性与对比度。
4. **DPI 与配色分开。** 宿主换肤或 DPI 变化时，`IPluginThemeAware.OnThemeChanged` 默认只用于确实依赖宿主主题的设置页相关界面（或用户选择跟随主题的本体）；插件自己的窗口自行处理 DPI 缩放与重绘即可。
5. **旧字段仅兼容。** `PluginHostInfo.DarkMode` / `AccentColor` 与 `PluginContext.DarkMode` / `AccentColor` 为兼容保留；新插件不要用它们给插件本体上色。

### 4.9 可选约定：需要长期运行的插件可从重启中恢复开关状态

宿主每次启动、导入并信任、或点「重新加载」时，都会重新加载所有已信任插件并调用 `Initialize`（见 3.2）；信任是持久的，除非取消信任、卸载或文件被改动导致哈希不匹配。利用这一点，**需要开机启动或长期运行的开关型插件**可以采用下面的约定：

1. 用快捷键或设置页切换常驻功能的开 / 关时，把状态写进插件自己的配置文件（例如 `xxx.ini` 的 `enabled=1/0`），并保证运行态与磁盘一致（写入失败要回滚运行态或明确报错）。
2. 在 `Initialize` 中读取该状态：若为开启，就恢复该常驻功能；读取 / 恢复失败只记日志，不影响插件其余动作。
3. 用户关掉它时写入关闭状态，下次启动保持关闭，不要无条件重新打开。

**这是可选的推荐做法，不是强制要求。** 只有**需要开机启动、长期运行**的插件（如常驻的输入法指示器、状态悬浮层）才适合这样做：它的开关语义是“持续开着 / 关掉”，用户期望重启后延续。

**不适合的插件不要照搬**：一次性动作（截图、文本排版、切换音频设备等）和按快捷键临时弹出的窗口不要在 `Initialize` 中自动打开界面或启动常驻服务；它们只应恢复自己的**设置**（样式、大小、倍率等），开关状态保持关闭，由用户按键触发。否则每次开机或重启都会突然弹出窗口，反而打扰用户。宿主不会替插件保存或恢复这个开关状态，是否实现由插件自己决定。

---

## 5. 命名与校验规则（不满足则整个插件不加载）

### 5.1 插件 Id

- 正则：`^[a-z0-9][a-z0-9_-]*(\.[a-z0-9][a-z0-9_-]*)+$`
- 长度 ≤ 64，至少两段，例如 `com.capslocklite.ime.tools`
- 在所有已加载插件中必须唯一

### 5.2 动作 Id

- 正则：`^[a-z0-9][a-z0-9._-]*$`
- 长度 ≤ 48
- 同一插件内唯一

### 5.3 完整动作 Id（软件自动拼接，你不要手写）

```
plugin.<插件 Id>.<动作 Id>
例如：plugin.com.capslocklite.ime.tools.switch
```

- 完整 Id 长度 ≤ 120；
- 与其它动作（含内置动作、其它插件动作）冲突时，**后加载的插件失败**。

### 5.4 其它硬性要求

| 检查 | 失败后果 |
| --- | --- |
| 编译 0 错误 | 插件标记「失败」，不影响其它插件 |
| 恰好一个 public `IPlugin` 实现 | 同上 |
| `Name` 非空（插件与动作） | 同上 |
| `CreateActions` 非 null、非空 | 同上 |
| 动作实例非 null | 同上 |

失败原因可在「插件」页双击该行查看，含 `文件(行,列): CSxxxx 说明`。

---

## 6. 触发与连发

- 插件动作可以绑定为 **Caps 层组合键**（必须勾选 Caps Lock，只支持 Caps 层，不注册系统级全局热键）。
- `Repeatable = false`：触发器只能是「按一次」。
- `Repeatable = true`：可选「按住连发」——按住约 450ms 后开始，每 33ms 触发一次（每秒 30 发）；受 25ms 同 id 节流限制。
- 连发只对「按住主键」有效；松开主键或 Caps Lock 立即停止。

---

## 7. 线程、异常与日志

| 事项 | 约定 |
| --- | --- |
| 执行线程 | 专用插件 STA 线程（有消息循环），可直接操作剪贴板、`System.Windows.Forms`；不是主界面/键盘钩子线程 |
| 时长预算 | 建议 < 200ms；长任务请 `ThreadPool` / `Task`，完成后用 `context.Report` |
| 异常 | 宿主捕获 → 状态条 + `error.log`；同一动作异常不会影响其它快捷键 |
| 日志 | `context.Log("…")` 写入 `<配置目录>\error.log`，前缀带插件 Id |
| 模态对话框 | 会阻塞插件动作队列（不影响主界面/钩子）；交互动作应自行防重入 |

### 7.1 需要界面交互的动作（进阶）

契约不提供任何 UI 接口，但 `Execute` 运行在宿主的**专用插件 STA 线程（带消息循环）**上，可以直接创建并显示自己的窗体。因此选择区域、确认框这类交互完全可以在插件内完成，**不需要修改插件规则**。本插件的设置页与预览全部由宿主绘制，不在此列；常驻悬浮层的窗口与动画见第 11 节。

做法与约束：

1. **先定格，再显示窗口。** 例如区域选择或截图：先处理或冻结画面，再显示覆盖窗体，否则覆盖层会把自己画进去。
2. **用模态 `ShowDialog()` 等用户操作**，返回后立即销毁窗口；不要留下长期打开的窗体。
3. **自己防重入。** 交互期间宿主的热键仍然有效，用静态标志拒绝重复进入。
4. **自己处理 DPI。** 宿主进程是 PerMonitorV2，`Screen`、`CopyFromScreen` 与窗体 `Bounds` 都是物理像素；按虚拟桌面矩形建窗即可一一对应。
5. **界面自己画，但不要默认绑定宿主主题。** 宿主的设置页主题（`PluginThemePalette`）只用于插件设置页；插件自己的交互窗口应使用自己的配色与字体，自行处理 DPI 缩放（见 4.8）。
6. **`Repeatable = false`。** 交互型动作不应支持按住连发。
7. **不要把无窗口的长耗时计算塞进 `Execute`。** 模态交互阻塞动作队列是预期行为，纯计算请自行开线程。

---

## 8. 插件缺失、卸载与配置保留

这是插件机制里最需要理解的一条：

- 快捷键配置里保存的是**完整动作 Id**（`plugin.xxx.yyy`）。
- 如果对应的 `.cs` 被删除、编译失败或改名，软件**不会**把快捷键改成「不执行任何操作」，而是：
  - 保留动作 Id、参数、触发类型；
  - 列表里显示为 `插件动作未加载：<完整 Id>`；
  - 触发时状态条提示 `插件动作未加载：…`。
- 插件恢复后，原快捷键**自动恢复可用**，参数不丢。

因此：卸载插件不会破坏用户的快捷键配置；已加载插件被卸载时程序会退出，重新启动后完成清理。

---

## 9. 安全模型（重要）

- 插件是**未沙箱化的本机代码**，与本软件同进程、同权限运行，可以读写文件、访问网络、调用任意 API。
- 插件子系统默认**禁用**；只有用户在「插件」页启用，并逐个信任文件（按 SHA-256）后才会加载。
- 导入时只编译并检查元数据，**不会**实例化插件；被修改过的已信任文件哈希不匹配，会自动停止加载。
- 信任一个插件意味着你允许它以当前用户权限执行任意代码。**只信任你已阅读并确认来源的插件文件**。
- 若以管理员身份运行 CapsLock Lite，插件也会获得管理员权限；不要在高权限会话中加载未审查的插件。
- 卸载已加载插件时宿主会退出，以确保其后台线程/钩子停止；这是 .NET 程序集无法单独卸载的补偿措施。

---

## 10. 兼容性

- 契约版本：`PluginRuntime.ApiVersion = 1`。
- 宿主新增能力时优先使用**可选接口**（例如 `IPluginWithSettings`、
  `IPluginParamChoices`、`IPluginActionPresentation`）：不实现它的插件完全不受
  影响，只有实现了的插件才需要跟进。`IPluginActionPresentation` 是纯展示扩展，
  不改变参数语义或存储格式。
- 插件每次加载都会针对**当前版本**的宿主编译：
  - 宿主新增接口成员、删除枚举值、改签名 → 插件会得到**明确的编译错误**，而不是运行期崩溃；
  - 因此升级 CapsLock Lite 后，请打开「插件」页确认状态，必要时更新插件源码。
- 插件不会因为宿主的小版本升级而失效，除非它用到了被改动的 API。

---

## 11. 完整示例：输入法工具插件

完整源码见 `samples/plugins/CapsLockLiteImeTools.cs`（插件 Id `com.capslocklite.ime.tools`，版本 2.1.4）。它同时随仓库、发布包、源码包和插件包分发，导入并信任即可用。这里不再内嵌全部源码，只说明架构与可复用的做法。

### 11.1 功能与结构

- 一个 `public sealed` 插件类同时实现 `IPlugin`、`IPluginHosted`、`IPluginWithSettingsSchema`、`IPluginSettingsSchemaController`、`IPluginSettingsPreview`、`IPluginLifecycle`；单文件 C# 5，只引用 `CapsLockLite.exe` 与 .NET Framework 自带程序集，无外部资源、无注入 DLL、不需要管理员权限。
- 两个动作：
  - `switch`：按快捷键「选项」里选定的输入法或键盘布局，按固定顺序发送 Win+Space 步进；通过枚举的 TSF 输入法列表和前台 HKL 判断当前位置，不注入输入法进程。目标不存在、未启用或无法确认时给出明确错误。
  - `toggle`：开关「中英指示器」，状态写入 `ime-tools.ini` 的 `enabled=1/0`，重启后按 4.9 恢复。
- 中/英判定只看 Windows 输入语言（HKL 的语言族）：中文族显示「中」，英文族显示「英」，不读取输入法内部中英模式；前台窗口临时为空（如按住任务栏按钮）时按实际采样结果更新，不因鼠标按键状态特殊保留。
- 指示器支持 5 套样式（墨印、胶囊、翻牌、涟漪、书签）、6 套独立配色 + 自定义中文色、尺寸 80–200%（步进 5%）、方位 0–360°、距光标 0–150 px、不透明度 60–100%、投影角度/距离、刷新率 60/75/90/120/144/165/240/360 Hz。

### 11.2 动画设计思路

- **时间驱动，不在事件里翻状态。** 换字动画、位置缓动和淡入淡出都保存进度/起点，在渲染 tick 里用真实经过时间推进；状态重定向可逆（快速连续切语言不会排队）。换字用 `LanguageBlend`：正在中→英时又切回中文，会把 `FromZh` 改为英文、`Mix` 翻成 `1-Mix`，因此连按只改变目标，不会重新从零播放。五套样式的动画时长为 230–320 ms：胶囊是滑块位移 + 字形交叉淡入，翻牌是 3D 翻面，涟漪、书签、墨印各自用几何参数驱动。
- **位置用一阶指数缓动，不用固定关键帧。** 目标位置按当前显示器工作区、方位角、尺寸、DPI、光标尺寸与净空计算；跟随用 `1 - exp(-dt / 0.016 s)` 逼近目标，单帧 `dt` 上限 33 ms 防止长掉帧后瞬移。距离超过 `240 × DPI` 时直接落位；靠边放不下时翻到反方向并带 `2 × DPI` 滞回，避免在边界来回抖；翻边与跟随共用同一条缓动，所以“靠边换位”不是单独的补间，而会自然延续。该缓动由设置项「中英指示器缓动」（`easing`，默认开启）控制，开启时 60 Hz 下一帧约完成 65% 的剩余距离；关闭后位置跟踪与渲染/垂直同步调度解耦：1 ms 轮询线程在光标移动时投递移动消息，UI 线程用 `SetWindowPos` 移动分层窗口（保留已有内容，不重绘），约 1–2 ms 内提交到下一次合成，不再等渲染 tick，没有延迟与阻尼，适合要求刚性跟随的用户。
- **淡出与淡入按存在感建模。** `_presence` 0→1 为 160 ms，1→0 为 130 ms；透明度 = `presence × 不透明度`。所有视觉“隐藏”先经过这层透明度，避免直接 `ShowWindow(SW_HIDE)` 造成硬切。光标被隐藏而进入节能停放时，窗口本身不隐藏：先把分层画面推成全透明（`UpdateLayeredWindow` 的 `SourceConstantAlpha=0`），否则指针已被系统/程序隐藏时，隐藏光标下方的窗口会让系统重新评估光标并重新显示鼠标指针（例如文本编辑器换行把指针隐藏后，鼠标指针会在指示器消失的那一刻冒出来）。
- **节流/节能与动画解耦。** 光标可见性只由 `GetCursorInfo` 决定（含空白光标检测），不因任意鼠标按键按下而强制显示；光标隐藏（+ 200 ms 防抖）时先淡出，并把分层画面推成全透明（窗口保持显示，不调用 `ShowWindow(SW_HIDE)`；避免系统因窗口显隐重新显示已被隐藏的鼠标指针），再切回 100 ms 低频轮询；轮询里仍按真实经过时间推进 `UpdatePlacement`，靠边换位和跟随状态不会冻结；恢复时先算好新位置与低透明度分层内容，直接提交 `UpdateLayeredWindow` 并淡入（窗口一直在显示，无需再 `ShowWindow`）。
- **参数化动画，避免每种样式重写调度。** 样式只提供 `DurationMs` 和几何常量；`Anim.Smooth`、`Anim.Lerp` 等纯函数统一缓动，颜色混合在 `ImeColor` 中处理。新增样式只需实现绘制，不需要碰计时、淡入淡出或位置逻辑。

### 11.3 渲染调教思路

- **分层窗口，不是每帧填 Form。** 悬浮层创建为 `WS_POPUP + WS_EX_LAYERED + WS_EX_TRANSPARENT + WS_EX_TOOLWINDOW + WS_EX_NOACTIVATE + WS_EX_TOPMOST`，用 `UpdateLayeredWindow` 提交 32bpp 预乘 alpha 的 DIB；`WM_NCHITTEST` 返回透明、`WM_MOUSEACTIVATE` 不激活，`OnPaint` 留空，确保不抢焦点、不拦截鼠标、不产生 WinForms 重绘闪烁。
- **帧驱动用 DWM 合成节拍，不用整数毫秒计时器猜。** 60Hz 的 `SetTimer(15)` 在默认 15.625 ms 节拍上实际约 64Hz，且有消息合并抖动，录屏逐帧可见重复帧；16/17 ms 也无法精确对齐 60Hz。这里改为后台线程循环 `DwmFlush()`，每次等待一次桌面合成，再用 `Stopwatch` 按所选 Hz 目标和 0.5 ms 容差决定是否提交该帧；目标高于实际合成率时自动封顶，目标不能整除合成率时按绝对截止时间平均（如 144Hz 屏设 60Hz 会在 13.89/20.83 ms 间交替）。提交前只发消息并合并未处理帧（`_tickPosted`），UI 线程忙时宁可丢帧也不堆积延迟。
- **按需提交。** 只有 `_surfaceVersion`、窗口坐标或透明度变化时才调用 `UpdateLayeredWindow`；样式/配色/尺寸改变只重画位图一次并复用 DIB。字体、文本格式按需缓存，几何按 DPI 缩放。
- **DPI 与小数缩放。** 用 `GetDpiForMonitor` 取所在显示器的有效 DPI，尺寸、方位净空、光标度量与投影都按 DPI 缩放；对必须视觉对称的几何（胶囊滑块上下边距）按设备像素取整，而不是在逻辑单位里留半像素；字体居中偏差用实测光学补偿（本插件 `glyphLift = 0.7`）修正，避免高分屏/非整数缩放出现“上大下小”。Per-Monitor V2 下直接使用物理像素，坐标计算不经过 WinForms 的逻辑缩放。
- **置顶只在显示时做一次，之后不再争抢。** 每次 `ShowWindow(SW_SHOWNOACTIVATE)` 显示窗口之后调用一次 `ApplyTopMostOnShow()`：`SetWindowPos(HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOREDRAW | SWP_NOSENDCHANGING)`，`SWP_NOREDRAW/SWP_NOSENDCHANGING` 避免置顶触发重绘。没有定时遮挡检查、没有淡出→透明等待→重新置顶→淡入的重排，也没有 shell 高层窗口或输入法候选框的窗口名单（`EnumWindows`、`GetWindow` 等扫描已删）。之后被输入法候选框、任务栏、开始菜单或任何常驻置顶窗口盖住就让它盖住：被遮住时本来也用不到指示器，不做注定失败且会每秒闪烁的置顶重试；需要时下次显示再置顶一次。
- **Aero Peek 由 DWM 属性排除。** 对悬浮层设置 `DWMWA_EXCLUDED_FROM_PEEK = TRUE`，任务栏缩略图悬停进入 Peek 时不让 DWM 把窗口淡成玻璃并在退出时恢复旧缓存；否则即使插件一直在渲染，Peek 退出也会先闪旧位置再跳新位置。
- **输入法判定与渲染分开。** 采样线程只在状态变化时发消息，渲染线程不在每帧重新查焦点/HKL；只有样式/DPI/配色变化时才重建位图，普通帧只更新位置和 alpha。颜色与宿主主题解耦，设置页预览才读取宿主 `PluginThemePalette`。

### 11.4 从本插件可以复用的做法

- 常驻视觉插件先定义“存在感/透明度”与“内容状态”两套状态，再按时间推进；不要让 `ShowWindow` 参与动画。
- 更新频率用 DWM 合成/系统实际帧源来节拍，不要用整数毫秒 timer；`timeSetEvent(16)` 仍会在 60Hz 上慢慢错位。
- 每帧只做必要的 DIB 提交；字体、位图、画刷、分层表面按需重建；UI 线程与采样线程用消息解耦。
- DPI 适配要处理设备像素取整与字体光学居中；配色、窗口透明度、置顶、Peek 排除分别处理，不要混在一个开关里。
- 设置页只描述数据，宿主负责视觉；本体保留自己的配色与动画，参考 4.8 的边界。

---

## 12. 最小模板（复制即用）

```csharp
using CapsLockLite;

public sealed class MyPlugin : IPlugin
{
    public string Id { get { return "com.example.hello"; } }
    public string Name { get { return "示例插件"; } }
    public string Version { get { return "1.0.0"; } }
    public string Author { get { return "你的名字"; } }
    public string Description { get { return "演示用插件。"; } }

    public IPluginAction[] CreateActions()
    {
        return new IPluginAction[] { new HelloAction() };
    }
}

public sealed class HelloAction : IPluginAction
{
    public string Id { get { return "hello"; } }
    public string Category { get { return "示例"; } }
    public string Name { get { return "打招呼"; } }
    public string Description { get { return "在状态条显示一条消息。"; } }
    public ActionParamKind ParamKind { get { return ActionParamKind.Text; } }
    public string DefaultParam { get { return "你好"; } }
    public bool Repeatable { get { return false; } }

    public void Execute(PluginContext context)
    {
        context.Report("你好，来自插件：" + context.Param);
    }
}
```

---

## 13. 常见问题

| 现象 | 原因 | 处理 |
| --- | --- | --- |
| `CS0246 找不到类型 IPlugin` | 缺少 `using CapsLockLite;` | 加上，或写全名 `CapsLockLite.IPlugin` |
| `CS0016 未能写入输出文件` | 编译临时目录不可写 | 软件已把编译临时目录指向 `plugins\.build`；若仍失败，检查该目录权限 |
| `CS0117 枚举中不存在…` | 用了不存在的参数类型 | 对照第 4.4 节的取值 |
| `CS0738 未实现接口成员` | 少写/写错成员 | 对照第 4 节逐个补齐，注意属性是**只读** `get` |
| 插件页显示「失败」 | 编译或校验未通过 | 双击该行看完整原因 |
| 快捷键显示「插件动作未加载」 | 插件被删/编译失败 | 恢复插件并重载；参数仍在 |
| 触发后无反应、无提示 | 动作未保存或绑定冲突 | 检查快捷键是否启用、是否与其它项重复 |
| 中文乱码 | 文件编码不是 UTF-8 | 另存为 UTF-8（建议带 BOM） |

---

## 14. 提交前自查清单

- [ ] 文件名以 `.cs` 结尾，UTF-8 编码
- [ ] 只有一个 `public` 的 `IPlugin` 实现，且有公共无参构造函数
- [ ] 插件 `Id` 符合小写点分规则，且全机唯一
- [ ] 每个动作 `Id` 小写、插件内唯一，`Name` 非空
- [ ] `CreateActions` 返回非空数组
- [ ] 只用 C# 5 语法（无插值字符串、无 `?.`、无 `nameof`）
- [ ] `Execute` 不弹模态对话框，耗时操作已放到后台线程
- [ ] 出错用 `context.Error` 或抛异常，不吞掉错误
- [ ] 导入后「插件」页显示「已加载」，并能绑定、能触发
- [ ] 插件本体的配色没有默认绑定宿主主题；只有设置页（或用户明确选择跟随主题时）使用宿主语义色（见 4.8）
- [ ] （按需）需要长期运行、重启后恢复的开关型插件已保存并恢复开关状态；一次性 / 临时弹出式插件不会在启动时自动打开（见 4.9）
