# MonitorOff

<img src="icon/icon-1024.png" width="112" align="right" alt="MonitorOff icon">

Soft-disconnect monitors with a keyboard shortcut — the same "Disconnect" behavior as
BetterDisplay — plus per-display dimming, all in a control panel GUI.

Two native builds share the design but not a line of code, because the underlying
mechanisms are completely different on each platform:

| | macOS | Windows |
|---|---|---|
| Source | [`main.swift`](main.swift) — Swift + AppKit | [`windows/`](windows/) — C# + WinForms |
| Requires | Apple Silicon, macOS 13+ | Windows 10 1809+, x64 or arm64 |
| Installs from | `.dmg` | `.msi`, or a portable `.exe` |
| Disconnect | private `CGSConfigureDisplayEnabled` | `ChangeDisplaySettingsEx` |
| Built-in panel brightness | private `DisplayServices` | WMI |
| External monitor dimming | gamma (software) | DDC/CI hardware, gamma fallback |

---

## macOS

Requires Xcode Command Line Tools: `xcode-select --install`

```sh
./install.sh
```

That builds the app, copies it into `/Applications` and launches it — after which
MonitorOff shows up in Launchpad, Spotlight and the Dock like any other app.
`./build.sh` builds without installing.

To hand it to someone else, build a disk image:

```sh
./make-dmg.sh
```

`MonitorOff-1.0.dmg` opens to the app beside an `Applications` drop target.

Launch at startup by adding MonitorOff under **System Settings → General → Login Items**.

## Windows

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build.
In PowerShell, from the `windows` folder:

```powershell
.\installer\build-msi.ps1
```

That produces `installer\MonitorOff.msi` — a double-click installer that puts MonitorOff
in Program Files with a Start menu entry and offers to launch it when it finishes. For a
portable single-file executable instead, with no installer and no prerequisites on the
target machine:

```powershell
.\build.ps1
```

The app lives in the notification area. Tick **Start with Windows** in the control panel
to launch it at sign-in. See [`windows/README.md`](windows/README.md) for the details
that differ from the Mac build.

---

## Control panel

MonitorOff is a normal windowed app *and* a menu bar / notification area item. It opens
its control panel on launch, and clicking its Dock or taskbar icon brings the panel back
after you close it. Closing the window leaves the app running in the menu bar.

One row per display:

- Name + connection status
- **Dim slider** — real hardware brightness where the display supports it, software
  (gamma) dimming everywhere else; persists, and reapplies automatically after display
  changes
- **Disconnect / Reconnect** button

Below the displays: a **Dim all** slider that moves every connected screen at once, then
**Reconnect All**, **Sleep Displays** (all screens sleep, wake on any key), **Reset
Dimming** and **Shortcuts…**

Options along the bottom:

- **Launch at login** — registers the app with macOS's login-item service, so you no
  longer have to add it by hand. On Windows the equivalent is **Start with Windows**.
- **Show in Dock** — turn it off to go back to a menu-bar-only app. The menu bar item and
  the shortcuts work either way.

## Shortcuts

Defaults (all customizable). Windows uses `Ctrl+Alt+Shift` where macOS uses `⌃⌥⌘`:

| macOS | Windows | Action |
|---|---|---|
| ⌃⌥⌘1 – ⌃⌥⌘6 | Ctrl+Alt+Shift+1 – 6 | Toggle (disconnect/reconnect) display 1–6, in menu order |
| ⌃⌥⌘0 | Ctrl+Alt+Shift+0 | Reconnect all displays |
| ⌃⌥⌘- / ⌃⌥⌘= | Ctrl+Alt+Shift+- / = | Dim all displays down / up |

**Custom shortcuts:** Control Panel → **Shortcuts…** (or the menu's Set Shortcuts…) →
click a shortcut, press your new combo. Esc cancels, Delete removes one. Persists across
restarts.

## Website and releases

[`site/index.html`](site/index.html) is the download page — a single self-contained file
with the icon inlined, so it has no build step and no dependencies. It deploys to GitHub
Pages automatically whenever `site/` changes on `main`; enable it once under
**Settings → Pages → Source → GitHub Actions**.

Cutting a release builds both installers and attaches them to the tag:

```sh
git tag v1.0.0 && git push origin v1.0.0
```

[`release.yml`](.github/workflows/release.yml) builds the DMG on a macOS runner and the
MSI plus portable exe on a Windows runner, then publishes all three. The asset names are
fixed — `MonitorOff-macOS.dmg`, `MonitorOff-Windows.msi`,
`MonitorOff-Windows-portable.exe` — because the download page links to
`/releases/latest/download/<name>`, which must stay stable across releases.

The page's links point at `github.com/mprince8/MonitorOff`. If that isn't the repo, edit
the four `href`s in the hero and footer of `site/index.html`.

## App icon

The icon is drawn in code by [`icon/MonitorOffIcon.swift`](icon/MonitorOffIcon.swift) and
exported at every size both platforms need: `Resources/AppIcon.icns` for the Mac bundle
and `windows/MonitorOff/Resources/MonitorOff.ico` for the executable, the tray and the
installer. The generated files are checked in — regenerate them only after changing the
artwork:

```sh
./icon/make-icons.sh
```

Requires macOS, since it uses CoreGraphics and `iconutil`.

## Safety

- **Failsafe:** the app refuses to disconnect your last active display (it beeps instead).
- **Self-healing reconnect:** verified after ~1 s, retried twice, then falls back to
  restoring macOS's saved display configuration / rebuilding the Windows extended desktop.
- On macOS, disconnects are session-scoped: logging out or rebooting always brings every
  display back. **On Windows they are not** — a detached monitor stays detached across a
  reboot until you reconnect it, via Reconnect All or Win+P.
- If a display still won't come back: unplug/replug the cable.

## Caveats

- **macOS:** disconnect uses a private API (`CGSConfigureDisplayEnabled`), and built-in
  brightness uses private `DisplayServices` — the same mechanisms BetterDisplay and
  MonitorControl use. Apple could change them in a future macOS release.
- **macOS:** external-monitor dimming is software dimming (gamma), like Lunar's software
  mode — the backlight stays on. The Windows build does do real DDC hardware brightness.
- **macOS:** the app is ad-hoc signed; Gatekeeper may warn on first launch — right-click →
  Open, or allow under System Settings → Privacy & Security.
- **Windows:** the MSI and exe are unsigned, so SmartScreen shows "Windows protected your
  PC" the first time — **More info → Run anyway**.
- Toggle delay (~1–2 s) is the OS reconfiguring displays — BetterDisplay has the same lag.
