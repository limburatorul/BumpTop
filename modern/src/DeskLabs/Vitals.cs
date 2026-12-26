using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace DeskLabs;

/// <summary>
/// The computer's readings for the widgets. Taken off the window's thread, a disk or a driver may take its time to answer, and
/// only while a widget that shows them is seen.
/// </summary>
sealed class Vitals
{
    public sealed record Drive(string Root, string Name, long Size, long Free);

    public float? Cpu, Gpu, Memory;
    public IReadOnlyList<Drive> Drives = [];
    /// <summary>Bytes a second over the last minute, oldest first.</summary>
    public readonly List<(double Down, double Up)> Net = [];
    /// <summary>Goes up with every reading.</summary>
    public int Taken;
    public int DrivesRead;

    long _drivesAt = long.MinValue / 2, _netAt;
    long _downWas, _upWas;
    ulong _idleWas, _allWas;

    public async Task Read()
    {
        bool drives = Environment.TickCount64 - _drivesAt > 20_000;
        var (cpu, gpu, memory, down, up, disks) = await Task.Run(() => (CpuNow(), GpuNow(), MemoryNow(), Traffic(out long u), u, drives ? DrivesNow() : null));
        (Cpu, Gpu, Memory) = (cpu, gpu, memory);
        long now = Environment.TickCount64;
        // after a time unseen the first reading is only the start of the next: its average says nothing about now
        if (_netAt > 0 && now - _netAt is > 0 and < 5000 && down >= _downWas && up >= _upWas)
        {
            double seconds = (now - _netAt) / 1000.0;
            Net.Add(((down - _downWas) / seconds, (up - _upWas) / seconds));
            if (Net.Count > 60) Net.RemoveAt(0);
        }
        (_netAt, _downWas, _upWas) = (now, down, up);
        if (disks is not null)
        {
            _drivesAt = now;
            if (!disks.SequenceEqual(Drives)) { Drives = disks; DrivesRead++; }
        }
        Taken++;
    }

    // ---------- the programs ----------

    public sealed record Program(string Name, float Cpu, long Memory);
    /// <summary>The busiest first; a program's processes together.</summary>
    public IReadOnlyList<Program> Programs = [];
    public int ProgramsRead;
    long _programsAt;
    Dictionary<(long, long), long> _worked = [];
    byte[] _list = new byte[1 << 20];

    public async Task ReadPrograms()
    {
        if (_programsAt > 0 && Environment.TickCount64 - _programsAt < 2900) return;
        if (await Task.Run(ProgramsNow) is { } now) { Programs = now; ProgramsRead++; }
    }

    /// <summary>Every process in one question to Windows. Process.GetProcesses would open each, and is refused by many.</summary>
    unsafe List<Program>? ProgramsNow()
    {
        const int processes = 5, tooSmall = unchecked((int)0xC0000004);
        int status, needed;
        while ((status = NtQuerySystemInformation(processes, _list, _list.Length, out needed)) == tooSmall) _list = new byte[needed + (1 << 18)];
        if (status != 0) return null;
        long now = Environment.TickCount64;
        double whole = (now - _programsAt) * 10_000.0 * Environment.ProcessorCount;
        bool first = _programsAt == 0;
        var worked = new Dictionary<(long, long), long>();
        var all = new Dictionary<string, (double Work, long Memory)>(StringComparer.OrdinalIgnoreCase);
        fixed (byte* list = _list)
            for (byte* p = list; ; p += *(uint*)p)
            {
                // SYSTEM_PROCESS_INFORMATION, 64-bit: private memory at 8, start 32, user and kernel time 40 and 48, name 56, id 80
                long id = *(long*)(p + 80), work = *(long*)(p + 40) + *(long*)(p + 48);
                if (id != 0)        // 0 is the time nobody used
                {
                    var who = (id, *(long*)(p + 32));
                    worked[who] = work;
                    string name = new(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2);
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                    var (sum, memory) = all.GetValueOrDefault(name);
                    all[name] = (sum + (_worked.TryGetValue(who, out long was) ? work - was : first ? 0 : work), memory + *(long*)(p + 8));
                }
                if (*(uint*)p == 0) break;
            }
        (_worked, _programsAt) = (worked, now);
        return [.. all.Select(a => new Program(a.Key, first ? 0 : (float)Math.Clamp(a.Value.Work / whole * 100, 0, 100), a.Value.Memory)).OrderByDescending(a => MathF.Round(a.Cpu, 1)).ThenByDescending(a => a.Memory).Take(6)];
    }

    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int what, byte[] into, int size, out int needed);

    /// <summary>The disks in or plugged into this computer; a network's would be asked over the network.</summary>
    static List<Drive> DrivesNow()
    {
        var found = new List<Drive>();
        foreach (var d in DriveInfo.GetDrives())
            try { if (d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady && d.TotalSize > 0) found.Add(new(d.Name, d.VolumeLabel, d.TotalSize, d.TotalFreeSpace)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }      // pulled out just now, or locked by BitLocker
        return found;
    }

    /// <summary>All that went through the adapters that lead somewhere: a virtual switch would count the same bytes again.</summary>
    static long Traffic(out long up)
    {
        long down = up = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                var s = n.GetIPStatistics();
                (down, up) = (down + s.BytesReceived, up + s.BytesSent);
            }
        }
        catch (NetworkInformationException) { }     // an adapter that went away while it was asked
        return down;
    }

    float? CpuNow()
    {
        if (!GetSystemTimes(out ulong idle, out ulong kernel, out ulong user)) return null;
        ulong all = kernel + user, passed = all - _allWas, rested = idle - _idleWas;        // the kernel's time has the idle time in it
        bool first = _allWas == 0;
        (_allWas, _idleWas) = (all, idle);
        return first || passed == 0 ? null : Math.Clamp(100f * (passed - Math.Min(rested, passed)) / passed, 0, 100);
    }

    static float? MemoryNow()
    {
        var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? m.Load : null;
    }

    // ---------- the graphics card: Windows' own counters, the ones Task Manager reads ----------

    IntPtr _query, _engines;

    /// <summary>The busiest of its engines, each the sum of what every program asks of it.</summary>
    unsafe float? GpuNow()
    {
        if (_query == IntPtr.Zero)
        {
            if (PdhOpenQueryW(null, 0, out _query) != 0 || PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _engines) != 0) _engines = IntPtr.Zero;
            else PdhCollectQueryData(_query);
            return null;
        }
        if (_engines == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return null;
        const uint asDouble = 0x200, moreData = 0x800007D2;
        uint size = 0;
        if (PdhGetFormattedCounterArrayW(_engines, asDouble, ref size, out uint count, null) != moreData) return null;
        var bytes = new byte[size];
        var busy = new Dictionary<string, double>();
        fixed (byte* at = bytes)
        {
            if (PdhGetFormattedCounterArrayW(_engines, asDouble, ref size, out count, at) != 0) return null;
            var all = (Counted*)at;
            for (int n = 0; n < count; n++)
            {
                if (all[n].Status != 0) continue;
                string name = new(all[n].Name);        // pid_1234_luid_0x..._0x..._phys_0_eng_3_engtype_3D
                string engine = name[Math.Max(0, name.IndexOf("luid", StringComparison.Ordinal))..];
                busy[engine] = busy.GetValueOrDefault(engine) + all[n].Value;
            }
        }
        return busy.Count == 0 ? 0 : (float)Math.Clamp(busy.Values.Max(), 0, 100);
    }

    [StructLayout(LayoutKind.Sequential)] unsafe struct Counted { public char* Name; public uint Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)] struct MEMORYSTATUSEX { public uint Length, Load; public ulong A, B, C, D, E, F, G; }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, nint user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, nint user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern unsafe uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, byte* items);
}
