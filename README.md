# GifBoard

*Jak panel emoji Win+., tylko dla Twoich lokalnych GIF-ów — wkleja je animowane do Teams, Signala i innych komunikatorów.*

[![build](https://github.com/hpixsel/GifBoard/actions/workflows/build.yml/badge.svg)](https://github.com/hpixsel/GifBoard/actions/workflows/build.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Windows 11](https://img.shields.io/badge/Windows-11-0078D4)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

It works like the Win+. emoji panel, but for your local GIFs. Press a hotkey, pick a GIF, and it pastes animated into the chat you were typing in.

![GifBoard](docs/screenshot.png)

## Features

- **Hotkey palette at the text caret**: opens right where you are typing (Signal, Teams and other Chromium/Electron apps, classic Win32 apps), or at the mouse cursor when the app doesn't report its caret.
- **Configurable hotkey**: Win+Shift+G by default (falls back to Ctrl+Shift+Alt+G if that is taken). Change it from the tray menu.
- **Search and grid** for every GIF in your folders, subfolders included. `Pictures\GifBoard` by default; add as many folders as you like.
- **Favourites**: right-click a GIF or press Ctrl+D to star it. Starred GIFs always come first.
- **Live preview**: the selected GIF animates.
- **Animated paste**: Enter or a click pastes the GIF itself, not a static frame.
- **Recently used first**: your last 50 picks are at the top.
- **Tray app**: one instance, an optional "start with Windows", and no main window.
- **Native-feeling dark UI**: Windows 11 rounded corners, keyboard-first, high-DPI aware.

## Install

1. Download `GifBoard-<version>-win-x64.zip` from [Releases](https://github.com/hpixsel/GifBoard/releases).
2. Unzip it anywhere and run `GifBoard.exe`.

The exe is self-contained, so you don't need to install .NET. It isn't code-signed, so SmartScreen may warn you the first time: choose *More info → Run anyway*.

## Usage

1. Put GIFs in `%USERPROFILE%\Pictures\GifBoard`, or add your own folders under the tray menu's *Foldery z GIF-ami* (GIF folders).
2. Click into a chat box and press **Win+Shift+G**.
3. Type to filter by file name.

| Key | Action |
|---|---|
| ← → ↑ ↓ | Move the selection |
| Enter / click | Paste the selected GIF |
| Ctrl+D / right-click | Add to or remove from favourites |
| Esc | Close the palette |

The UI is in Polish. The tray menu has:

- *Foldery z GIF-ami* (GIF folders): open or remove each folder, or *Dodaj folder…* (add folder). Removing a folder only stops GifBoard from showing it; the files stay.
- *Zmień skrót klawiszowy…* (change hotkey): press the new combination. Ctrl+Alt with a letter, digit or symbol is rejected because on many layouts it is AltGr and would block typing characters such as ą, ł (Polish) or { and @ (German). Plain Ctrl+letter and Alt+letter are rejected too, since apps use them (Ctrl+V is what GifBoard itself sends to paste).
- *Uruchamiaj z Windows* (start with Windows, a toggle) and *Zakończ* (exit).

The tray tooltip shows which hotkey was registered. Settings live in `%LOCALAPPDATA%\GifBoard\settings.json`.

## Compatibility

| App | Animated paste |
|---|---|
| Signal | ✅ tested |
| Microsoft Teams | ✅ tested |
| Discord, Slack, WhatsApp, other Chromium/Electron apps | Should work, untested |

## How it works

GifBoard puts the GIF on the clipboard as a **file** (`CF_HDROP` plus `Preferred DropEffect = copy`), which is what Explorer does on Ctrl+C. It then gives focus back to the window you came from and sends Ctrl+V. The chat app sees a pasted file and uploads the original `.gif`, so the animation survives.

It deliberately puts **no bitmap** (`CF_DIB`/PNG) on the clipboard. When an image is present, apps tend to prefer it over the file and paste a static first frame. The [M0 spike](spike/README.md) tested clipboard payloads and confirmed that the file drop arrives animated in Signal and Teams.

GifBoard also asks Windows not to keep these entries in clipboard history.

## Limitations

- **Elevated windows:** Windows blocks synthetic input into apps running as administrator (UIPI). The GIF still lands on the clipboard, so press Ctrl+V yourself.
- If the clipboard changes between the pick and the paste, GifBoard skips the paste rather than paste something else, and tells you.
- The palette opens at the mouse instead of the caret in apps that expose the caret only through UI Automation, such as the Windows 11 Notepad and other WinUI apps.
- Windows only (tested on Windows 11).

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build src/GifBoard
dotnet run --project src/GifBoard
dotnet run --project src/GifBoard -- --selftest   # exit code 0 = pass
```

CI builds every push, runs `--selftest`, and publishes a release ZIP for `v*` tags (see [.github/workflows/build.yml](.github/workflows/build.yml)).

## Project layout

```
src/GifBoard/   the app: tray icon, hotkey palette (Popup), clipboard + Ctrl+V (Paster),
                animated preview (GifView), settings.json (Settings), hotkey picker (HotkeyDialog),
                colours and drawing helpers (Theme), Win32 interop (Native)
docs/           screenshot (demo GIFs)
spike/          M0 experiment: which clipboard payload pastes an animated GIF (result: CF_HDROP)
.github/        CI and release workflow
```

## License

[MIT](LICENSE)
