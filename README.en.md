# CapsLock Lite

[简体中文](README.md) · [English](README.en.md)

[![Release](https://img.shields.io/github/v/release/jiekemt/CapsLockLite?color=4c8bf5)](https://github.com/jiekemt/CapsLockLite/releases)
[![License](https://img.shields.io/github/license/jiekemt/CapsLockLite)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078d4)](#)

A lightweight Caps Lock enhancement tool for Windows, inspired by [Capslock+](https://capslox.com/capslock-plus/). Double-tap **Caps Lock** to toggle caps as usual; hold it and press other keys to move the cursor, select text, delete, copy and paste. Everything is configurable from a graphical UI.

Version **1.32.0**. This is an independent implementation, **not an official Capslock+ release**. It does not include Qbar, WinBind or TabScript.

![CapsLock Lite shortcuts page](docs/images/shortcut-page.jpg)

![CapsLock Lite settings page with the six colour themes](docs/images/theme-settings.jpg)

## Features

- **Caps Lock as a modifier prefix** — double-tap to toggle caps; combinations only fire while Caps Lock is held.
- **Hold-to-repeat** — each shortcut can fire once or repeat at 30 Hz. "Send keys" keeps a real key held down: keydown stays pressed, repeat keydowns are sent, and a single keyup is sent on release.
- **Familiar default keys** — arrows, selection, deletion, line start/end, clipboard and calculator, based on the classic Capslock+ layout.
- **Keyboard as UI** — the shortcuts page renders a full 104-key keyboard. Click a modifier to filter, click a key to filter the list, drag a key to move its bindings, double-click to edit.
- **Custom combinations** — `Caps + key` or `Caps + Ctrl/Alt/Shift/Win + key`. No system-wide hotkeys are registered, so CapsLock Lite does not fight other programs for key combinations.
- **Mouse as a main key** — `Caps + left / right / middle click` and `Caps + wheel up / down` can run any action. Mouse buttons support hold-to-repeat like keys; a wheel notch has no release, so it fires once per notch.
- **Mouse card** — the shortcuts page draws a mouse with five zones next to the list. Zones filter, double-click to edit and open the same right-click menu as keycaps, and shortcuts can be dragged between the board and the mouse in both directions.
- **Favorite shortcuts with synced edits** — light up the modifier chord first so a keyboard key or mouse zone shows its specific action, then hold `Alt` and left-click to pin that chord. The favorite flag is stored on the shortcut record itself, so other chords on the same physical key stay independent. A favorite's trigger (modifiers and main key) is locked, but its action, parameter, note, repeat mode and enabled state can be edited, toggled, deleted or reordered locally; payload edits, toggles and deletes propagate to same-chord favorite copies in other presets; local row reordering does not.
- **Per-program presets** — bind another shortcut table to a process; it switches automatically when that program is in the foreground.
- **Standard and high-order macros** — a standard macro runs a step list once. A high-order macro schedules its own Press, Hold and Release phases from one press: Hold starts after 450 ms and advances in 33 ms rounds, work is serial. Releasing during Hold immediately aborts the running key/button hold and the rest of that Hold round, releases modifiers/pins, then runs Release; a release during Press still waits for that Press round to finish before skipping Hold. While Hold is active, only the trigger primary remains captured: all other keyboard/mouse primaries and the wheel pass through to the foreground app, so other shortcuts cannot fire and disturb the hold. Their releases and any Caps-layer marks or wheel accumulation are cleaned consistently. Both editors share one unified layout. Only high-order names carry a 高阶 badge; a nested standard macro shows 标准宏 after its name. High-order macros cannot nest high-order macros, while standard macros can nest standard macros without cycles. Export includes dependencies and import remaps IDs; v1 macro files remain readable. For macro steps, a positive press-duration for Send keys or Mouse click starts immediately; a keyboard primary repeats its key-down every 33 ms, while a mouse left/right/middle button sends exactly one down at the start and one up after the configured duration (repeated downs would become extra clicks). Shortcut and high-order phase scheduling keep their existing 450 ms/33 ms timing. A macro step's press duration accepts up to 600000 ms. Modifier ownership follows the whole physical press: a modifier held before Caps is restored and receives its final up, while one first swallowed inside Caps stays swallowed through post-Caps auto-repeats and its final up, so the foreground app cannot be left with an unpaired modifier down.
- **Plugins** — add actions with a single C# file. Plugins are only compiled and executed after you explicitly trust their SHA-256; trust is revoked automatically when the file changes. The release package ships `CapsLockLiteImeTools.cs`, an input-method switcher plus a bilingual cursor indicator.
- **Six Tidal Layers themes** — listed and cycled in this order: warm paper *Oat* (the fresh-install default), low-key dark *Graphite*, light *Morning Porcelain*, deep *Tidal Obsidian*, earthy *Terracotta* and dusk-plum *Mulberry*. Pick any of six visual cards in Settings → Appearance (or press `Ctrl+D` to cycle); an explicitly saved theme choice is preserved. Theme-owned accents, layered surfaces, rounded windows and custom-drawn lists, dialogs, menus and plugin settings share one visual system. Per-monitor V2 DPI aware.

Editor and picker dialogs keep the native Windows title bar, whose dark or light appearance follows the active theme, including the macro editors and their nested step/picker dialogs. Theme colours cover the custom-drawn controls, lists and confirmation cards; Esc/Enter, validation and focus behaviour are unchanged. System file and colour pickers and custom pop-up menus retain their existing appearance.

- **Local and private** — JSON config, import/export, no telemetry. Network access is limited to update checks/downloads (frequency can be set to Never) and the optional driver installer, and only talks to GitHub/Gitee.
- **Tray resident** — close the window to keep it running; pause, reload or quit from the tray.
- **Update checks and self-update** — when a newer stable release exists on Gitee or GitHub, a clickable pill in the success-notification style (soft green success surface, thin tinted border, leading status dot) appears to the right of the sidebar version label, vertically centred on the same row. It shortens from "新版 vX.Y.Z · 点击更新" to "vX.Y.Z · 点击更新" or just "点击更新" as space allows; nothing is shown when the app is up to date. The update downloads the win64 zip (Gitee first, GitHub as fallback), verifies it against the same release's `SHA256SUMS.txt`, exits, and lets a temporary helper replace `CapsLockLite.exe` (and `interception.dll` when needed) and restart. Failures roll back automatically. Update settings live in About → Software Update ("帮助与关于 → 软件更新"): check frequency offers Every launch (default), Every 7 days and Never; the "检查更新" button runs a manual check any time and shows the result in the notification bar at the bottom of the window, and an available update adds a primary "更新到 vX.Y.Z" button in the card. Never only disables automatic checks. A read-only install directory falls back to the release page instead of requesting elevation.
- **Redesigned About page** — a hero card (logo, name, version line and intro vertically centred), Software Update, Support the Author, keyboard shortcuts and compatibility notes laid out in theme-aware cards. Wide windows use two bottom-aligned columns; narrow windows switch to a single scrolling column. The Support the Author card links to GitHub, Gitee and the author's Bilibili space with official brand marks, opened in the default browser. When an update is available, the subtitle of the update notice shows the hand-written summary from the release's `update.json` asset (falling back to a neutral sentence if that asset is missing or invalid); the app never synthesises a summary from the Release body. Full notes remain in the confirmation dialog and on the release page.

## Install

1. Download `CapsLockLite-v1.32.0-win64.zip` from [Releases](https://github.com/jiekemt/CapsLockLite/releases/latest).
2. Extract and run `CapsLockLite.exe`. It is a single portable executable; no installer is required.
3. Verify the download against `CapsLockLite-SHA256.txt` in the package if you like.
4. If the original Capslock+ is also running, quit it first so only one program captures Caps Lock.

Windows 10/11 already ships .NET Framework 4.8. There is no code signature: SmartScreen may warn about an unknown publisher, which is common for low-level keyboard hook tools. Build from source if you prefer.

## Updates

- When a newer stable release exists on Gitee or GitHub, a clickable green pill in the success-notification style appears to the right of the version label (shortened to "vX.Y.Z · 点击更新" or just "点击更新" when space is tight; the full version is in the tooltip and confirmation dialog). The About → Software Update card also shows a "发现新版本 vX.Y.Z" status pill, the hand-written summary from the release's `update.json` asset in the notice subtitle, and a primary "更新到 vX.Y.Z" button. Clicking either shows the release notes and asks for confirmation before downloading. No update widget is shown when the app is up to date.
- Downloads prefer Gitee and automatically fall back to GitHub. Each source is verified against its own `SHA256SUMS.txt` for `CapsLockLite-vX.Y.Z-win64.zip`, and the packaged program's file version is checked. A failed download or mismatch is never installed.
- After verification and confirmation the app exits; a temporary helper replaces `CapsLockLite.exe` (and `interception.dll` if the package contains an updated one) and restarts it. Previous files are kept as `CapsLockLite.exe.bak` / `interception.dll.bak`, and a failed replacement restores and restarts the old version. Settings and imported plugins under `%APPDATA%\CapsLockLite` are never touched.
- About → Software Update → "检查更新频率": Every launch (default), Every 7 days or Never. The automatic check runs once in the background about two seconds after launch and logs failures silently. The "检查更新" button in the same card can check manually at any time; the status pill shows checking, up to date or update available, and checking, up-to-date, new-version and failure messages also appear in the notification bar at the bottom of the window. Never disables only automatic checks.
- Update requests are anonymous GETs to GitHub/Gitee release APIs and assets, with no token and no data uploaded. The executable is currently unsigned, so integrity relies on HTTPS and the release SHA-256.
- If the install directory is not writable (for example under `Program Files`), the app does not request elevation: it offers the release page for a manual download and extraction.

## Support the author

- If CapsLock Lite helps you, a Star on [GitHub](https://github.com/jiekemt/CapsLockLite) or [Gitee](https://gitee.com/jiekemt/CapsLockLite) is appreciated, as is a follow on the author's [Bilibili space](https://space.bilibili.com/452346563).
- The same three links are in About → 支持作者; clicking one only opens the corresponding page in your default browser.

## Default shortcuts

All combinations are prefixed with Caps Lock. A short sample:

| Keys | Action |
| --- | --- |
| `E / D / S / F` | Move up / down / left / right |
| `I / K / J / L` | Select up / down / left / right |
| `P / ;` | Line start / end |
| `W / R` | Delete word backward / forward |
| `X / C / V` | Cut / copy / paste |
| `F1` | Open CapsLock Lite |
| `F2` | Windows Calculator |
| `F9 / F10 / F11` | Mute / volume down / up |

The full list, including selection, deletion, window and media actions, is documented in the [Chinese README](README.md#默认键位).

## Custom shortcuts

Open the **Shortcuts** page and click **Add**. Pick the modifier chips (`Caps Lock`, `Ctrl`, `Alt`, `Shift`, `Win`), click the **main key** box and press the key you want. `Caps Lock` must stay checked: the app only supports the Caps layer and never registers a system-wide hotkey.

The main key can also be a mouse button — **left, right, middle** — or the **wheel (up / down)**. Click the box once to start recording, then press the key or the mouse button; the recording swallows that single input so it cannot click anything else in the dialog. Recording ends after one capture, so the dialog buttons work normally again; click the box again to re-record. Mouse buttons support hold-to-repeat. A wheel notch has no release event, so wheel shortcuts are always single-shot and the trigger mode is locked to **press to fire**.

Shortcuts can be dragged between the keyboard and the mouse card: with a chord selected, drag a cap onto a mouse zone or a zone onto a cap; the target highlights and releasing moves every shortcut on that chord. Conflicting targets ask before overwriting.

### Favorites

Hold **Alt** to see hollow amber stars only where the selected modifiers mark an actual action. Keep Alt held and left-click that keyboard key or mouse zone to pin or unpin the marked chord. The neutral keyboard overview represents no particular combination, so it shows no stars, hints or sparkle cursor and cannot pin anything. Modifier-only caps and actionless chords are not eligible; a disabled shortcut or a temporarily unloaded plugin action still counts as an action. Pin/unpin feedback includes a short burst unless reduced motion is enabled.

A favorite belongs to one shortcut record — its main key, exact modifier chord, action and parameters — not to the physical key. `Caps + A` can be pinned while `Caps + Alt + A` on the same A key remains ordinary; mouse left `Caps` and `Caps + Alt` are independent too. The star appears at the marked key or mouse zone, and a small gold star marks the exact row in the shortcut list.

A favorite's **trigger is immutable**: modifiers and main key are read-only in the editor and a service-level guard rejects forged trigger changes. Its **payload** — action, parameter, note, repeat mode (`TriggerMode`) and enabled state — may be edited and is copied to every favorite of the same canonical chord in other lists. The group is recomputed at the start of each transaction from the chord plus `Favorite=true` across the global list and all presets, including unbound ones; it is not a persisted id. Non-favorites, other chords on the same key and duplicates in the same list are not propagation targets. Each target keeps its own Id, star, list position and original trigger. The source row remains editable through the normal editor for all of these fields.

Enabling may be done per row, by its switch or as a batch, and propagates to other-list group members. Disabling is always allowed; enabling is checked against every enabled same-chord record in each affected list (including ordinary shortcuts) and refuses the entire transaction on any conflict without writing the file, a history entry or clearing redo. Disabled duplicates may coexist. Deleting a favorite removes its selected local rows and all favorite copies of that chord in other presets after an explicit confirmation naming the target presets and count; non-favorite copies stay. Row drag reordering is allowed for favorites and changes only the current list. Cut, cross-key drag, paste overwrite, adding/rebinding over a favorite chord, reset-defaults with favorites present, and deleting a whole preset containing favorites remain blocked. Every propagated edit, toggle or delete is one atomic Undo/Redo step restoring every touched list.

**Copy** remains available and copies never inherit the favorite flag or Id: key and row paste create ordinary, newly identified records without overwriting favorites. Pin and unpin still operate only on the exact marked chord. If duplicate records exist in one list, Alt-click marks that exact group together; duplicates in other lists are independent propagation targets as described above.

**Favourite theme palette (V1).** Dark resting is low-saturation brushed brass: outline `#C2A36E`, star body `#D2B274`, about 8.6% warm wash, a slightly smaller resting star and a much quieter halo. Only the Alt-held engaged state rises to brighter champagne (`#F0D18E` line, `#E7C883` star, about 22% wash). Light resting uses luminous honey (`#DDA033` line, `#FFBE3D` star, `#FFF0B0` facet); the wash is now peach-apricot `#FFAD5C` at about 24%, which reads as creamy apricot over the pale-blue cap instead of yellow-brown mud, and the rim shadow is a lighter warm amber. Alt engaged brightens further to `#F2A318` / `#FFCA4A`. The wash and soft halo are painted **beneath** the label and count badge; only the crisp line, star and engaged ring go on top, so text stays crisp. Dashed hints/hollow stars use the quiet warm-gold hint colour, and list-row stars follow the new resting star body.

### Interface palette — Tidal Layers (V1)

The approved redesign gives surfaces, typography and interaction separate jobs. Depth comes from a calibrated ladder of surfaces, reading order from a cool/warm ink scale, and attention from one theme-owned accent instead of an arbitrary system wallpaper colour.

| Role | Dark · Tidal Obsidian | Light · Morning Porcelain |
| --- | --- | --- |
| Sidebar (vertical wash) | `#071219` → `#0A1720` | `#D7E7EC` → `#DFECEF` |
| Main canvas | `#0C1821` | `#EAF2F4` |
| Raised card surface | `#132532` | `#FFFFFF` |
| Secondary surface, neutral keycap, tag | `#1D3646` | `#E3EFF2` |
| Hover / pressed | `#213E50` / `#294B5E` | `#F2F9F8` / `#DDECEF` |
| Primary / secondary / tertiary ink | `#F2F8F7` / `#A8C1CA` / `#7A98A5` | `#122730` / `#48636E` / `#718B96` |
| Accent: active nav, primary action, switch, focus | sea-glass `#4ED9C4` with ink `#052B29` | deep pine `#087F75` with white |
| Success / warning / danger | `#62D6A2` / `#F2C66C` / `#FF8F9F` | `#0A7C59` / `#985B08` / `#B93848` |

Four studio themes were added after the original pair and ship with their own complete role tables:

| Theme | Sidebar / canvas | Card / secondary | Primary ink / accent | Bound key face and edge |
| --- | --- | --- | --- | --- |
| Graphite · low-key dark | `#141719→#1B1E21` / `#1B1E21` | `#24282C` / `#30363B` | `#ECEFF1` / powder blue `#86B0D2` | `#344F61` / `#6B9BBC` |
| Oat · warm paper light | `#E6DCCB→#EEE5D6` / `#F0EADE` | `#FFFDF8` / `#EBE2D2` | `#2F2A23` / olive `#64724C` | `#D9E3C9` / `#8FA276` |
| Terracotta · earthy light | `#E8D3C3→#F0DED0` / `#F1E4D9` | `#FFFCF7` / `#F0E2D5` | `#33251E` / clay `#B4563C` | `#F2CFBF` / `#CE8066` |
| Mulberry · dusk-plum dark | `#18121D→#201726` / `#1F1825` | `#2B2233` / `#3A2D44` | `#F8F0F5` / dusty rose `#D79BB0` | `#624058` / `#D399B0` |

- **One hierarchy everywhere.** The rail is its own deeper layer with a quiet gradient; the canvas recedes; cards rise. The keyboard is now one full rounded card with its title inside, exactly like the mouse card; caps keep a calm inset on all four sides and folding shrinks the whole card to a compact title bar while rows reveal top-down underneath. The mouse card, shortcut list and settings cards share the same rounded raised surface. Active navigation uses a glass-ink plate, a fine border and a sea-glass rail marker in dark mode (solid deep pine in light mode).
- **Bound keys and approved favourites.** Bound caps use a blue-leaning ink teal on dark and sea-salt mint on light, with separate key-name and action-line colours. Neutral caps return to the secondary raised surface. The already-approved Amber Star favourite treatment — warm brass/honey lines, solid stars, wash and engaged state — is intentionally preserved.
- **Rows, fields and states.** Dense-list rows have no individual resting plate: they share the continuous card surface, so there are no striped row bands. Hover is only a faint transient cue; selection is the state that gets a frame — a glass wash (`#173B3E` dark / `#DFF2EE` light), a crisp outline and the rail marker. Every full-bleed list (shortcuts, macros, plugins, action and macro pickers, macro steps, program picker and config-directory browser) uses the same rounded card with a concentric rounded child clip. Native tags are neutral and macro/plugin tags use the glass wash. Text, search, number and text-area fields use a white porcelain well on light and an ink well `#0B1822` on dark. Switches keep a bright porcelain thumb in both themes.
- **Every layer, not just the first screen.** Segmented controls, modifier chips, popup menus, the inline status bar, confirmation/warning/danger dialogs, shortcut editor, action picker, macro and step editors, text/report viewers and configuration forms all consume the same roles. Semantic colours appear only as solid icons/text or their dedicated soft washes; legacy special-case greens and transparent warning tints were removed.
- **Studio geometry and rhythm.** Logical radii: cards `18`, buttons/inputs `10`, navigation `12`, selected rows `11`, chips `7`. Every regular keycap shares an `8px` corner radius, with a little more spacing; drag ghosts, drop rings and favourite stars use the same geometry. Stars sit on the rounded corner arc centre; action-count bubbles are tucked inside the curve and slightly smaller so they never collide with the label. The segmented track uses `RadiusControl`, with its inset pill and hover wash sharing one centre (`outer radius − 1.5px`).
- **Reference proportions.** Display type is 23pt, body 10pt, captions 9pt and the wordmark 13.5pt; controls are 36px tall and pages use 40px side padding. The rail scales with the window like the boards (`244 / 1680 ≈ 14.5%`, clamped to 220–320 logical px) and its mark, wordmark, navigation pills and bottom switch reflow together.
- **Named themes, not a dark-mode switch.** Six self-painted preview cards in Settings → Appearance replace the old toggle; `Ctrl+D` cycles them. `ThemeId` is authoritative (`obsidian`, `porcelain`, `graphite`, `oat`, `terracotta`, `mulberry`); fresh installs and legacy light files without `ThemeId` default to warm-paper `oat`, a legacy dark flag still migrates to `obsidian`, and the bool remains a derived compatibility mirror. Config version and app version do not change. Favourites keep the exact approved V1 colours: dark-luminance themes use brass, light-luminance themes use honey.

Favorites are saved with each mapping in JSON, independently for global and every program preset. A new preset copies only the starred (favorite) mappings from the global list, and each copied mapping keeps its favorite flag; unstarred global mappings are not copied. Subsequent ordinary edits stay local while favorite payload/enabled/delete transactions synchronize by the recomputed group rule. A preset containing any favorite still cannot be deleted wholesale until those pins are removed. Export/import preserves each record’s flag and the import confirmation totals them; invalid flags on actionless rows, unknown keys or modifier keys are cleared when normalising old or hand-edited configs.

## Optional driver backend

Shortcuts are sent with `SendInput`, which desktop programs accept. Games that read raw devices (Raw Input / DirectInput) never see injected events, so a shortcut can do nothing there. CapsLock Lite can send through the [Interception](https://github.com/oblitum/Interception) keyboard/mouse filter driver instead:

1. Go to Settings → Behavior → **Injection driver** and click **Install driver…**: CapsLock Lite downloads the pinned release from GitHub, verifies its SHA-256 and runs the installer elevated (UAC prompt), then reboot. The release ships no driver installer files; the downloaded package only lives in the system temp folder and is deleted right after the install. Once the driver is installed the button turns into **Uninstall driver…**: it downloads and verifies the same package and runs `/uninstall` elevated, then switches injection back to **Auto**.
2. The release package already ships the 64-bit `interception.dll` next to `CapsLockLite.exe`; when building from source, copy it from `third_party/interception/x64/`.
3. After the reboot pick **Driver (Interception)** under **Injection**, or keep **Auto** to use the driver whenever it is detected.

The full guide — download, install, enable, verify and troubleshooting, plus how to uninstall — is in [DRIVER-SETUP.md](DRIVER-SETUP.md) (Chinese).

Capture is unchanged: the Caps layer still runs on the low-level hook, only the outgoing strokes take a different path. If the driver or the DLL is missing the app falls back to `SendInput`, says why in the status bar and keeps working. A driver is a kernel component: it needs installing, core isolation may refuse it, and it changes how security software and anti-cheat see the app. Leave the default if you do not need it.

## Build from source

Requirements: Windows 10/11 and .NET Framework 4.8. No Visual Studio or NuGet needed — the build script uses the system `csc.exe`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\dist\CapsLockLite.exe --selftest
```

Output: `dist\CapsLockLite.exe`; self-test results go to `dist\selftest.log`.

Packaging:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

See [SOURCE.md](SOURCE.md) for the architecture and [CONTRIBUTING.md](CONTRIBUTING.md) before sending a pull request.

## Plugins

A plugin is a single C# file that adds one or more actions. Open the **Plugins** page and drop a `.cs` or `.zip` file into it, or right-click the list/empty area and choose **导入插件…**. CapsLock Lite compiles it and shows its SHA-256; nothing runs until you confirm trust. Modified files lose trust automatically. Right-click a listed plugin for trust, settings and unload; double-click opens its settings page. Inside that page, Backspace acts like **← 返回**; text fields, number boxes, editable combo boxes and key-capture fields keep it for editing or capturing. Plugins that provide a settings page carry a small **设置** capability chip after their name, styled like the extension chips in the shortcut list. The toolbar keeps only Reload and Open folder.

The plugin contract and samples are documented in [PLUGIN.md](PLUGIN.md) (Chinese). Example plugins live in [`samples/plugins/`](samples/plugins/); the bundled `CapsLockLiteImeTools.cs` is the complete example, covering schema v2 settings, a host-drawn preview, its own INI, independent plugin-body colours, animation design and DWM-vsync rendering notes (PLUGIN.md §11).

Settings pages use the same visual system as the host. New plugins implement `IPluginWithSettingsSchema` and return data only — groups and fields (toggle, text, multiline text, integer number, choice) with labels, descriptions, defaults and options. Schema v2 adds host-drawn bounded sliders, preset/custom colour fields, segmented choice editors, footer actions, a double-buffered preview viewport for plugins implementing `IPluginSettingsPreview`, theme-change notifications through `IPluginThemeAware`, and a live `IPluginSettingsSchemaController` for plugins that keep their own INI. `UseHostStorage=false` skips the generic per-plugin store; the controller validates and applies to live runtime state, returns the canonical value or throws so the host restores the previous control. Successful actions rebuild the schema so dynamic labels and options refresh. CapsLockLite validates the schema and draws every card, input, slider, swatch, preview chrome and action button for all six themes and DPI. Legacy `IPluginWithSettings` custom views remain for older plugins and must draw from `IPluginThemedSettingsContext.Palette` / `PluginHostInfo.Theme`. See PLUGIN.md §4.5 for the normative rules and v2 extension.

> Plugins run in-process with the full privileges of your user account. There is no sandbox. Only trust code you have read and whose origin you trust.

## Configuration

`%APPDATA%\CapsLockLite\settings.json` — falls back to `%LOCALAPPDATA%` or the user temp directory when `%APPDATA%` is not writable. Logs are written to `error.log` in the same directory.

## Known limitations

- No Qbar / WinBind / TabScript / online translation API.
- Some games, anti-cheat, remote desktop and security software may block low-level keyboard or mouse hooks; mouse triggers stop working if the mouse hook is refused.
- Games that read raw device input need the optional driver backend (see above); without it their injected-shortcut events are ignored.
- The driver backend uses a third-party component: the release package bundles Interception's 64-bit user-mode client library (`interception.dll`, LGPL 3.0, unmodified) with its license text. The kernel driver and its installer are not bundled.
- Programs running as administrator usually do not receive simulated input from a non-elevated process; run CapsLock Lite as administrator if needed.
- `F3` sends `Ctrl+C` before opening Bing Translator — avoid it in terminals.
- The binary is unsigned; see [SECURITY.md](SECURITY.md) for the threat model.

## Contributing

Issues and pull requests are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) and [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md). Report security issues privately as described in [SECURITY.md](SECURITY.md).

## Credits and license

- Default layout and feature scope reference the [Capslock+ documentation](https://capslox.com/capslock-plus/) by 陈俊凯.
- This project is an independent implementation and is not affiliated with the Capslock+ author; it contains none of their code or icon assets.
- Licensed under the [MIT License](LICENSE).
