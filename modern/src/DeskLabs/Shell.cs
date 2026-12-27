using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace DeskLabs;

[StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
[StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

/// <summary>An item as the desktop lists it. <paramref name="Id"/> is its path, or ::{CLSID} for This PC and the like.</summary>
sealed record Listed(string Id, string Name, bool Folder, POINT? At);

/// <summary>
/// Everything asked of Explorer and Windows' shell: what is on the desktop and where, pictures, menus, drags and file
/// operations. The COM parts come from Frostpane, where they have run on users' desktops for a year.
/// </summary>
static class Shell
{
    public const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";
    public static readonly string UserDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static readonly string PublicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    // ---------- what is there ----------

    /// <summary>The files of a folder that Explorer would show with hidden files hidden.</summary>
    public static List<Listed> List(string folder) =>
        new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
            .Select(f => new Listed(f.FullName, NameOf(f.FullName), f is DirectoryInfo, null)).ToList();

    public static string NameOf(string path) => SHGetFileInfo(path, 0, out var info, Marshal.SizeOf<SHFILEINFO>(), 0x200 /* SHGFI_DISPLAYNAME */) != 0 && info.szDisplayName.Length > 0
        ? info.szDisplayName : Path.GetFileName(path);

    /// <summary>False when "Show desktop icons" is off: the places Windows remembers then say nothing.</summary>
    public static bool IconsShown => IsWindowVisible(FindWindowEx(FindDesktop().View, IntPtr.Zero, "SysListView32", null));

    /// <summary>The desktop's items with their places on the screen, as Explorer's own view lists them.</summary>
    public static (List<Listed> Items, int IconSize) Desktop()
    {
        var items = new List<Listed>();
        var view = DesktopView();
        var origin = new POINT();
        if (FindDesktop().View is var host && host != IntPtr.Zero) ClientToScreen(host, ref origin);
        if (view.GetViewModeAndIconSize(out _, out int size) != 0 || size <= 0) size = 48;
        if (view.ItemCount(2 /* SVGIO_ALLVIEW */, out int count) != 0) return (items, size);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            var iid = typeof(IShellItem).GUID;
            if (view.GetItem(i, ref iid, out IntPtr pointer) != 0 || pointer == IntPtr.Zero) continue;
            var item = (IShellItem)Marshal.GetObjectForIUnknown(pointer);
            Marshal.Release(pointer);
            string id = Name(item, 0x80028000), name = Name(item, 0);
            if (id.Length == 0 || !seen.Add(id)) continue;
            POINT? at = null;
            if (view.Item(i, out IntPtr pidl) == 0 && pidl != IntPtr.Zero)
            {
                if (view.GetItemPosition(pidl, out var p) == 0) at = new POINT(p.X + origin.X + size / 2, p.Y + origin.Y + size / 2);
                Marshal.FreeCoTaskMem(pidl);
            }
            items.Add(new Listed(id, name, Directory.Exists(id), at));
        }
        return (items, size);

        static string Name(IShellItem item, uint kind)
        {
            if (item.GetDisplayName(kind, out IntPtr p) != 0 || p == IntPtr.Zero) return "";
            try { return Marshal.PtrToStringUni(p) ?? ""; }
            finally { Marshal.FreeCoTaskMem(p); }
        }
    }

    /// <summary>The same when Explorer has lost track of its own desktop (after a restart it may not list it any more):
    /// the files from the disk, their places from what the icons' window tells screen readers.</summary>
    public static (List<Listed> Items, int IconSize) DesktopSeen()
    {
        int size = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Bags\1\Desktop", "IconSize", 48) is int s && s is >= 16 and <= 256 ? s : 48;
        size = size * GetDpiForSystem() / 96;
        var places = new Dictionary<string, Queue<POINT>>();
        var iid = typeof(Accessibility.IAccessible).GUID;
        IntPtr list = FindWindowEx(FindDesktop().View, IntPtr.Zero, "SysListView32", null);
        if (list != IntPtr.Zero && AccessibleObjectFromWindow(list, 0xFFFFFFFC /* OBJID_CLIENT */, ref iid, out object made) == 0)
        {
            var icons = (Accessibility.IAccessible)made;
            for (int i = 1; i <= icons.accChildCount; i++)
            {
                string? name; int x, y, w;
                try { name = icons.get_accName(i); icons.accLocation(out x, out y, out w, out _, i); }
                catch (Exception ex) when (ex is ArgumentException or COMException) { continue; }      // the list's last child is no icon; or one went meanwhile
                if (name is null) continue;
                if (!places.TryGetValue(name, out var at)) places[name] = at = new();
                at.Enqueue(new(x + w / 2, y + size / 2));
            }
        }
        var items = new List<Listed>();
        foreach (string id in new[] { RecycleBin, "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "::{59031A47-3F72-44A7-89C5-5595FE6B30EE}", "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}" })
        {
            var item = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(id, IntPtr.Zero, ref item, out object thing) != 0 || ((IShellItem)thing).GetDisplayName(0, out IntPtr p) != 0) continue;
            string name = Marshal.PtrToStringUni(p) ?? "";
            Marshal.FreeCoTaskMem(p);
            if (places.ContainsKey(name)) items.Add(new(id, name, false, null));
        }
        items.AddRange(List(UserDesktop));
        items.AddRange(List(PublicDesktop));
        return ([.. items.Select(i => places.TryGetValue(i.Name, out var at) && at.TryDequeue(out var p) ? i with { At = p } : i)], size);
    }

    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr window, uint what, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object made);
    [DllImport("user32.dll")] static extern int GetDpiForSystem();

    static IFolderView2 DesktopView()
    {
        var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!)!;
        object empty = 0;
        Marshal.ThrowExceptionForHR(windows.FindWindowSW(ref empty, ref empty, 8 /* SWC_DESKTOP */, out _, 1 /* SWFO_NEEDDISPATCH */, out IntPtr dispatch));
        if (dispatch == IntPtr.Zero) throw new COMException("Explorer shows no desktop");
        var provider = (IServiceProvider)Marshal.GetObjectForIUnknown(dispatch);
        Marshal.Release(dispatch);
        Guid sid = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), iid = typeof(IShellBrowser).GUID;
        Marshal.ThrowExceptionForHR(provider.QueryService(ref sid, ref iid, out IntPtr browser));
        Marshal.ThrowExceptionForHR(((IShellBrowser)Marshal.GetObjectForIUnknown(browser)).QueryActiveShellView(out IntPtr view));
        Marshal.Release(browser);
        try { return (IFolderView2)Marshal.GetObjectForIUnknown(view); }
        finally { Marshal.Release(view); }
    }

    // ---------- pictures ----------

    /// <summary>The item's content (a photo, a page, a frame of a video) when it has such a picture, else its icon.</summary>
    public static (Pixels? Pixels, bool Photo) Picture(string id, int size)
    {
        bool link = id.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || id.EndsWith(".url", StringComparison.OrdinalIgnoreCase)
                 || id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (!link && File.Exists(id) && Image(id, size, 0x8 /* SIIGBF_THUMBNAILONLY */) is { } photo && Opaque(photo)) return (photo, true);
        return (Image(id, 256, 0) is { } icon ? Trim(icon) : null, false);
    }

    /// <summary>The shell's picture, straight alpha. Rows are asked for top first: a bitmap's own memory may be upside down.</summary>
    static unsafe Pixels? Image(string id, int size, int flags)
    {
        IntPtr bitmap = IntPtr.Zero, dc = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(id, IntPtr.Zero, ref iid, out object made) != 0) return null;
            int answer = ((IShellItemImageFactory)made).GetImage(new SIZE { cx = size, cy = size }, flags, out bitmap);
            for (int n = 0; n < 40 && answer == unchecked((int)0x8000000A) /* E_PENDING: being made */; n++)
            {
                Thread.Sleep(50);
                answer = ((IShellItemImageFactory)made).GetImage(new SIZE { cx = size, cy = size }, flags, out bitmap);
            }
            if (answer != 0 || bitmap == IntPtr.Zero) return null;
            var shape = new BITMAP();
            if (GetObject(bitmap, Marshal.SizeOf<BITMAP>(), ref shape) == 0 || shape.bmWidth <= 0 || shape.bmHeight <= 0) return null;
            var bits = new byte[shape.bmWidth * shape.bmHeight * 4];
            var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = shape.bmWidth, biHeight = -shape.bmHeight, biPlanes = 1, biBitCount = 32 };
            dc = GetDC(IntPtr.Zero);
            if (GetDIBits(dc, bitmap, 0, (uint)shape.bmHeight, bits, ref header, 0) == 0) return null;
            Straighten(bits);
            return new Pixels(bits, shape.bmWidth, shape.bmHeight);
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidCastException) { return null; }    // gone meanwhile, or unreadable
        finally
        {
            if (dc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, dc);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
        }
    }

    /// <summary>The shell hands back premultiplied pixels for some items, straight ones for others, and no alpha at all for a few.</summary>
    static void Straighten(byte[] b)
    {
        bool alpha = false, premultiplied = true;
        for (int i = 0; i < b.Length; i += 4)
        {
            byte a = b[i + 3];
            alpha |= a != 0;
            premultiplied &= b[i] <= a && b[i + 1] <= a && b[i + 2] <= a;
        }
        for (int i = 0; i < b.Length; i += 4)
        {
            if (!alpha) { b[i + 3] = 255; continue; }
            int a = b[i + 3];
            if (premultiplied && a is > 0 and < 255) for (int c = 0; c < 3; c++) b[i + c] = (byte)Math.Min(255, b[i + c] * 255 / a);
        }
    }

    static bool Opaque(Pixels p)
    {
        for (int i = 3; i < p.Bgra.Length; i += 4) if (p.Bgra[i] < 250) return false;
        return true;
    }

    /// <summary>Cuts the empty border off an icon, so what bumps is what is seen, and runs its colours out past its edge.</summary>
    internal static Pixels? Trim(Pixels p)
    {
        int left = p.Width, right = -1, top = p.Height, bottom = -1;
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
                if (p.Bgra[(y * p.Width + x) * 4 + 3] >= 100)
                    (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        if (right < left) return null;
        // one clear pixel all round: the cut-out's edge is found between it and the picture
        int w = right - left + 3, h = bottom - top + 3;
        var b = new byte[w * h * 4];
        for (int y = 1; y < h - 1; y++) Buffer.BlockCopy(p.Bgra, ((y - 1 + top) * p.Width + left) * 4, b, (y * w + 1) * 4, (w - 2) * 4);

        // Clear pixels hold black; filtered into the edge they drew a dark line round every icon.
        var filled = new bool[w * h];
        for (int i = 0; i < filled.Length; i++) filled[i] = b[i * 4 + 3] > 8;
        for (int pass = 0; pass < 6; pass++)
        {
            var next = (bool[])filled.Clone();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int at = y * w + x;
                    if (filled[at]) continue;
                    int from = x > 0 && filled[at - 1] ? at - 1 : x < w - 1 && filled[at + 1] ? at + 1 : y > 0 && filled[at - w] ? at - w : y < h - 1 && filled[at + w] ? at + w : -1;
                    if (from < 0) continue;
                    for (int c = 0; c < 3; c++) b[at * 4 + c] = b[from * 4 + c];
                    next[at] = true;
                }
            filled = next;
        }
        return new Pixels(b, w, h);
    }

    /// <summary>The main screen's wallpaper, placed as Windows places it (a <paramref name="picture"/> of the room's own fills it), and a small blurred copy for the walls.</summary>
    public static (Pixels Floor, Pixels Blurred) Wallpaper(int width, int height, string? picture = null)
    {
        Bitmap? source = null;
        var (path, place, colour) = WindowsWallpaper();
        foreach (string? file in path.Length == 0 ? [picture] : new[] { picture, path, Path.Combine(Themes, "TranscodedWallpaper") })
        {
            if (!File.Exists(file)) continue;
            try { source = new Bitmap(new MemoryStream(File.ReadAllBytes(file))); if (file == picture) place = Place.Fill; break; }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }       // a format GDI+ can't read: Windows' own JPEG copy is next
        }
        var floor = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(floor))
        {
            g.Clear(colour);
            if (source is not null)
            {
                var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                var all = place == Place.Span ? System.Windows.Forms.SystemInformation.VirtualScreen : screen;
                float zoom = (float)width / screen.Width, wide = all.Width * zoom, high = all.Height * zoom, across = wide / source.Width, down = high / source.Height;
                (across, down) = place switch
                {
                    Place.Stretch => (across, down),
                    Place.Centre or Place.Tile => (zoom, zoom),
                    Place.Fit => (Math.Min(across, down), Math.Min(across, down)),
                    _ => (Math.Max(across, down), Math.Max(across, down)),
                };
                float w = source.Width * across, h = source.Height * down;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                if (place == Place.Tile) for (float y = 0; y < high; y += h) for (float x = 0; x < wide; x += w) g.DrawImage(source, x, y, w, h);
                else g.DrawImage(source, (wide - w) / 2 - (screen.X - all.X) * zoom, (high - h) / 2 - (screen.Y - all.Y) * zoom, w, h);
            }
        }
        using var small = new Bitmap(160, Math.Max(1, 160 * height / width), PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(floor, 0, 0, small.Width, small.Height);
        }
        source?.Dispose();
        var blurred = Read(small);
        for (int i = 0; i < 3; i++) { Box(blurred, 4, 4, blurred.Width); Box(blurred, 4, blurred.Width * 4, blurred.Height); }
        var full = Read(floor);
        floor.Dispose();
        return (full, blurred);

        static void Box(Pixels p, int radius, int step, int length)
        {
            int across = step == 4 ? p.Width * 4 : 4, lines = step == 4 ? p.Height : p.Width;
            var line = new byte[length];
            for (int l = 0; l < lines; l++)
                for (int c = 0; c < 3; c++)
                {
                    for (int i = 0; i < length; i++) line[i] = p.Bgra[l * across + i * step + c];
                    for (int i = 0; i < length; i++)
                    {
                        int sum = 0;
                        for (int k = -radius; k <= radius; k++) sum += line[Math.Clamp(i + k, 0, length - 1)];
                        p.Bgra[l * across + i * step + c] = (byte)(sum / (radius * 2 + 1));
                    }
                }
        }
    }

    public static Pixels Read(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[data.Stride * data.Height];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bitmap.UnlockBits(data);
        return new Pixels(bytes, bitmap.Width, bitmap.Height);
    }

    /// <summary>The walls' own picture, whole; null when there is none or it cannot be read.</summary>
    public static Pixels? WallPicture(string? file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using var source = new Bitmap(new MemoryStream(File.ReadAllBytes(file)));
            float scale = Math.Min(1, 8192f / Math.Max(source.Width, source.Height));
            using var fits = new Bitmap(source, Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
            return Read(fits);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Is any of the window to be seen? Looked for at points across it.</summary>
    public static bool Seen(IntPtr window, Rectangle where)
    {
        for (int y = 1; y < 12; y++)
            for (int x = 1; x < 16; x++)
                if (WindowFromPoint(new(where.X + where.Width * x / 16, where.Y + where.Height * y / 12)) == window) return true;
        return false;
    }

    /// <summary>Where Windows keeps its copies of the wallpaper.</summary>
    public static string Themes => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes");

    enum Place { Centre, Tile, Stretch, Fit, Fill, Span }

    /// <summary>The main screen's picture. Windows 11 sets one for each screen, and what SystemParametersInfo and the
    /// registry answer may then be the one from before.</summary>
    static (string Path, Place Place, Color Colour) WindowsWallpaper()
    {
        var desktop = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD"))!)!;
        desktop.GetPosition(out var place);
        desktop.GetBackgroundColor(out int colour);
        desktop.GetMonitorDevicePathCount(out uint screens);
        for (uint i = 0; i < screens; i++)
            if (desktop.GetMonitorDevicePathAt(i, out string id) == 0 && desktop.GetMonitorRECT(id, out var r) == 0 && r.Left == 0 && r.Top == 0      // the main one, always at 0, 0
                && desktop.GetWallpaper(id, out string path) >= 0)
                return (path ?? "", place, ColorTranslator.FromWin32(colour));
        return ("", place, ColorTranslator.FromWin32(colour));
    }

    /// <summary>"Animation effects" in Windows' accessibility settings.</summary>
    public static bool AnimationsOn => !SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out int on, 0) || on != 0;

    // ---------- opening and file operations ----------

    public static void Open(string id)
    {
        try { Process.Start(new ProcessStartInfo(id.StartsWith("::") ? "shell:" + id : id) { UseShellExecute = true, WorkingDirectory = id.StartsWith("::") ? "" : Path.GetDirectoryName(id) ?? "" }); }
        catch (System.ComponentModel.Win32Exception) { }        // Windows has told the user, or they said no to its question
    }

    public const uint Move = 1, Copy = 2, Delete = 3, Rename = 4;

    /// <summary>Moves, copies, renames or deletes files as Explorer does: its questions, its progress, its undo. False when called off.</summary>
    public static bool FileOp(uint what, IEnumerable<string> files, string? to, IntPtr owner, bool forGood = false, bool ask = true)
    {
        var real = files.Where(f => !f.StartsWith("::")).ToList();
        if (real.Count == 0) return false;
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner, wFunc = what, pFrom = string.Join('\0', real) + "\0\0", pTo = to is null ? null : to + "\0\0",
            fFlags = (ushort)((forGood ? 0 : 0x40 /* FOF_ALLOWUNDO */) | (ask ? 0 : 0x10 /* FOF_NOCONFIRMATION */) | 0x200 /* FOF_NOCONFIRMMKDIR */),
        };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
    }

    // ---------- Explorer's menus ----------

    /// <summary>Messages the open menu's handlers must see (Send to and Open with fill themselves in as they open).</summary>
    public static Func<int, IntPtr, IntPtr, IntPtr?>? MenuMessages;

    /// <summary>Explorer's menu for the items, or for the folder's empty space; returns the verb picked. "rename" is left to the caller.</summary>
    public static string? Menu(IReadOnlyList<string> ids, string? background, IntPtr owner, POINT at)
    {
        if ((background is null ? ForItems(ids) : ForBackground(background)) is not { } menu) return null;
        IntPtr hmenu = CreatePopupMenu();
        try
        {
            if (menu.QueryContextMenu(hmenu, 0, 1, 0x7EFF, background is null ? 0x10u /* CMF_CANRENAME */ : 0) < 0) return null;
            MenuMessages = (msg, w, l) =>
                menu is IContextMenu3 m3 && m3.HandleMenuMsg2((uint)msg, w, l, out IntPtr result) == 0 ? result
                : menu is IContextMenu2 m2 && m2.HandleMenuMsg((uint)msg, w, l) == 0 ? IntPtr.Zero : null;
            SetForegroundWindow(owner);
            uint picked = TrackPopupMenuEx(hmenu, 0x0102 /* TPM_RETURNCMD | TPM_RIGHTBUTTON */, at.X, at.Y, owner, IntPtr.Zero);
            if (picked == 0) return null;
            IntPtr text = Marshal.AllocHGlobal(512);
            string verb = menu.GetCommandString((UIntPtr)(picked - 1), 4 /* GCS_VERBW */, IntPtr.Zero, text, 256) == 0 ? Marshal.PtrToStringUni(text) ?? "" : "";
            Marshal.FreeHGlobal(text);
            if (verb.Equals("rename", StringComparison.OrdinalIgnoreCase)) return "rename";
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(), fMask = 0x20004000 /* UNICODE | PTINVOKE */, hwnd = owner,
                lpVerb = (IntPtr)(picked - 1), lpVerbW = (IntPtr)(picked - 1), nShow = 1, ptInvoke = at,
            };
            menu.InvokeCommand(ref info);
            return verb;
        }
        finally
        {
            MenuMessages = null;
            DestroyMenu(hmenu);
        }
    }

    static IContextMenu? ForItems(IReadOnlyList<string> ids) =>
        WithItems(ids, array => Bound<IContextMenu>((ref Guid iid, out IntPtr p) => array.BindToHandler(IntPtr.Zero, ref UIObject, ref iid, out p)));

    static IContextMenu? ForBackground(string folder)
    {
        var iid = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(folder, IntPtr.Zero, ref iid, out object item) != 0) return null;
        Guid view = new("3981e226-f559-11d3-8e3a-00c04f6837d5");
        return Bound<IContextMenu>((ref Guid i, out IntPtr p) => ((IShellItem)item).BindToHandler(IntPtr.Zero, ref view, ref i, out p));
    }

    static Guid UIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5"), DataObject = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4");

    delegate int Binder(ref Guid iid, out IntPtr pointer);

    static T? Bound<T>(Binder bind) where T : class
    {
        var iid = typeof(T) == typeof(ComDataObject) ? new Guid("0000010e-0000-0000-C000-000000000046") : typeof(T).GUID;
        if (bind(ref iid, out IntPtr pointer) != 0 || pointer == IntPtr.Zero) return null;
        try { return (T)Marshal.GetObjectForIUnknown(pointer); }
        finally { Marshal.Release(pointer); }
    }

    static T? WithItems<T>(IEnumerable<string> ids, Func<IShellItemArray, T?> use) where T : class
    {
        var pidls = new List<IntPtr>();
        try
        {
            foreach (string id in ids)
                if (SHParseDisplayName(id, IntPtr.Zero, out IntPtr pidl, 0, out _) == 0 && pidl != IntPtr.Zero) pidls.Add(pidl);
            return pidls.Count > 0 && SHCreateShellItemArrayFromIDLists((uint)pidls.Count, [.. pidls], out var array) == 0 ? use(array) : null;
        }
        finally { foreach (var pidl in pidls) Marshal.FreeCoTaskMem(pidl); }
    }

    // ---------- dragging out ----------

    /// <summary>
    /// Drags the items as Explorer would, with the shell's own data object (Word takes no other) and picture. Returns
    /// once they are dropped or the drag is called off.
    /// </summary>
    public static void Drag(IReadOnlyList<string> ids, IntPtr owner)
    {
        if (WithItems(ids, array => Bound<ComDataObject>((ref Guid iid, out IntPtr p) => array.BindToHandler(IntPtr.Zero, ref DataObject, ref iid, out p))) is { } data)
            SHDoDragDrop(owner, data, IntPtr.Zero, 1 | 2 | 4 /* copy, move, link */, out _);
    }

    // ---------- the desktop's window ----------

    /// <summary>The window that holds the desktop's icons (Progman, or a WorkerW), and the icon view in it.</summary>
    public static (IntPtr Host, IntPtr View) FindDesktop()
    {
        IntPtr host = IntPtr.Zero, view = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            view = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view == IntPtr.Zero) return true;
            host = h;
            return false;
        }, IntPtr.Zero);
        return (host, view);
    }

    /// <summary>
    /// Whether the window lies where the room goes: right above the desktop's own windows, under everything else.
    /// </summary>
    public static bool OnDesktop(IntPtr window)
    {
        for (IntPtr w = GetWindow(window, 3 /* GW_HWNDPREV */); w != IntPtr.Zero; w = GetWindow(w, 3))
            if (IsWindowVisible(w) && IsDesktop(w)) return false;
        for (IntPtr w = GetWindow(window, 2 /* GW_HWNDNEXT */); w != IntPtr.Zero; w = GetWindow(w, 2))
        {
            if (!IsWindowVisible(w) || CoversNothing(w)) continue;
            return IsDesktop(w);
        }
        return false;
    }

    /// <summary>The window to be put after, for the lowest place above the desktop, wherever the desktop is (Win+D lifts it over everything).</summary>
    public static IntPtr DesktopSpot(IntPtr window)
    {
        IntPtr desktop = IntPtr.Zero;
        for (IntPtr w = GetWindow(window, 1 /* GW_HWNDLAST */); w != IntPtr.Zero; w = GetWindow(w, 3))
            if (IsWindowVisible(w) && IsDesktop(w) && !Topmost(w) && !CoversNothing(w)) desktop = w;
        if (desktop == IntPtr.Zero) return 1 /* HWND_BOTTOM */;
        IntPtr above = GetWindow(desktop, 3);
        if (above == window) above = GetWindow(window, 3);
        return above == IntPtr.Zero || Topmost(above) ? 0 /* HWND_TOP */ : above;
    }

    static bool Topmost(IntPtr w) => (GetWindowLongPtr(w, -20) & 8) != 0;
    static bool IsDesktop(IntPtr w)
    {
        var name = new char[64];
        return new string(name, 0, GetClassName(w, name, name.Length)) is "Progman" or "WorkerW";
    }
    static bool CoversNothing(IntPtr w) => IsIconic(w) || DwmGetWindowAttribute(w, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0
        || !GetWindowRect(w, out var r) || r.Right <= r.Left || r.Bottom <= r.Top || r.Right < -20000;

    // ---------- declarations ----------

    public delegate bool EnumProc(IntPtr window, IntPtr l);
    struct LastInput { public int Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput last);
    /// <summary>Since the keyboard or the mouse was last touched.</summary>
    public static TimeSpan Idle()
    {
        var last = new LastInput { Size = 8 };
        return GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)(Environment.TickCount - last.Time))) : default;
    }

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref POINT p);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, char[] name, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out RECT r);
    [DllImport("user32.dll")] public static extern nint GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool PeekMessage(out Message m, IntPtr window, uint min, uint max, uint remove);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, out int value, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr tpm);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref BITMAP bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint wanted, out uint got);
    [DllImport("shell32.dll")] static extern int SHCreateShellItemArrayFromIDLists(uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, out IShellItemArray array);
    [DllImport("shell32.dll")] static extern int SHDoDragDrop(IntPtr window, ComDataObject data, IntPtr source, int effects, out int effect);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern nint SHGetFileInfo(string path, uint attributes, out SHFILEINFO info, int size, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings; public string? lpszProgressTitle;
    }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public ushort biPlanes, biBitCount; public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)]
    struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize; public uint fMask; public IntPtr hwnd, lpVerb, lpParameters, lpDirectory; public int nShow; public uint dwHotKey;
        public IntPtr hIcon, lpTitle, lpVerbW, lpParametersW, lpDirectoryW, lpTitleW; public POINT ptInvoke;
    }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper();
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitor);
        [PreserveSig] int GetMonitorDevicePathCount(out uint count);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out RECT screen);
        void SetBackgroundColor();
        [PreserveSig] int GetBackgroundColor(out int colour);
        void SetPosition();
        [PreserveSig] int GetPosition(out Place place);
    }

    // A ComImport interface cannot inherit its base's slots, so each one repeats them.
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap); }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray { [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result); }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint kind, out IntPtr name);
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint max);
    }
    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint max);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr w, IntPtr l);
    }
    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint max);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr w, IntPtr l);
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr w, IntPtr l, out IntPtr result);
    }

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider { [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IntPtr result); }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        void GetWindow(); void ContextSensitiveHelp(); void InsertMenusSB(); void SetMenuSB(); void RemoveMenusSB(); void SetStatusTextSB();
        void EnableModelessSB(); void TranslateAcceleratorSB(); void BrowseObject(); void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
        [PreserveSig] int QueryActiveShellView(out IntPtr view);
    }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellWindows
    {
        void GetTypeInfoCount(); void GetTypeInfo(); void GetIDsOfNames(); void Invoke();
        void get_Count(); void Item(); void _NewEnum(); void Register(); void RegisterPending(); void Revoke(); void OnNavigate(); void OnActivated();
        [PreserveSig] int FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object location, [MarshalAs(UnmanagedType.Struct)] ref object root, int cls, out int window, int options, out IntPtr dispatch);
    }

    [ComImport, Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView2
    {
        void GetCurrentViewMode(); void SetCurrentViewMode(); void GetFolder();
        [PreserveSig] int Item(int index, out IntPtr pidl);
        [PreserveSig] int ItemCount(uint flags, out int count);
        void Items(); void GetSelectionMarkedItem(); void GetFocusedItem();
        [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT at);
        void GetSpacing(); void GetDefaultSpacing(); void GetAutoArrange(); void SelectItem(); void SelectAndPositionItems();
        void SetGroupBy(); void GetGroupBy(); void SetViewProperty(); void GetViewProperty(); void SetTileViewProperties(); void SetExtendedTileViewProperties();
        void SetText(); void SetCurrentFolderFlags(); void GetCurrentFolderFlags(); void GetSortColumnCount(); void SetSortColumns(); void GetSortColumns();
        [PreserveSig] int GetItem(int index, ref Guid iid, out IntPtr item);
        void GetVisibleItem(); void GetSelectedItem(); void GetSelection(); void GetSelectionState(); void InvokeVerbOnSelection(); void SetViewModeAndIconSize();
        [PreserveSig] int GetViewModeAndIconSize(out uint mode, out int size);
    }
}
