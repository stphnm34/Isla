using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Isla.Services;

/// <summary>A screen whose brightness Isla can change.</summary>
public sealed class BrightnessDisplay
{
    private readonly Action<int> _apply;
    private int _pending = -1;
    private int _working;

    public string Name { get; internal set; }
    /// <summary>GDI device name, e.g. \\.\DISPLAY2 (matches Native.Monitor.Device).</summary>
    public string Device { get; }
    public bool Internal { get; }
    /// <summary>0–100.</summary>
    public int Value { get; internal set; }

    internal BrightnessDisplay(string name, string device, bool isInternal, int value, Action<int> apply)
    {
        Name = name; Device = device; Internal = isInternal; Value = value; _apply = apply;
    }

    /// <summary>Changes brightness off the UI thread; while dragging only the latest value is sent.</summary>
    public void Set(int value)
    {
        Value = Math.Clamp(value, 0, 100);
        Interlocked.Exchange(ref _pending, Value);
        if (Interlocked.Exchange(ref _working, 1) == 1) return;

        Task.Run(() =>
        {
            while (true)
            {
                int v = Interlocked.Exchange(ref _pending, -1);
                if (v < 0)
                {
                    Interlocked.Exchange(ref _working, 0);
                    // A value may have slipped in after the check above.
                    if (Volatile.Read(ref _pending) >= 0 && Interlocked.Exchange(ref _working, 1) == 0) continue;
                    return;
                }
                try { _apply(v); } catch { }
            }
        });
    }
}

/// <summary>
/// Screen brightness: the laptop panel through WMI, external monitors through DDC/CI (when the monitor
/// allows it). Screens that support neither are left out.
/// </summary>
public sealed class BrightnessService
{
    private readonly Dispatcher _dispatcher;
    private ManagementEventWatcher? _watcher;

    public IReadOnlyList<BrightnessDisplay> Displays { get; private set; } = Array.Empty<BrightnessDisplay>();

    /// <summary>Display list found (runs once, shortly after start).</summary>
    public event Action? Ready;
    /// <summary>The laptop panel's brightness changed (brightness keys, Windows). UI thread.</summary>
    public event Action<BrightnessDisplay>? Changed;

    public BrightnessService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public void Start()
    {
        Task.Run(() =>
        {
            var found = Discover();
            _dispatcher.InvokeAsync(() =>
            {
                Displays = found;
                if (found.Any(d => d.Internal)) WatchPanel();
                Ready?.Invoke();
            });
        });
    }

    private List<BrightnessDisplay> Discover()
    {
        var names = DisplayNames.Get();
        var list = new List<BrightnessDisplay>();

        // Laptop panel via WMI.
        int? panel = ReadPanel();
        if (panel is int p)
        {
            var device = names.FirstOrDefault(n => n.Value.Internal).Key ?? "";
            list.Add(new BrightnessDisplay("Laptop", device, true, p, SetPanel));
        }

        // External monitors via DDC/CI.
        foreach (var (device, handle, value) in Ddc.FindAdjustable())
        {
            if (names.TryGetValue(device, out var info) && info.Internal) continue;
            string name = names.TryGetValue(device, out var i) && !string.IsNullOrWhiteSpace(i.Name) ? i.Name : "Monitor";
            list.Add(new BrightnessDisplay(name, device, false, value, v => Ddc.Set(handle, v)));
        }

        // Two monitors with the same name get numbered.
        foreach (var group in list.GroupBy(d => d.Name).Where(g => g.Count() > 1))
        {
            int n = 1;
            foreach (var d in group) d.Name = $"{d.Name} {n++}";
        }
        return list;
    }

    private static int? ReadPanel()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\wmi"),
                new SelectQuery("WmiMonitorBrightness"));
            foreach (ManagementObject o in searcher.Get())
                using (o) return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch { }
        return null;
    }

    private static void SetPanel(int value)
    {
        using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\wmi"),
            new SelectQuery("WmiMonitorBrightnessMethods"));
        foreach (ManagementObject o in searcher.Get())
            using (o) o.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)value });
    }

    private void WatchPanel()
    {
        try
        {
            _watcher = new ManagementEventWatcher(new ManagementScope(@"root\wmi"),
                new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
            _watcher.EventArrived += (_, e) =>
            {
                int value = Convert.ToInt32(e.NewEvent["Brightness"]);
                _dispatcher.InvokeAsync(() =>
                {
                    var panel = Displays.FirstOrDefault(d => d.Internal);
                    if (panel == null || panel.Value == value) return;
                    panel.Value = value;
                    Changed?.Invoke(panel);
                });
            };
            _watcher.Start();
        }
        catch { _watcher = null; }
    }

    // ---- DDC/CI (dxva2) ------------------------------------------------------

    private static class Ddc
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr Handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public int l1, t1, r1, b1, l2, t2, r2, b2;
            public int dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);
        [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
        [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
        [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr handle, out uint min, out uint current, out uint max);
        [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr handle, uint value);

        // Min/max per physical monitor, so 0–100 maps onto the monitor's own range.
        private static readonly Dictionary<IntPtr, (uint Min, uint Max)> Ranges = new();

        public static List<(string Device, IntPtr Handle, int Value)> FindAdjustable()
        {
            var result = new List<(string, IntPtr, int)>();
            var monitors = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) => { monitors.Add(h); return true; }, IntPtr.Zero);

            foreach (var h in monitors)
            {
                var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (!GetMonitorInfo(h, ref info)) continue;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(h, out uint count) || count == 0) continue;
                var physical = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(h, count, physical)) continue;

                foreach (var pm in physical)
                {
                    // Monitors without DDC/CI fail here (and it can be slow, hence the background thread).
                    if (!GetMonitorBrightness(pm.Handle, out uint min, out uint cur, out uint max) || max <= min) continue;
                    lock (Ranges) Ranges[pm.Handle] = (min, max);
                    result.Add((info.szDevice, pm.Handle, (int)Math.Round((cur - min) * 100.0 / (max - min))));
                }
            }
            return result;
        }

        public static void Set(IntPtr handle, int percent)
        {
            (uint min, uint max) range;
            lock (Ranges) if (!Ranges.TryGetValue(handle, out range)) return;
            SetMonitorBrightness(handle, (uint)(range.min + (range.max - range.min) * percent / 100.0));
        }
    }
}

/// <summary>Real monitor names ("MSI MP251") and which screen is the built-in panel, per GDI device name.</summary>
internal static class DisplayNames
{
    private const uint QDC_ONLY_ACTIVE_PATHS = 2;
    private const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    private const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
    private const uint OUTPUT_INTERNAL = 0x80000000;
    private const uint OUTPUT_DISPLAYPORT_EMBEDDED = 11;
    private const uint OUTPUT_UDI_EMBEDDED = 13;

    [StructLayout(LayoutKind.Sequential)] private struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_INFO
    {
        public LUID SourceAdapter; public uint SourceId; public uint SourceModeIdx; public uint SourceStatus;
        public LUID TargetAdapter; public uint TargetId; public uint TargetModeIdx; public uint OutputTechnology;
        public uint Rotation; public uint Scaling; public uint RefreshNum; public uint RefreshDen;
        public uint ScanLineOrdering; public int TargetAvailable; public uint TargetStatus; public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MODE_INFO
    {
        public uint InfoType; public uint Id; public LUID Adapter;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 48)] public byte[] Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HEADER { public int Type; public int Size; public LUID Adapter; public uint Id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SOURCE_NAME
    {
        public HEADER Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TARGET_NAME
    {
        public HEADER Header; public uint Flags; public uint OutputTechnology;
        public ushort ManufactureId; public ushort ProductCode; public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PATH_INFO[] pathArray, ref uint modes, [Out] MODE_INFO[] modeArray, IntPtr topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref SOURCE_NAME info);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref TARGET_NAME info);

    public static Dictionary<string, (string Name, bool Internal)> Get()
    {
        var result = new Dictionary<string, (string, bool)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pc, out uint mc) != 0) return result;
            var paths = new PATH_INFO[pc];
            var modes = new MODE_INFO[mc];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pc, paths, ref mc, modes, IntPtr.Zero) != 0) return result;

            for (int i = 0; i < pc; i++)
            {
                var source = new SOURCE_NAME();
                source.Header = new HEADER { Type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, Size = Marshal.SizeOf<SOURCE_NAME>(), Adapter = paths[i].SourceAdapter, Id = paths[i].SourceId };
                if (DisplayConfigGetDeviceInfo(ref source) != 0) continue;

                var target = new TARGET_NAME();
                target.Header = new HEADER { Type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, Size = Marshal.SizeOf<TARGET_NAME>(), Adapter = paths[i].TargetAdapter, Id = paths[i].TargetId };
                string name = DisplayConfigGetDeviceInfo(ref target) == 0 ? target.FriendlyName : "";

                uint tech = paths[i].OutputTechnology;
                bool isInternal = tech == OUTPUT_INTERNAL || tech == OUTPUT_DISPLAYPORT_EMBEDDED || tech == OUTPUT_UDI_EMBEDDED;
                result[source.GdiName] = (name, isInternal);
            }
        }
        catch { }
        return result;
    }
}
