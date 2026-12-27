using System.Runtime.InteropServices;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace DeskLabs;

/// <summary>
/// What plays now, as Windows itself knows it from the players and browsers (the volume keys' little window shows the same),
/// and its buttons. Asked once a second while a widget shows it.
/// </summary>
sealed class Player
{
    /// <summary>Glaze's folder: browsers hand Windows a cover of 150 pixels, and Glaze leaves the large one there.</summary>
    public string Glaze = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProtagonistLabs", "Glaze");
    public sealed record Track(string Title, string Artist, bool Playing, TimeSpan At, TimeSpan Long);
    public Track? Now;
    public Pixels? Cover;
    /// <summary>Goes up with every other cover.</summary>
    public int Covers;

    GlobalSystemMediaTransportControlsSessionManager? _windows;
    Session? _session;
    string _cover = "";
    int _tries;
    bool _large;

    public async Task Read()
    {
        try
        {
            _windows ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _session = _windows.GetCurrentSession();
            if (_session is null) { Now = null; Show("", null); return; }
            var what = await _session.TryGetMediaPropertiesAsync();
            var (state, time) = (_session.GetPlaybackInfo(), _session.GetTimelineProperties());
            bool playing = state.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            TimeSpan whole = time.EndTime - time.StartTime, at = time.Position - time.StartTime;
            if (playing && time.LastUpdatedTime.Year > 2000) at += DateTimeOffset.Now - time.LastUpdatedTime;       // players say where they are only now and then
            Now = new(what.Title ?? "", what.Artist ?? "", playing, whole <= TimeSpan.Zero ? TimeSpan.Zero : at < TimeSpan.Zero ? TimeSpan.Zero : at > whole ? whole : at, whole);
            string track = $"{_session.SourceAppUserModelId}\n{what.Title}\n{what.Artist}";
            if (track != _cover) (_tries, _large) = (0, false);
            if (!_large && Large(what.Title) is { } large) { _large = true; Show(track, large); return; }
            // a new track's cover often comes a little after its name
            if (track == _cover && (Cover is not null || ++_tries > 4)) return;
            Show(track, what.Thumbnail is { } picture ? await Picture(picture) : null);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException or UnauthorizedAccessException) { (_windows, _session, Now) = (null, null, null); }      // the player closed while it was asked, or Windows has no such service
    }

    void Show(string track, Pixels? cover)
    {
        if (track != _cover || cover is not null) Covers++;
        (_cover, Cover) = (track, cover);
    }

    /// <summary>Glaze's cover, when it is this title's: upnext.json names the title it plays, and the cover once it is there.</summary>
    Pixels? Large(string? title)
    {
        try
        {
            string list = Path.Combine(Glaze, "upnext.json");
            if (string.IsNullOrEmpty(title) || !File.Exists(list)) return null;
            using var said = System.Text.Json.JsonDocument.Parse(File.ReadAllText(list));
            if (!said.RootElement.TryGetProperty("current", out var current) || current.GetString() != title[..Math.Min(title.Length, 300)] || !said.RootElement.TryGetProperty("cover", out _)) return null;
            return Whole(new MemoryStream(File.ReadAllBytes(Path.Combine(Glaze, "cover.jpg"))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return null; }     // being written just now
    }

    static async Task<Pixels?> Picture(Windows.Storage.Streams.IRandomAccessStreamReference from)
    {
        using var stream = await from.OpenReadAsync();
        if (stream.Size is 0 or > 16 << 20) return null;
        using var bytes = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(bytes);
        return Whole(bytes);
    }

    /// <summary>The picture in its own proportions, cut only where it is wider than a video's or as narrow the other way.</summary>
    static Pixels? Whole(MemoryStream bytes)
    {
        try
        {
            using var whole = new Bitmap(bytes);
            int w = Math.Min(whole.Width, whole.Height * 16 / 9), h = Math.Min(whole.Height, whole.Width * 16 / 9);
            float less = Math.Min(1, 1280f / Math.Max(w, h));
            using var cover = new Bitmap(Math.Max(1, (int)(w * less)), Math.Max(1, (int)(h * less)), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(cover))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(whole, new Rectangle(0, 0, cover.Width, cover.Height), new Rectangle((whole.Width - w) / 2, (whole.Height - h) / 2, w, h), GraphicsUnit.Pixel);
            }
            return Shell.Read(cover);
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException) { return null; }        // GDI+'s ways of saying it is no picture
    }

    public async Task Press(Func<Session, Windows.Foundation.IAsyncOperation<bool>> button)
    {
        try { if (_session is not null) await button(_session); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }     // closed meanwhile
    }
}

/// <summary>The volume of what Windows plays sound through now.</summary>
static class Volume
{
    /// <summary>From 0 to 1; null when the PC has nothing to play sound through.</summary>
    public static (float Level, bool Muted)? Read() => Use(v => { v.GetMasterVolumeLevelScalar(out float level); v.GetMute(out bool muted); return ((float, bool)?)(level, muted); });

    public static void Set(float level) => Use(v => { var no = Guid.Empty; v.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), ref no); if (level > 0) v.SetMute(false, ref no); return true; });
    public static void Mute(bool on) => Use(v => { var no = Guid.Empty; v.SetMute(on, ref no); return true; });

    /// <summary>How loud it is right now, on the left and on the right, from 0 to 1; null when that can't be told.</summary>
    public static Func<(float Left, float Right)?>? Meter()
    {
        try
        {
            var all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            var id = typeof(IAudioMeterInformation).GUID;
            if (all.GetDefaultAudioEndpoint(0, 1, out var speakers) != 0 || speakers.Activate(ref id, 23, IntPtr.Zero, out object meter) != 0) return null;
            var heard = (IAudioMeterInformation)meter;
            if (heard.GetMeteringChannelCount(out int channels) != 0 || channels is < 1 or > 32) return null;
            var peaks = new float[channels];
            return () => heard.GetChannelsPeakValues(channels, peaks) == 0 ? (peaks[0], peaks[Math.Min(1, channels - 1)]) : null;
        }
        catch (COMException) { return null; }     // unplugged just now
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
        [PreserveSig] int GetMeteringChannelCount(out int channels);
        [PreserveSig] int GetChannelsPeakValues(int channels, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] peaks);
    }

    static readonly Dictionary<int, System.Media.SoundPlayer> Notes = [];
    /// <summary>Strikes a key, so many half tones above the C in the middle of a piano.</summary>
    // ponytail: Windows' simplest player, so a note ends the one before it; a mixer if chords are ever asked for
    public static void Strike(int key)
    {
        if (!Notes.TryGetValue(key, out var note)) Notes[key] = note = new(new MemoryStream(Almanac.Note(key)));
        note.Play();
    }

    static T? Use<T>(Func<IAudioEndpointVolume, T> what)
    {
        try
        {
            var all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            var id = typeof(IAudioEndpointVolume).GUID;
            if (all.GetDefaultAudioEndpoint(0, 1, out var speakers) != 0 || speakers.Activate(ref id, 23, IntPtr.Zero, out object volume) != 0) return default;
            return what((IAudioEndpointVolume)volume);
        }
        catch (COMException) { return default; }     // unplugged just now
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object what); }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
