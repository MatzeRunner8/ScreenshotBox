using System.Runtime.InteropServices;
using System.Windows;

namespace ScreenshotBox;

/// <summary>Ein Bildschirm in physischen Pixeln samt DXGI-Zuordnung für ddagrab.</summary>
internal sealed class MonitorInfo
{
    public IntPtr Handle { get; init; }
    public string Device { get; init; } = "";
    public Native.RECT Bounds { get; init; }
    public Native.RECT Work { get; init; }
    public bool Primary { get; init; }
    public double Scale { get; init; } = 1;
    public int Adapter { get; set; }
    public int Output { get; set; }

    public Point ToDip(int px, int py) => new((px - Bounds.Left) / Scale, (py - Bounds.Top) / Scale);
    public Int32Rect Rect => new(Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height);
}

internal static class Monitors
{
    public static List<MonitorInfo> All()
    {
        var list = new List<MonitorInfo>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) =>
        {
            var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (Native.GetMonitorInfo(h, ref mi))
            {
                uint dpi = 96;
                try { Native.GetDpiForMonitor(h, 0, out dpi, out _); } catch { }
                list.Add(new MonitorInfo
                {
                    Handle = h, Device = mi.szDevice, Bounds = mi.rcMonitor, Work = mi.rcWork,
                    Primary = (mi.dwFlags & 1) != 0, Scale = Math.Max(1, dpi) / 96.0,
                });
            }
            return true;
        }, IntPtr.Zero);
        try { Dxgi.Assign(list); } catch (Exception e) { ScreenshotBox.Core.Log.Write("DXGI-Zuordnung: " + e.Message); }
        return list;
    }

    public static MonitorInfo AtCursor(List<MonitorInfo> all)
    {
        Native.GetCursorPos(out var p);
        return all.FirstOrDefault(m => m.Bounds.Contains(p.X, p.Y)) ?? all.First(m => m.Primary);
    }
}

/// <summary>Ordnet jedem Bildschirm Grafikkarte und Ausgang zu (ddagrab zählt Ausgänge je Grafikkarte).</summary>
internal static unsafe class Dxgi
{
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(in Guid riid, out IntPtr factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public Native.RECT Desktop;
        public int Attached;
        public int Rotation;
        public IntPtr Monitor;
    }

    private static void Release(IntPtr p)
    {
        if (p == IntPtr.Zero) return;
        var vt = *(IntPtr**)p;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vt[2])(p);
    }

    public static void Assign(List<MonitorInfo> monitors)
    {
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(iid, out var factory) < 0) return;
        try
        {
            var fvt = *(IntPtr**)factory;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)fvt[12];
            for (uint a = 0; ; a++)
            {
                IntPtr adapter;
                if (enumAdapters1(factory, a, &adapter) < 0) break;
                try
                {
                    var avt = *(IntPtr**)adapter;
                    var enumOutputs = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)avt[7];
                    for (uint o = 0; ; o++)
                    {
                        IntPtr output;
                        if (enumOutputs(adapter, o, &output) < 0) break;
                        try
                        {
                            var ovt = *(IntPtr**)output;
                            var getDesc = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)ovt[7];
                            var buf = Marshal.AllocHGlobal(Marshal.SizeOf<DXGI_OUTPUT_DESC>());
                            try
                            {
                                if (getDesc(output, buf) >= 0)
                                {
                                    var d = Marshal.PtrToStructure<DXGI_OUTPUT_DESC>(buf);
                                    var m = monitors.FirstOrDefault(x => x.Handle == d.Monitor || x.Device == d.DeviceName);
                                    if (m != null) { m.Adapter = (int)a; m.Output = (int)o; }
                                }
                            }
                            finally { Marshal.FreeHGlobal(buf); }
                        }
                        finally { Release(output); }
                    }
                }
                finally { Release(adapter); }
            }
        }
        finally { Release(factory); }
    }
}
