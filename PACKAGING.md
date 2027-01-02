# 打包规则

以后生成发布包或源码包时，**不要包含 `preview/` 文件夹及其中任何截图文件**。

## 发布包

包含：

- `CapsLockLite.exe`
- `CapsLockLite-SHA256.txt`（exe 的 SHA-256）
- `interception.dll`（64 位；可选的驱动注入后端用，放在 exe 同目录，见下文「第三方组件」）
- `interception-LICENSE-LGPL-3.0.txt`（上面那个 DLL 的许可文本，必须同包分发）
- `README.md`
- `LICENSE`
- `PLUGIN.md`（插件开发指南，随程序分发）
- `CapsLockLiteImeTools.cs`（示例插件：输入法切换与中英指示器，拖进窗口即可导入）

## 自动更新与 Gitee 镜像

从包含自动更新功能的版本开始，每个正式版需要在 GitHub 与 Gitee 同时发布同一个 tag `vX.Y.Z` 的正式 Release（预发布会被客户端忽略）：

- 资产至少包含 `CapsLockLite-vX.Y.Z-win64.zip`（zip 根目录有 `CapsLockLite.exe` 与 `interception.dll`）、`SHA256SUMS.txt`（其中包含该 win64 zip 的 SHA-256）和 `update.json`（手写的更新概括，见下一节），两边的文件内容、校验值与 `update.json` 必须一致；
- 完整更新说明写在 Release body，作为更新详情保留；客户端点击更新后不再弹出确认框，直接下载、校验、安装并重启。侧栏气泡和关于页提示条只使用 `update.json` 的简短概括；
- 客户端直接读取 GitHub 与 Gitee 仓库主分支根目录的 `update.json`（Gitee 使用 raw 直连；GitHub 依次尝试 raw 直连、Contents API、jsDelivr CDN 镜像），取版本较高者判断是否有更新，再按版本号构造两边 Release 的 `CapsLockLite-vX.Y.Z-win64.zip` 与 `SHA256SUMS.txt` 地址；下载时 Gitee 优先、GitHub 备用，每个源都用同版本 `SHA256SUMS.txt` 校验并核对包内 exe 的文件版本；缺资产、校验失败或版本不一致的源会被跳过；
- 自动更新会递归收集 win64 包解压后的全部文件并计算 SHA-256，写入辅助更新清单后替换安装目录中的同名相对路径文件（包括 README、PLUGIN、LICENSE、示例插件与校验文件等）。目标文件先备份到临时目录，替换失败或新程序启动后立即异常退出时整批回滚；`%APPDATA%\CapsLockLite` 下的配置与已导入插件不受影响，不在新包内的安装目录文件不会被删除；
- 自动更新首次可用需要在客户端带有 `UpdateService` / `SelfUpdater` 的版本发布之后（旧版本没有更新检查代码）。

### update.json（手写更新概括清单）

每次建立正式版都要在仓库根目录编写一份 `update.json`（可复制 `update.example.json` 修改；UTF-8 编码），由 `package.ps1` 校验后复制到 `dist\update.json`，并作为 GitHub 与 Gitee Release 的资产一起上传。该文件同时提交在两个平台仓库的主分支根目录，是客户端检查更新的版本来源。`update.example.json` 是模板；正式发布前需要按目标版本同步更新根目录的 `update.json`。

```json
{
  "version": "1.34.12",
  "summary": "切换输入法改为瞬时 Win+Space，不再为 Windows 切换框保持按键。"
}
```

- `version`：必须与 Release tag 的版本一致（可带 `v` 前缀）；`package.ps1 -Version vX.Y.Z` 会校验不一致并中止。
- `summary`：维护者手写的一句更新概括，建议不超过 40 字；显示在「帮助与关于 → 软件更新」提示条副标题，超出栏位宽度时以省略号截断，鼠标悬停可看完整摘要。完整更新说明仍写在 Release body，供手动查看；客户端点击更新不再显示确认框。
- 两个平台的主分支根目录都必须提交同一份 `update.json`，内容保持一致。客户端优先读取 Gitee 的 `/raw/main/update.json`；GitHub 的 `update.json` 依次尝试 raw 直连、Contents API 与 jsDelivr CDN（`gcore` / `testingcf` 两个镜像域名）。两边版本不一致时取较高者，单个来源无效只记为部分错误。
- `package.ps1` 在缺少 `update.json`、JSON 无效、`version` 不匹配或 `summary` 为空时直接失败；打包输出会包含 `dist\update.json`。
- 客户端行为：`update.json` 缺失、JSON 无效或缺少非空 `summary` 时该来源被跳过；两边都没有有效清单时检查更新失败。摘要只来自 `update.json`，程序绝不会从 Release 正文自动提取摘要。


## 代码签名与校验

`build.ps1` 在设置 `SIGN_CERT_SHA1` 时调用 `sign.ps1` 做 Authenticode 签名（`SIGNTOOL` 可指定 signtool 路径，`SIGN_TIMESTAMP_URL` 可指定时间戳服务器）。没有证书时至少保留 `SHA256SUMS.txt`；用户应核对 exe/zip 的 SHA-256。

## 源码包

包含：

- `src/`
- `assets/`（构建所需图标、Logo、图标脚本）
- `samples/`（示例插件）
- `third_party/interception/`（`x64/interception.dll`、许可文本与来源说明，见下文「第三方组件」）
- `app.manifest`
- `build.ps1`
- `package.ps1`
- `sign.ps1`
- `README.md`
- `README.en.md`
- `SOURCE.md`
- `PLUGIN.md`（插件开发指南）
- `PACKAGING.md`（本文件）
- `CONTRIBUTING.md`
- `CHANGELOG.md`
- `SECURITY.md`
- `CODE_OF_CONDUCT.md`
- `docs/images/`（README 使用的界面截图）
- `LICENSE`
- `.gitignore`

同样不包含 `preview/`。

## 第三方组件（interception.dll）

「设置 → 行为 → 注入方式 → 驱动注入」需要 64 位的 `interception.dll`。它放在仓库的 `third_party/interception/` 下，打包时随发布包发到 exe 旁边、随源码包整个目录带上。

规则：

- **只分发用户态 DLL，不分发内核驱动**：`keyboard.sys` / `mouse.sys` 和 `install-interception.exe` 一律不进包。把驱动打进一个普通应用包会触发杀软，也需要管理员安装，不是本程序的职责。
- 驱动改由程序**按需下载安装**（1.26.3 起）：「设置 → 行为 → 注入驱动 → 安装驱动…」从 GitHub 下载固定版本 `Interception.zip`，用 `DriverInstaller.ReleaseSha256` 校验整包后提权运行安装器，装到系统临时目录并在结束后删除。发布包因此不含任何安装文件；`DriverInstaller.ReleaseUrl` / `ReleaseSha256` 升级时要成对修改，README 与 `DRIVER-SETUP.md` 描述了这条路径。
- 该 DLL 来自 [oblitum/Interception](https://github.com/oblitum/Interception) v1.0.1 的 `library/x64/interception.dll`，**未做任何修改**；SHA-256 记录在 `third_party/interception/README.txt` 里，升级时同步更新该文件。
- 许可：非商业用途 **LGPL 3.0**，商业用途需向上游作者单独授权。因此许可文本必须随包分发（`interception-LICENSE-LGPL-3.0.txt`），源码包里同时保留来源说明。
- 缺这个 DLL 时 `package.ps1` 直接报错退出，不允许打出一个“驱动注入永远回退”的包——这正是 1.26.0 首版发布包出现的问题。
- 32 位版本（`library/x86`）不打包：程序在 64 位系统上以 64 位运行。

## 插件包

文件名：`CapsLockLite-v<版本>-plugin-ime-tools.zip`。包含：

- `CapsLockLiteImeTools.cs`（可直接导入的输入法工具插件源文件）
- `PLUGIN.md`（插件编写规范）
- `README.txt`（导入步骤与功能说明）

解压后把 `CapsLockLiteImeTools.cs` 拖进「插件」页导入即可，不需要编译；也可以直接把整个 zip 拖进软件窗口，软件会自动取出其中的 `.cs` 并导入。也可以把发布包里的 `CapsLockLiteImeTools.cs` 直接拖进「插件」页。

## 使用

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

脚本会先构建，再分别生成 `dist` 下的发布包、源码包和插件包，并在打包后校验三个压缩包内都不存在 `preview/` 路径。

## 版本归档

**旧版本的打包文件不删除。** 打包脚本会把不是当前版本的产物移动到：

```text
dist\archive\vX.Y.Z\
```

同一版本的三类包（发布包、源码包、插件包）和对应的 `SHA256SUMS.txt` 一起归档，按版本号分文件夹存放；`dist` 根目录只保留当前版本的 exe、三个压缩包和校验文件，避免使用者误运行旧构建。每个版本的 exe 都能从归档的发布包中取回，所以不需要单独保留 exe。
