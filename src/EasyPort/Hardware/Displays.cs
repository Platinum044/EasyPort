using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace EasyPort;

internal sealed record DisplayDevice(string Id, string Model, string Name, int Number, bool Internal)
{
    internal int Width
    {
        get; init;
    }
    internal int Height
    {
        get; init;
    }
    internal int RefreshHz
    {
        get; init;
    }
    internal string Connection
    {
        get; init;
    }
}

internal sealed partial class Monitor
{
    private readonly string internalId;
    private readonly bool sac;
    private IntPtr ExternalHandle => internalId == null ? handle :
        throw new NotSupportedException(L.T("内置显示器只支持调节亮度。", "Only brightness can be adjusted on the built-in display."));

    // The GDI index can change after hot-plugging. Keep the full PnP instance
    // path for matching, and acquire a fresh HMONITOR on every open.
    private sealed record Route(string Id, string Model, int Number, IntPtr Logical, string DeviceName);

    // DEVMODEW from wingdi.h. Keep the entire public structure, including
    // space for the unused printer fields. dmDriverExtra remains zero.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DisplayMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public int Width;
        [FieldOffset(176)] public int Height;
        [FieldOffset(184)] public int Frequency;
    }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string deviceName, uint index, ref DisplayMode mode);

    private static List<Route> Routes()
    {
        var handles = new List<IntPtr>();
        Check(EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, dc, rect, data) =>
        {
            handles.Add(h);
            return true;
        }, IntPtr.Zero), "枚举屏幕", "list displays");
        var result = new List<Route>();
        foreach (var logical in handles)
        {
            var info = new MonitorInfo { size = Marshal.SizeOf<MonitorInfo>() };
            Check(GetMonitorInfo(logical, ref info), "识别屏幕", "identify the display");
            var number = int.Parse(info.device.AsSpan(@"\\.\DISPLAY".Length));
            var device = new Device { size = Marshal.SizeOf<Device>() };
            for (uint i = 0; EnumDisplayDevices(info.device, i, ref device, 1); i++)
            {
                if ((device.state & 1) == 0)
                    continue;
                // EDD_GET_DEVICE_INTERFACE_NAME: \\?\DISPLAY#MODEL#INSTANCE#{class GUID}
                var parts = device.id.Split('#');
                if (parts.Length != 4 || !parts[0].Equals(@"\\?\DISPLAY", StringComparison.OrdinalIgnoreCase))
                    continue;
                string model = parts[1].ToUpperInvariant();
                result.Add(new Route($@"DISPLAY\{model}\{parts[2]}".ToUpperInvariant(), model, number, logical, info.device));
            }
        }
        return result;
    }

    private static IEnumerable<ManagementObject> ActiveRows(string className)
    {
        using var search = new ManagementObjectSearcher(@"root\wmi", $"SELECT * FROM {className} WHERE Active=TRUE");
        using var rows = search.Get();
        foreach (ManagementObject row in rows)
            using (row)
                yield return row;
    }

    // WMI appends a provider instance suffix, e.g. DISPLAY\BOE0B69\...&UID4357_0.
    private static string PnpId(ManagementObject row) =>
        Regex.Replace((string)row["InstanceName"], @"_\d+$", "").ToUpperInvariant();

    internal static DisplayDevice[] Enumerate()
    {
        var connections = new Dictionary<string, uint>();
        foreach (var row in ActiveRows("WmiMonitorConnectionParams"))
            connections[PnpId(row)] = (uint)row["VideoOutputTechnology"];

        var names = new Dictionary<string, string>();
        foreach (var row in ActiveRows("WmiMonitorID"))
        {
            if (row["UserFriendlyName"] is not ushort[] chars)
                continue;
            string name = new string(Array.ConvertAll(chars, n => (char)n)).TrimEnd('\0').Trim();
            if (name.Length > 0)
                names[PnpId(row)] = name;
        }

        var displays = new List<DisplayDevice>();
        foreach (var route in Routes().OrderBy(r => r.Number))
        {
            uint connector = connections.GetValueOrDefault(route.Id, uint.MaxValue);
            bool panel = connector is 6 or 11 or 13 or 0x80000000;
            string connection = connector switch
            {
                0 => "VGA",
                1 => L.T("S 视频", "S-Video"),
                2 => L.T("复合视频", "Composite"),
                3 => L.T("分量视频", "Component"),
                4 => "DVI",
                5 => "HDMI",
                6 => "LVDS",
                8 => L.T("D 端子", "D-Terminal"),
                9 => "SDI",
                10 => "DP",
                11 => "eDP",
                12 => "UDI",
                13 => L.T("内嵌 UDI", "Embedded UDI"),
                14 => "SDTV",
                15 => "Miracast",
                16 => L.T("有线间接显示", "Indirect wired"),
                0x80000000 => L.T("内置", "Internal"),
                _ => L.T("未知接口", "Unknown")
            };
            string name = panel ? L.T("内置显示器", "Built-in display") :
                route.Model == Model ? Model : names.GetValueOrDefault(route.Id, route.Model);
            var mode = new DisplayMode { Size = (ushort)Marshal.SizeOf<DisplayMode>() };
            const uint EnumCurrentSettings = 0xFFFFFFFF;
            bool hasMode = EnumDisplaySettingsW(route.DeviceName, EnumCurrentSettings, ref mode);
            displays.Add(new DisplayDevice(route.Id, route.Model, name, route.Number, panel)
            {
                Connection = connection,
                Width = hasMode ? mode.Width : 0,
                Height = hasMode ? mode.Height : 0,
                RefreshHz = hasMode && mode.Frequency > 1 ? mode.Frequency : 0
            });
        }
        return displays.ToArray();
    }

    internal Monitor(DisplayDevice display)
    {
        var routes = Routes();
        var matches = routes.Where(r => r.Id == display.Id).ToArray();
        if (matches.Length == 0)
            throw new InvalidOperationException(L.T($"未找到 {display.Name}，请检查连接和输入源。",
                $"Could not find {display.Name}. Check the connection and input source."));
        if (matches.Length != 1)
            throw new InvalidOperationException(L.T($"检测到多台 {display.Name}，无法唯一定位显示器。",
                $"Multiple displays match {display.Name}. The target is ambiguous."));
        var route = matches[0];
        DisplayName = "DISPLAY" + route.Number;
        sac = route.Model == Model;
        if (display.Internal)
        {
            internalId = route.Id;
            return;
        }

        // DXVA2 does not expose a PnP id for each physical handle in a clone group.
        Check(GetNumberOfPhysicalMonitorsFromHMONITOR(route.Logical, out uint count), "查询物理屏幕", "count physical monitors");
        if (count != 1 || routes.Count(r => r.Logical == route.Logical) != 1)
            throw new InvalidOperationException(L.T("无法单独识别外接屏，请使用扩展模式。",
                "Cannot identify the external monitor individually. Use Extend mode in Windows."));
        Check(GetPhysicalMonitorsFromHMONITOR(route.Logical, 1, out Physical physical), "连接外接屏", "connect to the external monitor");
        handle = physical.handle;
    }

    private int PanelBrightness()
    {
        foreach (var row in ActiveRows("WmiMonitorBrightness"))
        {
            if (PnpId(row) != internalId)
                continue;
            var value = (byte)row["CurrentBrightness"];
            if (value > 100)
                throw new InvalidOperationException(L.T("内置显示器返回的亮度超出范围。", "The built-in display reported an invalid brightness level."));
            return value;
        }
        throw new InvalidOperationException(L.T("该内置显示器未提供 WMI 亮度读数。", "The built-in display does not report brightness through WMI."));
    }

    private void SetPanelBrightness(byte percent)
    {
        foreach (var row in ActiveRows("WmiMonitorBrightnessMethods"))
        {
            if (PnpId(row) != internalId)
                continue;
            using var args = row.GetMethodParameters("WmiSetBrightness");
            args["Timeout"] = 0u;
            args["Brightness"] = percent;
            // The local WmiProv MOF declares void WmiSetBrightness. WMI failures
            // propagate as exceptions. SetBrightness reads the actual value back.
            using var result = row.InvokeMethod("WmiSetBrightness", args, null);
            return;
        }
        throw new InvalidOperationException(L.T("该内置显示器未提供 WMI 亮度调节方法。", "The built-in display does not support brightness control through WMI."));
    }
}
