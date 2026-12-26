# Desk Labs

BumpTop brought back to life for today's Windows: the desktop is a room, and icons are things you pick up, throw, stack and pin to the walls.

[BumpTop](https://github.com/bumptop/bumptop) (2009) was bought by Google in 2010 and taken off the market; its source was later opened. Desk Labs is the same idea written from scratch in C#, with Direct3D 11 and BepuPhysics. It contains none of the original's code or artwork, and is not affiliated with Google or with BumpTop's makers.

Page and download: [protagonistlabs.app/desklabs](https://protagonistlabs.app/desklabs/)

## What it does

- **Physics**: drag, throw, or push things along the floor (Shift + drag); they bump into each other. The shadow of what is in the hand lies where it will land. Everything is drawn only while something moves, so a room at rest uses next to no processor time.
- **Walls**: drag a thing to a wall to pin it there. By default the wallpaper is one sheet, lying on the floor and folded up the walls, so each wall shows its part in its own perspective.
- **Wallpapers**: the floor follows Windows (this screen's own picture, also when a slideshow turns) or has a picture or video of its own; so have the walls, or they go on with the floor's, or are plain dark or light. Videos play without sound, and stand still while other windows cover the desktop.
- **Settings** (tray, right button, or Ctrl+,): the wallpapers, the view, how strong the ambient occlusion is, the icons' size, all of them back to normal, their names, starting with Windows.
- **Piles**: draw round things and press P, or stack them by type or date. Double-click a pile to spread it out, turn the wheel over it to leaf through it. The menu fans it out in a row, with a cross at its end that puts it back as it was. A folder can be opened as a pile and closed again.
- **Notes and photo frames**, a close look at a thing (Space), a view from above.
- **Search**: just type, and what matches rises.
- **Right button**: a round menu; *More* opens Explorer's own.
- **Updates**: it looks for a new version at the start and every hour (Settings turns that off), downloads it and installs it when you say so.
- **Undo** (Ctrl+Z) puts things back where they were in the room.

F1 shows the same in the app. The rest of the keys: Ctrl+A all, Ctrl+G / Ctrl+S / Ctrl+R bigger / smaller / usual size, Ctrl+T stack by type, Ctrl+N note, Ctrl+Shift+N folder, Ctrl+W break up a pile, Ctrl+5 / Ctrl+6 from above / at an angle, F2 rename, Del recycle.

## How it sits on the desktop

It is a window on top of the desktop's own, under every other window, and one row of pixels short of the screen: docks and taskbars hide from a window that fills it. **Windows' icons are only covered, never moved or hidden**: when the room closes, for whatever reason, the usual desktop is there. The files are the real ones, though: renaming, deleting (to the recycle bin; Shift+Del for good) and dropping on a folder do just that.

- Only the main screen becomes a room; icons on other screens stay with Windows.
- The first time, things stand where Explorer has them. If "Show desktop icons" is off, they are set out in rows by name.
- The layout is `%APPDATA%\DeskLabs\layout.json`, the settings `settings.json` and crashes `errors.txt` beside it.

## Building

Needs the .NET 10 SDK; the installer also needs Inno Setup 6.

```powershell
dotnet run --project src\DeskLabs -c Release
```

```powershell
packaging\build-release.ps1
```

The second writes `publish\DeskLabs-v<version>-setup.exe`, with .NET inside. `-Sign` signs it with the studio's certificate, and `-Publish -Notes "..."` releases it on GitHub. The version is in `DeskLabs.csproj`. `assets\make-icon.py` draws the icon (Python with numpy and Pillow).

## Trying things without touching the desktop

```powershell
dotnet run --project src\DeskLabs -- --window 1600x900 --folder C:\some\copy --data C:\some\data
```

`--wallpaper file` uses another picture, and `--script file` plays the hand from a text file, taking pictures and writing down where everything is. Its commands are listed in `Program.cs`. **Files in `--folder` are real too**: give it a copy.

## Wallpapers made for the room

**With the app**: sixteen rooms, floor and walls in one picture (`assets\wallpapers`, installed in `Wallpapers`). Settings › Floor › Choose… opens on them; leave the walls "Same as the floor".

**With Display Labs**, in a version of it that is not out yet (Wallpapers › the box button, "New wallpaper for Desk Labs"): it shows the room unfolded, places pictures over it, cuts the floor and the walls to this screen's own measures and hands them over. Desk Labs leaves those measures on its card, `%APPDATA%\ProtagonistLabs\apps\desklabs.json`; the pictures come back as `DeskLabs.exe --floor file --walls file`, which any program can use.

**By hand**:

Templates are in `assets\wallpaper-templates` (drawn by `assets\make-wallpaper-templates.py` from the room's own geometry, for 16:9).

| For | Size | What is where |
|---|---|---|
| Floor | 3840 × 2160 | seen whole, narrower towards the top; the bottom 96 px are under the taskbar |
| Walls | 7680 × 1200, one strip | left wall 0–1989, back wall 1989–5690, right wall 5690–7680; the floor line is the bottom edge; of the back wall the lower 820 px are seen |
| Both in one picture | 3840 × 2160 | floor 634–3206 across and 682–2064 down, back wall above it, side walls beside it |

Videos: the same shapes, H.264 .mp4, 30 frames a second, at most 4096 wide (so 3840 × 600 for the walls), ending as they begin.

## Code

| File | What is in it |
|---|---|
| `Program.cs` | the command line, one instance per data folder, the scripted hand |
| `RoomWindow.cs` | the window on the desktop, frames, tray menu, saving, watching the files |
| `Hand.cs` | mouse, lasso, drag and drop, keys, menu, commands, search, everything drawn over the room |
| `Desk.cs` | what is in the room: items, piles, camera, the opened pile, saving and undo |
| `Physics.cs` | BepuPhysics: bodies, the hand's pull, coming to rest |
| `Renderer.cs`, `Shaders.hlsl` | Direct3D 11 and Direct2D: the room, shadows, labels |
| `DisplayLabs.cs` | the card Display Labs reads, and the wallpapers it hands over |
| `Settings.cs` | the settings and their window |
| `Updater.cs`, `Updates.cs` | finding, checking and running a new version's installer; when, and what is said about it. `tests\DeskLabs.Check` checks the refusals |
| `Video.cs` | live wallpapers: Media Foundation's player into a Direct3D texture |
| `Shell.cs` | Explorer: the desktop's items and places, pictures, wallpaper, file operations, context menu |

## Not there yet

- English only. Screen readers get nothing from the room.
- Never tried by hand: Show desktop (Win+D), Explorer's menu, dragging to and from other programs, the photo frame, deleting.
- Tried only with "Fill" wallpapers: Fit, Stretch, Tile, Centre and Span follow Windows' rules but were not compared with it. Of videos, only H.264 in .mp4 was tried; other kinds play if Windows has the codec. Animated GIFs show their first picture.

## Licences

The components and their licences are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is installed with the app.
