# Isla

A dynamic island for Windows: a small pill at the top of the screen that opens, on hover, into a
phone-style control centre.

## Features

- **Music**: now playing from any app (Spotify, browsers, Media Player, VLC…), with art, seek bar,
  play/pause, previous/next, shuffle and repeat. Album-coloured glow and visualizer bars in the pill.
- **Volume**: master volume and mute, per-app volume, choose which output plays sound (laptop speakers,
  monitor, headphones), and brightness for each screen (laptop panel and DDC/CI monitors).
  Pressing the volume or brightness keys pops up a level bar.
- **Timer & stopwatch**: presets or any length, countdown in the pill, alarm when done.
- **Reminders**: quick presets or any typed time and day; pops up with snooze when due.
- **Notifications**: notifications from other apps (Discord, WhatsApp…) shown in the island
  (installed version only).
- **Notes**: sticky notes typed straight into the island.
- **Apps**: your everyday apps, files and folders, one click away (drag anything onto the island to add it).
- **Toggles**: Wi-Fi, Bluetooth, dark mode, mute.
- Drag it anywhere along the top of any screen; it remembers where. Close on mouse leave or on click outside.
- Tiles hide themselves on PCs without the hardware (no Wi-Fi, no Bluetooth, no dimmable screen).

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
- Debug builds: `Isla.exe --snapshot <folder>` renders every page to PNG and exits.
