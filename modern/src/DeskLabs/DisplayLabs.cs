using System.Reflection;
using System.Text.Json;

namespace DeskLabs;

/// <summary>
/// Display Labs cuts wallpapers for this room. It finds the room's measures, and how to hand the pictures over, on the card
/// every Protagonist Labs app leaves in %APPDATA%\ProtagonistLabs\apps. The pictures come as "DeskLabs.exe --floor file
/// --walls file": a Desk Labs that is running already is told by a file in its folder, one that is not starts with them.
/// </summary>
sealed partial class RoomWindow
{
    const string Asked = "wallpaper.ask";
    string _card = "";

    /// <summary>For the running Desk Labs, or the one about to run: the floor's picture and the walls'.</summary>
    public static void AskWallpaper(string data, string? floor, string? walls)
    {
        string file = Path.Combine(data, Asked);
        File.WriteAllLines(file + ".part", [floor ?? "", walls ?? ""]);
        File.Move(file + ".part", file, true);
    }

    void WatchAsked()
    {
        var w = new FileSystemWatcher(_data, Asked) { SynchronizingObject = this };
        w.Created += (_, _) => TakeWallpaper();
        w.Renamed += (_, _) => TakeWallpaper();
        w.Changed += (_, _) => TakeWallpaper();
        w.EnableRaisingEvents = true;
        _watchers.Add(w);
    }

    void TakeWallpaper()
    {
        string file = Path.Combine(_data, Asked);
        if (!_ready || !File.Exists(file)) return;      // not ready: the first layout takes it, it would undo the walls
        string[] asked;
        try { asked = File.ReadAllLines(file); File.Delete(file); }
        catch (IOException) { return; }
        _settingsWindow?.Close();       // it shows the ones from before
        if (asked.Length > 0 && File.Exists(asked[0])) _settings.Picture = _settings.LastPicture = asked[0];
        if (asked.Length > 1 && File.Exists(asked[1])) (_settings.WallPicture, _desk.Walls) = (asked[1], 3);
        SaveSettings();
        LoadWallpaper();
    }

    /// <summary>The card, written again when the room's measures change. A room in a window (a test) keeps its own beside its layout.</summary>
    void WriteCard()
    {
        var room = _desk.Physics.Room;
        string now = $"{room} {_gpu.Width}x{_gpu.Height}";
        if (now == _card) return;
        _card = now;
        string apps = _windowed ? _data : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProtagonistLabs", "apps");
        var card = new
        {
            schema = 1, updated = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"), id = "desklabs", name = "Desk Labs", version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3),
            exe = Environment.ProcessPath, data = _data, edition = "free", paid = false,
            commands = new { wallpaper = new[] { "--floor", "{floor}", "--walls", "{walls}" } },
            // In the room's own units. The floor's picture has the screen's shape and is as wide as the floor; what is deeper than
            // the floor lies under the taskbar. The walls' is one strip, left, back and right wall, `wall` high.
            room = new { screen = new[] { _gpu.Width, _windowed ? _gpu.Height : Screen.PrimaryScreen!.Bounds.Height }, width = room.X * 2, depth = room.Y * 2, wall = 12, seen = _desk.SeenUp },
        };
        try
        {
            Directory.CreateDirectory(apps);
            string file = Path.Combine(apps, "desklabs.json");
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(card, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }      // Display Labs reads it now, or keeps the one before
    }
}
