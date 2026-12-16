# Isla

A dynamic island for Windows: a small pill at the top of the screen that you pull down (or just hover)
to open a phone-style control centre.

![Isla in the Cat theme: the home screen, the music player, apps & files and the timer](docs/screenshot.png)

## Features

- **The pill**: shows the time, the date and what's playing. By default it's see-through (40% black) so it
  blends into your wallpaper, with three small dots underneath to mark it. Switch back to the solid black pill
  in Settings, and change its length and height under **Pill size**.
- **Hidden pill** (on by default, Settings › "Hide pill when idle"): 1.5 s after the mouse leaves, the pill slides
  up off the screen (at once if you click outside) and a small arrow, or three dots if it opens on hover, marks
  where it is. Pop-ups still drop it down. The mark turns blue for an unread notification and pulses while a
  timer or music runs.
- **Pull down to open**: a small arrow stays at the top of the screen. Drag it down: a drop stretches
  out with the mouse, fills with colour and bursts into the island. Let go early and it springs back. A click
  works too. Prefer it to open as soon as you hover? Choose Settings › "Open the island" › **When I hover**. Pop-up messages always open on hover.
- **Music**: now playing from any app (Spotify, browsers, Media Player, VLC…), with art, seek bar,
  play/pause, previous/next, shuffle and repeat. Album-coloured glow and visualizer bars in the pill.
  **Open** (or click the album art) jumps to the player, even to the exact browser tab playing YouTube.
- **Volume**: master volume and mute, per-app volume, choose which output plays sound (laptop speakers,
  monitor, headphones), and brightness for each screen (laptop panel and DDC/CI monitors).
  Pressing the volume or brightness keys pops up a level bar.
- **Wi-Fi**: networks nearby, strongest signal first, with signal bars. Click one to connect; a password box
  opens for new secured networks.
- **Bluetooth**: devices nearby, strongest signal first. Click a new device to pair it.
- **Timer & stopwatch**: presets or any length, countdown in the pill, alarm when done.
- **Reminders**: quick presets or any typed time and day; pops up with snooze when due.
- **Notifications**: WhatsApp, Viber and Messenger messages in the island (or every app's, with a switch in
  Settings). A new message pops up for a few seconds (3, 5 or 10, until you hover it, or not at all so only
  the badge and dots show it: your choice in Settings), then waits in the list with an unread badge on the pill until you dismiss it (installed version only).
- **Notes**: sticky notes typed straight into the island.
  - **Checklists** (Ctrl+L): tick a ☐ and the line is crossed out and moves below the ones still to do
  - **Search** across all notes, **pin** important notes to the top, and set a **reminder** from a note
  - **Bold** (Ctrl+B), italic (Ctrl+I), underline (Ctrl+U), strikethrough (Ctrl+T), bullets (Ctrl+Shift+L),
    text colours and a highlighter (Ctrl+H), under ⋯
  - Deleted by mistake? **Undo**, or restore it from **Recently deleted** for 30 days
  - **Back up** and restore your notes, or export them as text
  - **Lock** a selection: clicks then copy that text instead of clearing it, ready to paste
  - Import your notes from the Windows **Sticky Notes** app in one click (the classic app or the new one in OneNote)
  - Drag the page's corner to make it bigger (the notes stretch with it), or resize a single note;
    **Reset size** puts everything back
  - **Reorder** by dragging a note by its grip: it follows the cursor and the others slide out of the way,
    like a sortable grid on a website (or use ⋯ › Move to first / last)
- **Apps & files**: your everyday apps, files and folders, one click away (drag anything onto the island to add it).
  - **Recent** tab (where the page opens): the apps and files you opened lately, newest first, with everything
    you've pinned below. Recent apps come from Windows' own launch history (only apps in the Start menu, so
    installers and one-off programs stay out); press ☆ on anything to pin it
  - **Files** tab: pin your important files to the top, with your recent files below to pin from (☆);
    right-click for Show in folder, Copy path and reordering
  - The home tile shows your recently opened apps and files too, or your pinned ones: Settings ›
    "Apps & files tile shows"
- **Themes** (Settings › Theme): **Default** (black and blue) or **Cat**: plum and pink, a cat face in the pill,
  a cat-head logo, paw-print sliders and rounder tiles. It switches straight away.
- **Toggles**: Wi-Fi, Bluetooth, dark mode, mute.
- Drag it anywhere along the top of any screen; it remembers where. Close on mouse leave or on click outside.
- Tiles hide themselves on PCs without the hardware (no Wi-Fi, no Bluetooth, no dimmable screen).

## Download

Get the latest from [Releases](https://github.com/stphnm34/Isla/releases):

- **Isla-…-Setup.zip** (recommended): unzip, double-click **Install Isla.cmd**, approve the one-time admin
  prompt (it trusts Isla's self-signed certificate), and allow notification access when Windows asks.
  Uninstall from Settings › Apps.
- **Isla-…-Portable.zip**: unzip and run `Isla.exe`. No install; everything except notifications.

Both need the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64); the installer
checks and opens the download page if it's missing.

Windows 11 only shows nearby Wi-Fi networks to apps with location access: allow it for Isla if the Wi-Fi
list stays empty (Settings › Privacy & security › Location).

## Requirements

- Windows 10 (19041) or Windows 11, x64
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (the SDK to build)

## Build & run

```powershell
dotnet run                       # run unpackaged (everything except notifications)
```

## Install (packaged, with notifications)

```powershell
.\build-package.ps1     # builds out\Isla.msix, signed with a local self-signed certificate
.\install-package.ps1   # first time: one admin prompt to trust the certificate
```

The first build downloads the packaging tools from NuGet and creates the certificate `CN=IslaDev`
in your user certificate store. On first start, allow Isla to access notifications when Windows asks.

## Debugging

- Errors are logged to `%AppData%\Isla\error.log`.
- Debug builds: `Isla.exe --snapshot <folder>` renders every page to PNG and exits;
  `Isla.exe --readme docs\screenshot.png` regenerates the README screenshot with sample content, in the Cat theme.
