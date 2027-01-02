# CapsLock Lite

[简体中文](README.md) · [English](README.en.md)

[![Release](https://img.shields.io/github/v/release/jiekemt/CapsLockLite?color=4c8bf5)](https://github.com/jiekemt/CapsLockLite/releases)
[![License](https://img.shields.io/github/license/jiekemt/CapsLockLite)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078d4)](#)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8-512bd4)](#requirements-and-build)

CapsLock Lite is an open-source Caps Lock enhancement tool for Windows 10/11, written in C# with Windows Forms on .NET Framework 4.8. Low-level keyboard and mouse hooks provide a Caps Lock prefix layer for custom actions, macros, C# plugins, per-application presets, a theme-aware custom-drawn UI, local JSON configuration, and integrity-checked self-updates with rollback.

Version **1.34.12**. This is an independent implementation, not affiliated with the Capslock+ author, and it contains none of their code or icon assets.

## Technical overview

- **Input and dispatch**: low-level keyboard/mouse hooks implement the Caps layer state machine without registering system-wide hotkeys; shortcuts, presets, macros and plugin actions share one action catalog and executor.
- **Injection**: `SendInput` by default, with an optional Interception driver backend and automatic fallback when it is unavailable.
- **UI**: owner-drawn WinForms controls built on theme tokens, with per-monitor DPI relayout and runtime theme switching.
- **Plugins**: single-file C# sources are compiled and metadata-checked on import, loaded only after SHA-256 trust confirmation, and executed on a dedicated STA thread.
- **Updates**: version checks read `update.json` from the main branch of the GitHub/Gitee repositories (Gitee first, GitHub fallback), build the release download URLs from that version and prefer Gitee for the download; one click verifies the zip and executable version, replaces every file in the distribution package and restarts without confirmation dialogs, with whole-batch rollback on failure.
- **Data**: local JSON configuration with no telemetry; GitHub/Gitee are contacted for update checks/downloads and on-demand driver installation, and the plugin market reads the raw direct URL first, falling back to GitHub Contents API and then jsDelivr CDN.

## Requirements and build

- Windows 10 / 11; the optional driver backend uses the 64-bit `interception.dll`.
- .NET Framework 4.8 (included with Windows 10/11).
- A .NET SDK with Roslyn is required to build. Set `DOTNET_EXE` to select a `dotnet` host; Visual Studio, MSBuild and NuGet are not required.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\dist\CapsLockLite.exe --selftest
```

- Output: `dist\CapsLockLite.exe`; pass `-OutputDir <dir>` to `build.ps1` to choose another directory.
- Sources are compiled with `/langversion:12` against the local .NET Framework 4.8 assemblies.
- Self-tests run headlessly and write `selftest.log` next to the executable (default `dist\selftest.log`); a non-zero exit code indicates failure.
- When `SIGN_CERT_SHA1` is set, `build.ps1` calls `sign.ps1` for Authenticode signing.

### Packaging

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

The default is `-Version v1.34.12`; `version` in the root `update.json` must match it and `summary` must be non-empty. Outputs include the win64 release zip, source zip, IME-tools plugin zip, standalone exe, `SHA256SUMS.txt`, `CapsLockLite-SHA256.txt` and `dist\update.json`. See [PACKAGING.md](PACKAGING.md) for the complete rules.

## Project layout

```text
src/                         C# sources
assets/                      application icons, logos and icon generation script
samples/plugins/             sample plugin (CapsLockLiteImeTools.cs)
third_party/interception/    Interception client library (x64), license and provenance notes
docs/images/                 documentation screenshots
.github/                     CI, issue and PR templates
app.manifest                 DPI / Windows version manifest
build.ps1                    build script
package.ps1                  release packaging script
sign.ps1                     Authenticode signing script
update.json                  update summary manifest for the current version
update.example.json          template for update.json
```

### `src/` modules

| Module | Main files | Responsibility |
| --- | --- | --- |
| Entry and version | `Program.cs`, `AppInfo.cs`, `AssemblyInfo.cs` | Entry point, single instance, DPI, exception handling, CLI helper modes and version constants. |
| Configuration and data | `Models.cs`, `ConfigStore.cs`, `JsonPretty.cs` | Settings, shortcut and macro models; JSON persistence, logging, normalization and writable-directory fallback. |
| Input capture and injection | `HotkeyManager.cs`, `MouseHook.cs`, `MouseKeys.cs`, `ModifierGuard.cs`, `SyntheticLedger.cs`, `InputSink.cs`, `InterceptionSink.cs`, `DriverInstaller.cs`, `Native.cs` | Caps layer state machine, keyboard/mouse hooks, modifier and injection ledgers, system/driver injection backends, driver install and Win32 P/Invoke. |
| Actions and mappings | `ActionCatalog.cs`, `ActionExecutor.cs`, `ActionPickerForm.cs`, `MappingEditorForm.cs`, `MappingClipboard.cs`, `MappingConflicts.cs` | Action catalog, execution queue, shortcut editor and parameters, binding clipboard and conflict detection. |
| Execution helpers | `HoldCadence.cs`, `HoldInterrupt.cs`, `PointerPin.cs` | Hold-repeat cadence, cancellable waits and pointer protection during macro mouse actions. |
| Presets, favorites and history | `ShortcutPresets.cs`, `PresetRenameForm.cs`, `FavoriteKeys.cs`, `FavoriteLinks.cs`, `FavoriteVisual.cs` | Foreground-app preset resolution, favorite rules, cross-list sync and favorite rendering; editing logic lives in `MainFormPresets.cs`, `MainFormFavoriteSync.cs` and `MainFormHistory.cs`. |
| Macros | `Macros.cs`, `HighOrderMacroSession.cs`, `MacroRunner.cs`, `MacroEditorFormNew.cs`, `MacroEditorForm.cs` | `.clmacro` v1/v2 persistence and validation, high-order macro phase state machine, execution scheduling and macro editors; `MacroEditorForm.cs` is the retained legacy standard-macro editor. |
| Main window (partials) | `MainForm.cs`, `MainFormKeyboard.cs`, `MainFormSettings.cs`, `MainFormPlugins.cs`, `MainFormMacros.cs`, `MainFormPresets.cs`, `MainFormAbout.cs`, `MainFormUpdate.cs`, `MainFormFavoriteSync.cs`, `MainFormHistory.cs`, `MainFormPluginMarket.cs` | Main shell, tray, config import/export, plus shortcuts, settings, plugins, macros, presets, about, update and plugin-market page logic. |
| Plugin marketplace | `GitHubHttp.cs`, `PluginMarketService.cs`, `PluginMarketView.cs`, `MarketIcon.cs` | ETag/cached reading of the single self-contained `plugins.json` (schema v2) with embedded manifest, stars, release time and vector icon; no per-plugin GitHub API calls; approved-tag source download with hash verification, install records and update state; secondary market page and row controls. |
| Shared UI and themes | `Theme.cs`, `ThemeCatalog.cs`, `ModernControls.cs`, `ModernInputs.cs`, `ModernDialog.cs`, `ModernList.cs`, `ListItems.cs`, `ListSelection.cs`, `MPopupMenu.cs`, `MScrollPanel.cs`, `ChipToggle.cs`, `Motion.cs`, `BlankClickFocus.cs`, `PathDisplay.cs` | Theme tokens and switching, owner-drawn controls, inputs and dialogs, virtual lists, menus, scroll host and animation scheduler. |
| Keyboard/mouse views | `KeyboardPreview.cs`, `KeyText.cs`, `KeyVisual.cs`, `MousePad.cs`, `MousePoint.cs`, `CardFoldMotion.cs`, `FoldCaptureSurface.cs`, `GhostPlacement.cs` | Key layout and key-text parsing, keycap/mouse-zone painting, drag ghost, fold animation and mouse-click coordinate control. |
| Auxiliary forms and host interface | `AboutControls.cs`, `BrandIcons.cs`, `ConfigDialogs.cs`, `ProgramPickerForm.cs`, `TextReportForm.cs`, `UiHost.cs` | About-page controls and brand icons, config/program-picker/text-report windows and the `IAppHost` adapter. |
| Plugin system | `PluginApi.cs`, `PluginRuntime.cs`, `PluginDispatcher.cs`, `DispatcherThread.cs`, `PluginSettings.cs`, `PluginSettingsSchema.cs`, `PluginSchemaSettingsView.cs`, `PluginSettingControls.cs` | Public plugin contract, scanning/trust/compilation/loading, dedicated STA dispatch, settings storage, declarative settings schema and controls. |
| Self-update | `UpdateService.cs`, `SelfUpdater.cs` | Dual-source release queries, download verification and package file collection; helper manifest, backup replacement and whole-batch rollback. UI flow lives in `MainFormUpdate.cs`. |
| Startup and system integration | `StartupManager.cs`, `ScheduledTaskCom.cs` | Scheduled-task startup rules, COM registration/readback, legacy startup migration and fixed-purpose UAC helper mode. |
| Self-tests | `SelfTest.cs`, `SelfTestHighOrder.cs`, `SelfTestUpdate.cs` | Headless checks for configuration/shortcut matching, high-order macro scheduling, update checks/manifests/replacement rollback and related core logic. |

## Development notes

- Runtime data defaults to `%APPDATA%\CapsLockLite\`; when `%APPDATA%` is not writable it falls back to `%LOCALAPPDATA%\CapsLockLite` and then the current user's temp directory. `settings.json` stores configuration, `error.log` stores logs, and `plugins\` stores imported plugins plus `trusted.txt`.
- CLI: `--selftest` runs the self-tests; `--minimized` starts minimized; `--apply-update=<manifest>` and `--startup-task=<...>` are internal helper modes. DEBUG builds additionally accept `--demo=<name>` developer demo modes, which release builds ignore.
- See [PLUGIN.md](PLUGIN.md) for the plugin contract and authoring rules, and [samples/plugins/CapsLockLiteImeTools.cs](samples/plugins/CapsLockLiteImeTools.cs) for a complete sample. Update the documentation whenever the public plugin contract changes.
- Marketplace registry: [jiekemt/CapsLockLite-Plugins](https://github.com/jiekemt/CapsLockLite-Plugins). `plugins.json` (schema v2) embeds each reviewed plugin's `name`, `repo`, `added_at`, `stars`, full approved `plugin.json` metadata, `published_at` and vector icon. Refreshing the market fetches only this one file; installing fetches only the approved tag's `plugin.cs` and verifies its hash. The official daily workflow syncs stars, while new releases require manual re-review and the `approve-plugin` workflow before they are listed or distributed. Market cache and install records live under `ConfigDirectory\plugin-market\`.
- Self-tests are build smoke checks and never run during normal startup; invoke them separately with `--selftest`.

## Documentation

- [SOURCE.md](SOURCE.md): subsystem implementation notes and maintenance constraints (Chinese).
- [PLUGIN.md](PLUGIN.md): public plugin contract and authoring rules (Chinese).
- [PACKAGING.md](PACKAGING.md): contents and rules for release, source and plugin packages (Chinese).
- [DRIVER-SETUP.md](DRIVER-SETUP.md): installation and troubleshooting for the optional Interception backend (Chinese).
- [CONTRIBUTING.md](CONTRIBUTING.md): development workflow and issue / pull request guidance (Chinese).
- [SECURITY.md](SECURITY.md): security model and vulnerability reporting.
- [CHANGELOG.md](CHANGELOG.md): release history (Chinese).

## Contributing

Issues and pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) and [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) first. Report security issues privately as described in [SECURITY.md](SECURITY.md) rather than opening a public issue.

## Privacy and license

- The application collects no telemetry. It contacts GitHub/Gitee for requested update checks/downloads and on-demand driver installation (the GitHub update manifest falls back to jsDelivr CDN when its raw URL and API are unavailable), uses the raw direct URL for the plugin market first with GitHub Contents API and then jsDelivr CDN as fallbacks, and opens links in the default browser only in response to user actions.
- Licensed under the [MIT License](LICENSE).
- Feature direction references the [Capslock+ documentation](https://capslox.com/capslock-plus/) by 陈俊凯 (Chen Junkai). This project is an independent implementation and contains none of its code or icon assets.
