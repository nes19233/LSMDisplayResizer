# LSM Display Resizer

[![Build](https://github.com/nes19233/LSMDisplayResizer/actions/workflows/build.yml/badge.svg)](https://github.com/nes19233/LSMDisplayResizer/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

[Deutsch](README.md) | **English**

A free, open-source Windows tray app that **automatically adjusts a window's size to the target monitor** as soon as the
window is moved to another monitor.

With monitors of different resolution or scaling, a window often looks too big or too small after moving it and has to be
resized by hand every time. LSM Display Resizer does that for you.

## Features

- Runs quietly in the notification area – no window at startup. Interface in **English and German**.
- Detects when a window lands on another monitor: after dragging with the mouse, with **Win + Shift + Arrow**, or when a
  program moves its own window.
- Two modes:
  - **Percentage** (default): size and position are transferred relative to the work area (screen without taskbar).
    By default the window keeps its **aspect ratio**: the width keeps its share of the screen width (60 % on monitor A
    → 60 % on monitor B) and the height follows the window's shape. If the new screen is not tall enough, the
    window gets smaller while keeping its shape; back on the larger one it gets its old size again (as long as you don't
    resize it yourself). Without that option: width as above, height damped (default 67 %; different display scaling is taken
    into account).
  - **Fixed rules**: a target size per program and monitor, in percent or pixels.
- **Docking/undocking:** after Windows has rearranged the windows, the app adjusts each moved window as soon as it stops
  moving (usually after 2–3 seconds), based on its state before the change. The 1024×768 placeholder display Windows
  briefly activates when you unplug with the lid closed is skipped: windows are adjusted on the next real monitor.
- **Layout per monitor setup:** for every combination of connected monitors (recognized by EDID serial number, since Windows often assigns new device IDs when docking) the app remembers
  which monitor each window was on. When you return to a known setup, windows go back to that monitor. Only the monitor is
  remembered: size and position of normal windows are converted from their last non-maximized state, as with any monitor
  change, so a change made on the other monitor is kept. Maximized windows stay maximized and only switch monitor,
  snapped windows go back to their area.
- **Snapped windows** (Windows Snap: Win + Left/Right, dragging to the edge or the snap layouts on the maximize button)
  are always remembered – including their area (e.g. left half, top right quarter) and also while minimized (Windows does
  not report a minimized snapped window as snapped). After a monitor change they go back to that area. When you drag a
  snapped window out, Windows gives it its previous size – even on a completely different monitor; the app converts it to
  the monitor it lands on.
- **Wide monitors** (2:1 and wider, e.g. 3440 × 1440) are treated like two monitors by default, split 50 : 50
  (adjustable, 20–80 %). Windows are converted to one area instead of the full width: 60 % of the laptop width becomes
  60 % of an area, not 60 % of 3440 pixels. The areas use the same IDs as the two halves of the same monitor in
  **picture-by-picture** mode, so every window stays on its half when you switch: free windows keep size and position,
  windows maximized on a half are snapped into the matching area, and a window that fills an area is maximized on its
  half when you switch back. A window wider than an area refers to the whole monitor. If you move the Windows
  **divider** between two windows snapped side by side (e.g. to 60 : 40), the monitor's split follows that divider and is
  remembered per monitor.
- **New wide monitor:** when a monitor of 2:1 or wider is connected for the first time, the app **asks** whether to treat
  it as one screen or as two areas (and the left share). It asks only after the displays have stopped changing for a few
  seconds, so two monitors that Windows reports one after the other come in one question; after a display change the
  windows are arranged only once you have answered (automatically after 2 minutes at the latest). Settings → General lists
  the **last 5 connected monitors** with *Automatic / One screen / Two areas* and the left share (`monitors.json`).
- Optional (off by default): **maximize fills only the area** under the mouse pointer – with the button and by
  double-clicking the title bar. Maximizing again or holding Shift fills the whole monitor. Windows doesn't know the
  areas; the window is briefly maximized fully and then fitted. For Windows such a window is a normal window: when you
  drag it out, the app restores its previous (converted) size.
- **Basic rule on a monitor change:** the window's last state counts. Free windows are converted proportionally and stay
  free; a window maximized on a normal monitor fills an area of a split wide monitor (the one it last used on that
  monitor); a window filling an area is maximized on a normal monitor (e.g. the laptop); after restoring or dragging it
  out, its last free size is converted to the current monitor. Only a size that was neither maximized, snapped nor
  filling the screen counts as free, and a program's main window and its other windows (e.g. Outlook and single mails)
  each keep their own. A window that fills the screen without being maximized or snapped (some programs open like that)
  also fills the new monitor or area. Windows the app snapped itself stay snapped until you move
  or resize them with the mouse – size changes a program makes on its own are never remembered as its free size.
- **Snapping is exact to the pixel**, just like Windows does it: the left area ends where the right one begins; only the
  thin, semi-transparent window borders let the background shine through. If a window is a few pixels off (Chrome, for
  example, tends to grow by 2–5 pixels after being snapped and then sticks out over the middle), the app straightens it
  right away – at the latest when you bring it to the front. The same goes for programs that reopen with their snapped
  size and for windows already open when the app starts. If a program changes itself back every time, the app gives up after three attempts for five minutes;
  if it does not allow the exact size (minimum size), the window stays flush with the outer edge of the screen.
- **A window only counts as free if it is clearly away from the edges.** If it covers at least 85 % of the width and 85 % of
  the height of its screen or area, the app treats it like a maximized one: on a split monitor it is snapped exactly into
  its area, otherwise it is maximized. This includes sizes you set by dragging an edge; only a window you deliberately drag
  beyond its area stays that wide. Conversely, a free window moved to a smaller monitor is shrunk (keeping its shape) until
  it is clearly free there – back on the larger one it gets its old size again. Dialogs without a maximize button are never
  enlarged.
- Windows offers no interface for programs to trigger its own snapping. That would only work by imitating the mouse or
  keyboard, which would take the pointer away from you, only affect the foreground window and could send keystrokes to the
  wrong window while you type – so the app places the windows itself.
- **Reset remembered window layout** (tray menu or Settings → General): forgets everything and remembers the current
  layout of the open windows anew; the previous state is kept as `windows.json.bak`.
- The window memory is saved per program in `%AppData%\LSM Display Resizer\windows.json` (every 5 minutes and on exit)
  and survives restarts of the app or the computer. Entries unused for 90 days are removed, at most 200 programs are
  kept. Log entries older than 30 days are removed daily.
- Remembers each window's **last normal size** – also across maximizing and snapping. Windows that only fill the full
  screen height (snapped) are treated like maximized ones. If the app never saw a window in its normal state (e.g. opened
  maximized or minimized), it asks Windows for the normal size. A restored window that is still larger than the screen
  is fitted with the same shape.
- **Reopened windows:** when a program window is closed and the program later opens it on another monitor with its old
  size (e.g. Outlook after undocking), the window is adjusted as if it had been moved there. If it was **snapped** or
  maximized when closed (also at shutdown), it goes back to the matching place: as last time in a known monitor setup,
  otherwise as after a monitor change – e.g. a window that filled an area of the wide monitor is maximized on the laptop
  alone.
- **Wallpaper across monitors:** one large image is spread seamlessly over all monitors (by physical size via EDID or by
  pixels), recreated automatically when the monitor arrangement changes. Picture-by-picture halves of one monitor are
  detected. The previous wallpaper is backed up and can be restored; if Windows does not accept a new image, the previous
  wallpaper is kept.
- **Monitor separator line** (optional, off by default): a very thin line (1–4 px, color/opacity adjustable) where one
  screen ends – e.g. on a split ultrawide monitor.
- Optional **hotkey** for the active window, **exclusion list**, **start with Windows**, log window.

Never resized: maximized, minimized, snapped (only moved back to their area) and full-screen windows, invisible/cloaked windows, tool and child windows,
windows without a resizable frame, the Windows shell, and programs on the exclusion list.

## Installation

From [Releases](../../releases) (Windows 10 or 11, 64-bit; no .NET installation needed):

| File | Purpose |
|---|---|
| `LSMDisplayResizer-x.y.z-win-x64-en.msi` | **Recommended.** Installer (English) with Start menu entry, autostart, "Apps" entry and updates |
| `LSMDisplayResizer-x.y.z-win-x64-de.msi` | The same installer in German |
| `LSMDisplayResizer-x.y.z-win-x64.exe` | Portable single file, no installation |

**Double-click** the MSI to install for the current user into `%LocalAppData%\Programs\LSM Display Resizer\` –
**no administrator rights required**. Uninstall via Settings → Apps.

**Updates:** once a day the app asks GitHub for a new version and shows a notification. "Update now" downloads the MSI,
verifies it against the SHA-256 checksum from the release, installs it and restarts the app – no administrator rights,
settings are kept. Manually: tray menu → **Check for updates …**, or simply install a newer MSI.

**For all users / IT deployment** (with administrator rights, e.g. via Intune, SCCM or script):

```powershell
msiexec /i LSMDisplayResizer-x.y.z-win-x64-en.msi ALLUSERS=1 /qn               # to C:\Program Files, autostart for all
msiexec /i LSMDisplayResizer-x.y.z-win-x64-en.msi ALLUSERS=1 AUTOSTART=0 /qn   # same without autostart
msiexec /i LSMDisplayResizer-x.y.z-win-x64-en.msi ALLUSERS=1 UPDATECHECK=0 /qn # without update check
msiexec /x LSMDisplayResizer-x.y.z-win-x64-en.msi /qn                          # uninstall
```

The app itself always runs in the user context. With a per-machine installation, "Update now" asks Windows for
administrator rights and installs the new version for all users – without administrator rights it remains a hint. With
central deployment (e.g. Group Policy) provide the new version there too, otherwise the policy tries to reinstall the old
one at startup. With `UPDATECHECK=0` it never contacts GitHub (registry value
`UpdateCheck` = 0 under `HKLM` or `HKCU\Software\LSM Display Resizer`); the setting is then locked in the app.

The files are not signed: SmartScreen may warn on download, and
AppLocker/WDAC policies may block unsigned programs in user folders – installing per machine (`ALLUSERS=1`) into
`C:\Program Files` is allowed by the default AppLocker rules.

## Usage

Right-click the tray icon: **Active / Paused**, **Settings …** (also by double-click or by starting the EXE again),
**Show log …**, **Check for updates …**, **Exit**. In the settings window, **OK** applies and closes, **Cancel** discards, **Apply** applies and keeps
the window open. Language: *General → System → Language* ("Automatic" follows the Windows display language).
Log entries are currently always in German.

Settings and log are stored per user in `%AppData%\LSM Display Resizer\`.

## Known limitations

- Windows of programs running **as administrator** can only be adjusted if the app itself runs as administrator.
- Some programs enforce their own minimum/maximum size.
- During the first ~1.5 seconds after a window opens the app does not intervene (many programs restore their own position).
- The window memory is kept per program (program and window class), not per individual window – several windows of the
  same program share one entry.
- Physical wallpaper layout supports side-by-side monitors; other arrangements are split by pixels.

## Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet test
pwsh tools/Build-Release.ps1 -Version 1.2.3   # EXE + MSIs into artifacts/
```

Releases: push a tag `vX.Y.Z` – the workflow builds the MSIs and the EXE and publishes the release.

## License

Free and open source under the [MIT License](LICENSE). Copyright © 2026 Sebastian Neumeyer
