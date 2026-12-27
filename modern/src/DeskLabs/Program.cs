namespace DeskLabs;

static class Program
{
    /// <summary>
    /// With no arguments: the room on the desktop. For trying things out without touching it:
    /// --window 1600x900, --folder (shown instead of the desktop), --data (where the layout is kept),
    /// --wallpaper file, --script file (see <see cref="Script"/>).
    /// --floor file, --walls file: shows these from now on, in the Desk Labs that is running if there is one.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        string? Arg(string name) => Array.IndexOf(args, name) is var i && i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        ApplicationConfiguration.Initialize();
        string data = Arg("--data") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskLabs");
        Directory.CreateDirectory(data);

        using var one = new Mutex(false, "DeskLabs." + Path.GetFullPath(data).ToUpperInvariant().Replace('\\', '/'), out bool first);
        if (Arg("--floor") is not null || Arg("--walls") is not null) RoomWindow.AskWallpaper(data, Arg("--floor"), Arg("--walls"));
        if (!first) return;

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.SetColorMode(SystemColorMode.System);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => File.AppendAllText(Path.Combine(data, "errors.txt"), $"{DateTime.Now:u} {e.ExceptionObject}\n\n");

        Size? window = Arg("--window")?.Split('x') is [var w, var h] ? new Size(int.Parse(w), int.Parse(h)) : null;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Application.Run(new RoomWindow(data, Arg("--folder"), Arg("--wallpaper"), window, Arg("--script") is { } s ? new Script(s) : null));
    }
}

/// <summary>
/// A test's hand: lines of "wait seconds", "down x y [right]", "move x y", "up", "double x y", "wheel x y notches",
/// "key Name", "type text", "answer text" (what the next name box is given), "do entry", "mods Control", "shot file", "patch name" (the next frame that draws only a widget, and all of the room drawn anew: they have to be the same), "dump file", "track file" (where everything is drawn, frame by frame), "sales file" (an answer of Paddle's, for its widget), "answers Widget_name json" (the same for others), "quit", fed to the same methods the real mouse calls.
/// </summary>
sealed class Script(string file)
{
    readonly Queue<string> _lines = new(File.ReadAllLines(file).Where(l => l.Trim().Length > 0 && l[0] != '#'));
    double _wait;
    public Keys Mods;

    public string? Next(double seconds)
    {
        _wait -= seconds;
        if (_wait > 0 || !_lines.TryDequeue(out string? line)) return null;
        if (line.StartsWith("wait ")) { _wait = double.Parse(line[5..], System.Globalization.CultureInfo.InvariantCulture); return null; }
        _wait = 0.016;
        return line;
    }
}
