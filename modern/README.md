# Desk Labs

BumpTop brought back to life for today's Windows: the desktop is a room, and icons are things you pick up, throw, stack and pin to the walls.

[BumpTop](https://github.com/bumptop/bumptop) (2009) was bought by Google in 2010 and taken off the market; its source was later opened. Desk Labs is the same idea written from scratch in C#, with Direct3D 11 and BepuPhysics. It contains none of the original's code or artwork, and is not affiliated with Google or with BumpTop's makers.

Page and download: [protagonistlabs.app/desklabs](https://protagonistlabs.app/desklabs/)

## What it does

- **Physics**: drag, throw, or push things along the floor (Shift + drag); they bump into each other. The shadow of what is in the hand lies where it will land. It is drawn only while something moves, so a room at rest uses next to no processor time; when only widgets move, only they and what is round them are drawn.
- **Walls**: drag a thing to a wall to pin it there. By default the wallpaper is one sheet, lying on the floor and folded up the walls, so each wall shows its part in its own perspective.
- **Wallpapers**: the floor follows Windows (this screen's own picture, also when a slideshow turns) or has a picture or video of its own; so have the walls, or they go on with the floor's, or are plain dark or light. Videos play without sound, and stand still while other windows cover the desktop.
- **Settings** (tray, right button, or Ctrl+,): the wallpapers, the view, how strong the ambient occlusion is, the icons' size, all of them back to normal, their names, starting with Windows.
- **Piles**: draw round things and press P, or stack them by type or date. Double-click a pile to spread it out, turn the wheel over it to leaf through it. The menu fans it out in a row, with a cross at its end that puts it back as it was. A folder can be opened as a pile and closed again.
- **Widgets** (right button › Widgets), fifty of them. Each is a thing with its own outline that is dragged, thrown, pinned to a wall, made bigger and deleted like an icon; it only doesn't go into piles.
  - *Time*: clock, world clock, calendar, stopwatch, kitchen timer, countdown to a date, moon, sunrise and sunset, the year day by day, an hourglass that a click turns over, a country's next public holidays.
  - *This PC*: processor / graphics / memory dials, disk space, network traffic, the busiest programs, a volume knob (the wheel turns it, a click mutes), what plays now, with its cover and buttons (browsers give Windows a small cover; [Glaze](https://protagonistlabs.app/glaze/) 2.2.15 or newer also leaves the large one for this widget; the record turns while something plays), two needles over the sound that plays, a lava lamp that goes hotter and faster with the processor, a mug that empties the longer you sit without a break (five minutes away from the keyboard and mouse fill it again), a table tennis ball as quick as your connection, the Caps, Num and Scroll Lock lamps.
  - *Online*: weather, an umbrella that says whether to take it, the quality of the air, a windmill that turns as fast as the wind there, the latest earthquakes around a place, what happened on this day, whether a site answers, a site's news (RSS or Atom), a currency's rate, a GitHub project's downloads, the space station over the earth as it is lit now, with its way for the next forty minutes, the northern lights (NOAA's Kp index and its forecast), sales in Paddle: today beside yesterday up to the same hour, and two weeks day by day.
  - *Desk*: to-do list, calculator, tally counter, a plant to be watered once a day, a habit ticked day by day, a candle, a circle to breathe with.
  - *Play*: an aquarium (a click feeds the fish), a cat whose eyes follow the pointer, a Newton's cradle, a ball that answers questions, dice, a snow globe (shake it, or click), a piano of one octave, tic-tac-toe against Desk Labs.

  A click presses their buttons, a double click sets them or opens what belongs to them; *right button* on one always sets it. They are read once a second at most. What moves on them moves thirty times a second, and stands still while other windows cover the desktop (only the timers go on) or when "Animation effects" are off in Windows.
- **Notes and photo frames**, a close look at a thing (Space), a view from above.
- **Search**: just type, and what matches rises.
- **Right button**: a round menu; *More* opens Explorer's own.
- **Updates**: it looks for a new version at the start and every hour (Settings turns that off), downloads it and installs it when you say so.
- **Undo** (Ctrl+Z) puts things back where they were in the room.

F1 shows the same in the app. The rest of the keys: Ctrl+A all, Ctrl+G / Ctrl+S / Ctrl+R bigger / smaller / usual size, Ctrl+T stack by type, Ctrl+N note, Ctrl+Shift+N folder, Ctrl+W break up a pile, Ctrl+5 / Ctrl+6 from above / at an angle, F2 rename, Del recycle.

## What goes to the internet

Nothing about you or your files. Desk Labs asks GitHub for a new version (Settings turns that off), and a widget asks only for what it shows, while it is in the room and seen:

| Widget | Whom it asks | What is sent | How often |
|---|---|---|---|
| Weather, Umbrella, Air, Sun, Wind | [Open-Meteo](https://open-meteo.com/) (CC BY 4.0) | the town typed, then its coordinates | 15 minutes to 3 hours |
| Earthquakes | Open-Meteo for the town's place, then [seismicportal.eu](https://www.seismicportal.eu/) (EMSC) | the town typed; then its coordinates, rounded to a tenth of a degree | 10 minutes |
| World clock | Open-Meteo | the city typed | once |
| Currency | [frankfurter.dev](https://frankfurter.dev/) (European Central Bank) | the two currencies | 3 hours |
| GitHub | api.github.com | the project's name | an hour |
| News | the site typed | | 30 minutes |
| Website | the site typed | | 5 minutes |
| On this day | en.wikipedia.org (CC BY-SA 4.0) | the day | once a day |
| Holidays | [date.nager.at](https://date.nager.at/) | the country's two letters (Windows' region until you choose another) | twice a day |
| Space station | [wheretheiss.at](https://wheretheiss.at/) | the times it is asked for | 35 minutes |
| Aurora | [NOAA](https://www.swpc.noaa.gov/) | | an hour |
| Ping | 1.1.1.1 (Cloudflare) | an empty echo request | 5 seconds |
| Paddle | api.paddle.com | your API key | 10 minutes |

**The Paddle key** needs one permission, `transaction.read`; give it no other. It is kept in `%APPDATA%\DeskLabs\paddle.key`, encrypted by Windows for your account, is sent to Paddle's address alone and never shown again. Typing `forget` in its place erases it. The amounts are what reaches you, after tax, Paddle's fee and refunds.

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

**With [Display Labs](https://protagonistlabs.app/displaylabs/)** 1.1.4 or newer (Wallpapers › the box button, "New wallpaper for Desk Labs"): it shows the room unfolded, places pictures over it, cuts the floor and the walls to this screen's own measures and hands them over. Desk Labs leaves those measures on its card, `%APPDATA%\ProtagonistLabs\apps\desklabs.json`; the pictures come back as `DeskLabs.exe --floor file --walls file`, which any program can use.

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
| `Widgets.cs` | the widgets' second hand: when they are read and drawn again, their clicks and what is typed for them |
| `WidgetArt.cs` | the kinds and their drawings; a new one is a line in its list and a method |
| `Vitals.cs`, `Player.cs` | the computer's readings; Windows' media sessions and the volume |
| `Online.cs`, `Weather.cs`, `Almanac.cs` | rates, GitHub, feeds, Paddle; Open-Meteo; the moon, dates and lists |
| `Physics.cs` | BepuPhysics: bodies, the hand's pull, coming to rest |
| `Renderer.cs`, `Shaders.hlsl` | Direct3D 11 and Direct2D: the room, shadows, labels |
| `DisplayLabs.cs` | the card Display Labs reads, and the wallpapers it hands over |
| `Settings.cs` | the settings and their window |
| `Updater.cs`, `Updates.cs` | finding, checking and running a new version's installer; when, and what is said about it. `tests\DeskLabs.Check` checks the refusals, and what the widgets work out |
| `Video.cs` | live wallpapers: Media Foundation's player into a Direct3D texture |
| `Shell.cs` | Explorer: the desktop's items and places, pictures, wallpaper, file operations, context menu |

## Not there yet

- English only. Screen readers get nothing from the room.
- Never tried by hand: Show desktop (Win+D), Explorer's menu, dragging to and from other programs, the photo frame, deleting.
- The Paddle widget was tried with Paddle's test data, not with a live account's key.
- The piano plays one note at a time. The continents under the space station are drawn roughly, by eye.
- A running timer or stopwatch is lost when Desk Labs closes. Network disks are not listed. The disk widget shows at most eight.
- Tried only with "Fill" wallpapers: Fit, Stretch, Tile, Centre and Span follow Windows' rules but were not compared with it. Of videos, only H.264 in .mp4 was tried; other kinds play if Windows has the codec. Animated GIFs show their first picture.

## Licences

The components and their licences are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is installed with the app.
