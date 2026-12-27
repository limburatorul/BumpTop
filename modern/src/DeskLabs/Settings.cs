using System.Text.Json;

namespace DeskLabs;

/// <summary>What is chosen in the settings window. The walls and the view are part of the layout: undo brings them back too.</summary>
sealed class Settings
{
    /// <summary>A picture or video for the floor; null follows Windows' wallpaper.</summary>
    public string? Picture { get; set; }
    /// <summary>One for the walls, shown when the layout's walls are 3.</summary>
    public string? WallPicture { get; set; }
    /// <summary>The floor's last own one, kept while Windows' is shown.</summary>
    public string? LastPicture { get; set; }
    public float Shade { get; set; } = 1;
    public float IconSize { get; set; } = 1;
    public bool Names { get; set; } = true;
    /// <summary>Looks for new versions by itself.</summary>
    public bool Updates { get; set; } = true;

    public const float SmallestIcon = 0.6f, LargestIcon = 1.8f, DarkestShade = 1.5f;

    public static Settings Load(string file)
    {
        Settings s;
        try { s = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? new() : new(); }
        catch (JsonException) { s = new(); }
        s.Shade = Math.Clamp(s.Shade, 0, DarkestShade);
        s.IconSize = Math.Clamp(s.IconSize, SmallestIcon, LargestIcon);
        return s;
    }
}

sealed partial class RoomWindow
{
    readonly Settings _settings;
    Form? _settingsWindow;
    float _unit = 1.25f;        // an icon's size as Windows has it
    string? _sized;             // where things were before the size was changed: trying sizes must not shove them about

    string SettingsFile => Path.Combine(_data, "settings.json");

    void SaveSettings() => File.WriteAllText(SettingsFile, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));

    void SizeIcons(float size)
    {
        if (size == _settings.IconSize) return;
        _sized ??= _desk.Capture();
        _settings.IconSize = size;
        var (walls, top) = (_desk.Walls, _desk.TopView);
        _desk.Resize(_unit * size);
        _desk.Restore(_sized);
        (_desk.Walls, _desk.TopView) = (walls, top);
        Wake();
    }

    void ShowSettings()
    {
        if (_settingsWindow is not null) { _settingsWindow.Activate(); return; }
        int Px(int at96) => (int)(at96 * _dpi);
        var form = _settingsWindow = new Form
        {
            Text = "Desk Labs settings", Icon = Icon.ExtractIcon(Environment.ProcessPath!, 0, 32), Font = new Font("Segoe UI", 10),
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, KeyPreview = true, Padding = new Padding(Px(20), Px(14), Px(20), Px(18)),
        };
        form.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) form.Close(); };
        var rows = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        form.Controls.Add(rows);

        void Row(string name, Control control)
        {
            if (control is FlowLayoutPanel) control.AccessibleName = name;       // a check box says its own text
            rows.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, Px(9), Px(28), Px(9)) });
            control.Anchor = AnchorStyles.Left;
            rows.Controls.Add(control);
        }
        // one of a few: radio buttons in a row, so the arrow keys and screen readers work as everywhere
        FlowLayoutPanel Choice(int now, Action<int> chosen, params string[] names)
        {
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Px(5), 0, Px(5)) };
            for (int n = 0; n < names.Length; n++)
            {
                int at = n;
                var one = new RadioButton { Text = names[n], AutoSize = true, Checked = n == now, Margin = new Padding(0, 0, Px(16), 0) };
                one.CheckedChanged += (_, _) => { if (one.Checked) { chosen(at); Wake(); } };
                line.Controls.Add(one);
            }
            return line;
        }
        FlowLayoutPanel Slider(string name, float now, float from, float to, Action<float> moved)
        {
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Px(5), 0, 0) };
            var bar = new TrackBar { Minimum = (int)MathF.Round(from * 20), Maximum = (int)MathF.Round(to * 20), Value = (int)MathF.Round(now * 20), LargeChange = 4, TickStyle = TickStyle.None, Width = Px(240), AccessibleName = name };
            var says = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Text = $"{bar.Value * 5}%" };
            bar.ValueChanged += (_, _) => { says.Text = $"{bar.Value * 5}%"; moved(bar.Value / 20f); Wake(); };
            line.Controls.AddRange([bar, says]);
            return line;
        }

        // a picture or video: which one, and a button for another
        (FlowLayoutPanel Line, Func<bool, bool> Pick) Chooser(string whose, Func<string?> now, Action<string> chosen)
        {
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, Px(8)) };
            var file = new Label { AutoEllipsis = true, Size = new Size(Px(330), Px(22)), Anchor = AnchorStyles.Left, UseMnemonic = false, Text = now() is { } n ? Path.GetFileName(n) : "No picture or video chosen" };
            var button = new Button { Text = "Choose…", AutoSize = true, AccessibleName = $"Choose a picture or video for the {whose}" };
            line.Controls.AddRange([file, button]);
            bool Pick(bool again)
            {
                if (!again && now() is not null) return true;
                using var pick = new OpenFileDialog
                {
                    // our own rooms are whole sheets, floor and walls in one picture: for the floor, with the walls the same
                    Title = $"A picture or video for the {whose}", InitialDirectory = whose == "floor" ? Path.Combine(AppContext.BaseDirectory, "Wallpapers") : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                    Filter = "Pictures and videos|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm",
                };
                if (pick.ShowDialog(form) != DialogResult.OK) return false;
                chosen(pick.FileName);
                file.Text = Path.GetFileName(pick.FileName);
                return true;
            }
            button.Click += (_, _) => Pick(true);
            return (line, Pick);
        }

        FlowLayoutPanel floor = null!, walls = null!;
        string? floorFile = _settings.Picture ?? _settings.LastPicture;
        var (floorLine, pickFloor) = Chooser("floor", () => floorFile, f =>
        {
            floorFile = _settings.LastPicture = _settings.Picture = f;
            ((RadioButton)floor.Controls[1]).Checked = true;
            LoadWallpaper();
        });
        floor = Choice(_settings.Picture is null ? 0 : 1, n =>
        {
            if (n == 1 && !pickFloor(false)) { ((RadioButton)floor.Controls[0]).Checked = true; return; }
            _settings.Picture = n == 0 ? null : floorFile;
            LoadWallpaper();
        }, "Same as Windows", "Picture or video");
        Row("Floor", floor);
        Row("", floorLine);

        int[] themes = [0, 3, 1, 2];        // as they stand in the row
        var (wallLine, pickWalls) = Chooser("walls", () => _settings.WallPicture, f =>
        {
            _settings.WallPicture = f;
            ((RadioButton)walls.Controls[1]).Checked = true;
            LoadWallpaper();
        });
        walls = Choice(Array.IndexOf(themes, _desk.Walls), n =>
        {
            if (n == 1 && !pickWalls(false)) { ((RadioButton)walls.Controls[0]).Checked = true; return; }
            _desk.Walls = themes[n];
        }, "Same as the floor", "Picture or video", "Dark", "Light");
        Row("Walls", walls);
        Row("", wallLine);
        Row("View", Choice(_desk.TopView ? 1 : 0, n => _desk.TopView = n == 1, "At an angle", "From above"));
        Row("Soft shade in corners and under icons", Slider("Soft shade", _settings.Shade, 0, Settings.DarkestShade, v => _desk.Shade = _settings.Shade = v));

        // the room is laid out anew for every size: once the slider rests
        float size = _settings.IconSize;
        var rest = new System.Windows.Forms.Timer { Interval = 180 };
        rest.Tick += (_, _) => { rest.Stop(); SizeIcons(size); };
        Row("Icon size", Slider("Icon size", size, Settings.SmallestIcon, Settings.LargestIcon, v => { size = v; rest.Stop(); rest.Start(); }));

        var even = new Button { Text = "All icons to normal size", AutoSize = true, Margin = new Padding(0, 0, 0, Px(8)) };
        even.Click += (_, _) => Do("Normal size");      // those made bigger or smaller one by one; the slider is for all
        Row("", even);

        var names = new CheckBox { Text = "Always (otherwise under the pointer)", AccessibleName = "Names always shown", AutoSize = true, Checked = _settings.Names };
        names.CheckedChanged += (_, _) => { _desk.Names = _settings.Names = names.Checked; Wake(); };
        Row("Names", names);
        var start = new CheckBox { Text = "Start with Windows", AutoSize = true, Checked = StartsWithWindows };
        start.CheckedChanged += (_, _) => StartsWithWindows = start.Checked;
        Row("", start);

        var look = new CheckBox { Text = "Look for new versions and download them", AutoSize = true, Checked = _settings.Updates };
        look.CheckedChanged += (_, _) => _settings.Updates = look.Checked;
        Row($"Version {Updater.Current}", look);
        var update = new Button { Text = UpdateLabel, AutoSize = true, Margin = new Padding(0, 0, 0, Px(4)) };
        var said = new Label { AutoSize = true, MaximumSize = new Size(Px(440), 0), UseMnemonic = false };
        update.Click += (_, _) => UpdateNow(text => { if (form.IsDisposed) return; said.Text = text; update.Text = UpdateLabel; });
        Row("", update);
        Row("", said);

        form.FormClosed += (_, _) =>
        {
            if (rest.Enabled) SizeIcons(size);
            rest.Dispose();
            SaveSettings();
            _settingsWindow = null;
        };
        form.Show();
        form.Activate();
    }
}
