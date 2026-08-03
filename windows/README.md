# MonitorOff for Windows

A C# / WinForms rewrite of the macOS app. Same features, same layout, same defaults —
but none of the code carries over, because macOS does this through private CoreGraphics
calls and Windows has first-class APIs for all of it.

## Build

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). From PowerShell
in this folder:

```powershell
.\installer\build-msi.ps1
```

Produces `installer\MonitorOff.msi`. It installs per-machine into Program Files (so it
prompts for admin once), adds a Start menu entry, and offers to launch the app on the
final page. `msiexec /i MonitorOff.msi /qn` installs it silently.

For a portable build with no installer:

```powershell
.\build.ps1              # dist\MonitorOff.exe — self-contained, ~60 MB, no prerequisites
.\build.ps1 -Framework   # ~1 MB, needs the .NET 8 Desktop Runtime on the target machine
```

Both scripts take `-Runtime win-arm64` for ARM machines.

The first MSI build installs the WiX toolset and its UI/Util extensions automatically.
The extension versions are pinned to match WiX 5 — `wix extension add` without a version
pulls v7, which WiX 5 cannot load.

## How it works

| Feature | Mechanism |
|---|---|
| Enumerate displays | `EnumDisplayDevices`, including detached ones |
| Monitor names | CCD API (`QueryDisplayConfig` + `DisplayConfigGetDeviceInfo`) — real names like "DELL U2720Q" |
| Disconnect | `ChangeDisplaySettingsEx` with a zeroed mode, `CDS_UPDATEREGISTRY \| CDS_NORESET`, then a commit |
| Reconnect | replays the mode saved on the way out; falls back to the registry mode, then the monitor's largest mode |
| Rescue hatch | `SetDisplayConfig(SDC_TOPOLOGY_EXTEND \| SDC_APPLY)` after two failed retries |
| Built-in panel brightness | WMI `WmiMonitorBrightnessMethods` |
| External brightness | DDC/CI via `dxva2.dll` — real backlight control |
| Dimming fallback | `SetDeviceGammaRamp` when DDC/CI is unsupported |
| Global shortcuts | `RegisterHotKey` on a hidden message window |
| Sleep displays | `WM_SYSCOMMAND` / `SC_MONITORPOWER` broadcast |
| Start with Windows | per-user `HKCU\...\CurrentVersion\Run` entry |
| Taskbar presence | the control panel is a normal `ShowInTaskbar` window, opened at launch |

Settings live in `%APPDATA%\MonitorOff\settings.json` — dim levels, saved display modes,
and custom shortcuts.

## Differences from the Mac build

- **Disconnects survive a reboot.** macOS scopes them to the login session; Windows writes
  them to the display database. If a monitor is detached and the app isn't running, get it
  back with Win+P or Settings → System → Display.
- **External monitors dim for real.** DDC/CI drives the actual backlight, so dimming works
  the way the built-in panel does. Monitors that don't answer DDC/CI fall back to gamma.
- **Gamma dimming is clamped by default.** Windows limits how far a gamma ramp may deviate
  from linear, so the fallback path can only darken so far. Setting
  `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM\GdiIcmGammaRange` (DWORD) to
  `256` lifts the limit; it needs admin rights and a sign-out, and it only affects the
  gamma fallback, not DDC/CI or the built-in panel.
- **Shortcuts use `Ctrl+Alt+Shift`.** The Win key's combinations are reserved by the shell.
  If another app already owns a combo, the Shortcuts window marks it *(in use)*.

## Layout

```
windows/
  MonitorOff/
    Program.cs              entry point, single-instance guard
    TrayApp.cs              notification area icon and menu
    ControlPanelForm.cs     per-display rows: status, dim slider, connect toggle
    ShortcutsForm.cs        shortcut recorder
    DisplayController.cs    attach/detach, naming, self-healing reconnect
    DimController.cs        WMI / DDC-CI / gamma dimming
    Hotkeys.cs              defaults, formatting, RegisterHotKey plumbing
    Settings.cs             JSON persistence
    Startup.cs              "Start with Windows"
    Native.cs               all P/Invoke
    Resources/MonitorOff.ico
  build.ps1                 portable exe
  installer/
    MonitorOff.wxs          WiX package definition
    build-msi.ps1           publish + build the MSI
```
