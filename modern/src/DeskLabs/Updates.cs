namespace DeskLabs;

/// <summary>New versions: looked for at the start and every hour, downloaded quietly, installed when the user says so.</summary>
sealed partial class RoomWindow
{
    readonly System.Windows.Forms.Timer _hourly = new() { Interval = 5000 };
    Updater.Release? _newer;        // downloaded and checked, waiting to be installed
    bool _updating;
    bool _newsIsUpdate;             // the last notice was about one: only then does a click on it install

    string UpdateLabel => _newer is { } r ? $"Install version {r.Version}" : "Check for updates";

    void WatchUpdates()
    {
        if (_tray is null || _windowed || !Updater.Installed) return;
        _tray.BalloonTipClicked += (_, _) => { if (_newsIsUpdate && _newer is not null) UpdateNow(Tell); };
        _hourly.Tick += (_, _) =>
        {
            _hourly.Interval = 3_600_000;
            if (_settings.Updates && _newer is null) Look(null);
        };
        _hourly.Start();
    }

    void Tell(string text) { _newsIsUpdate = true; _tray?.ShowBalloonTip(5000, "Desk Labs", text, ToolTipIcon.None); }

    /// <summary>The menu's and the settings' one button: looks for a new version, or installs the one that is waiting.</summary>
    void UpdateNow(Action<string> tell) { if (_newer is null) Look(tell); else Install(tell); }

    /// <summary>With nobody to tell it stays quiet until a new version is on the disk; a failure is tried again in an hour.</summary>
    async void Look(Action<string>? tell)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            tell?.Invoke("Looking for a new version…");
            if (await Updater.Check() is not { } found) { tell?.Invoke($"Desk Labs {Updater.Current} is the latest version."); return; }
            if (!Updater.Installed) { tell?.Invoke($"Version {found.Version} is out: {Updater.Page}"); return; }
            tell?.Invoke($"Downloading version {found.Version}…");
            (await Updater.Ready(found)).Dispose();
            _newer = found;
            (tell ?? Tell)($"Version {found.Version} is ready. {(tell is null ? "Click here to install it, or later from the tray icon's menu." : "Press the button to install it.")}");
        }
        catch (Exception ex) when (Updater.Failed(ex)) { tell?.Invoke($"Couldn't get the new version: {ex.Message}"); }
        finally { _updating = false; }
    }

    async void Install(Action<string> tell)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            tell("Windows asks for permission, then Desk Labs opens again.");
            await Updater.Install(_newer!);
            tell("Not installed. The new version is still waiting.");
        }
        catch (Exception ex) when (Updater.Failed(ex)) { tell($"The new version didn't start: {ex.Message}"); }
        finally { _updating = false; }
    }
}
