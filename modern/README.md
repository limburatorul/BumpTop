# BumpTop

The Windows desktop as a room: icons are things you pick up, throw, stack and pin to the walls. A new app in the spirit of [BumpTop](https://github.com/bumptop/bumptop) (2009), written from scratch in C# with Direct3D 11 and BepuPhysics; it contains none of the original's code or artwork.

> "BumpTop" is a working title. The original's Apache-2.0 licence doesn't cover its name, so this needs another one before it is made public.

## What it does

- **Physics**: drag, throw, or push things along the floor (Shift + drag); they bump into each other. Everything is drawn only while something moves, so a room at rest uses next to no processor time.
- **Walls**: drag a thing to a wall to pin it there. The wallpaper lies over floor and walls as one picture, just where the flat desktop has it (it is projected from the camera's own place); plain dark or light walls are in the menu.
- **Piles**: draw round things and press P, or stack them by type or date. Double-click a pile to spread it out, turn the wheel over it to leaf through it. A folder can be opened as a pile and closed again.
- **Notes and photo frames**, a close look at a thing (Space), a view from above.
- **Search**: just type, and what matches rises.
- **Right button**: a round menu; *More* opens Explorer's own.
- **Undo** (Ctrl+Z) puts things back where they were in the room.

F1 shows the same in the app. The rest of the keys: Ctrl+A all, Ctrl+G / Ctrl+S / Ctrl+R bigger / smaller / usual size, Ctrl+T stack by type, Ctrl+N note, Ctrl+Shift+N folder, Ctrl+W break up a pile, Ctrl+5 / Ctrl+6 from above / at an angle, F2 rename, Del recycle.

## How it sits on the desktop

It is a window owned by the desktop's own, under every other window. **Windows' icons are only covered, never moved or hidden**: when the room closes, for whatever reason, the usual desktop is there. The files are the real ones, though: renaming, deleting (to the recycle bin; Shift+Del for good) and dropping on a folder do just that.

- Only the main screen becomes a room; icons on other screens stay with Windows.
- The first time, things stand where Explorer has them. If "Show desktop icons" is off, they are set out in rows by name.
- The layout is `%APPDATA%\BumpTop\layout.json`, crashes are written to `errors.txt` beside it.

## Building

Needs the .NET 10 SDK; the installer also needs Inno Setup 6.

```powershell
dotnet run --project src\BumpTop -c Release
```

```powershell
packaging\build-release.ps1
```

The second writes `publish\BumpTop-v<version>-setup.exe`, with .NET inside. `-Sign` signs it with the studio's certificate. The version is in `BumpTop.csproj`. `assets\make-icon.py` draws the icon (Python with numpy and Pillow).

## Trying things without touching the desktop

```powershell
dotnet run --project src\BumpTop -- --window 1600x900 --folder C:\some\copy --data C:\some\data
```

`--wallpaper file` uses another picture, and `--script file` plays the hand from a text file, taking pictures and writing down where everything is. Its commands are listed in `Program.cs`. **Files in `--folder` are real too**: give it a copy.

## Code

| File | What is in it |
|---|---|
| `Program.cs` | the command line, one instance per data folder, the scripted hand |
| `RoomWindow.cs` | the window on the desktop, frames, tray menu, saving, watching the files |
| `Hand.cs` | mouse, lasso, drag and drop, keys, menu, commands, search, everything drawn over the room |
| `Desk.cs` | what is in the room: items, piles, camera, the opened pile, saving and undo |
| `Physics.cs` | BepuPhysics: bodies, the hand's pull, coming to rest |
| `Renderer.cs`, `Shaders.hlsl` | Direct3D 11 and Direct2D: the room, shadows, labels |
| `Shell.cs` | Explorer: the desktop's items and places, pictures, wallpaper, file operations, context menu |

## Not there yet

- English only. Screen readers get nothing from the room.
- Never tried by hand: Show desktop (Win+D), Explorer's menu, dragging to and from other programs, the photo frame, renaming and deleting.
- Fit, Centre and Tile wallpapers are drawn as Fill.

## Licences

The components and their licences are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is installed with the app.
