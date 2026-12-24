using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace EasyPort;

internal sealed record DisplayDevice(string Id, string Model, string Name, int Number, bool Internal)
{
    public int Width => 2560; public int Height => 1440; public int RefreshHz => Internal ? 240 : 144; public string Connection => Internal ? "eDP" : "HDMI";
}

internal sealed partial class Monitor
{
    const string Capabilities =
        "vcp(02 04 05 08 10 12 14(05 08 0B 0C) 16 18 1A 52 60(11 12 0F 10) " +
        "AA(01 02) AC AE B2 B6 C6 C8 C9 D6(01 04 05) DC(00 02 03 05) DF FD)";
    static readonly DisplayDevice Panel = new("fake-internal", "BOE0B69", "内置显示器", 1, true);
    static readonly DisplayDevice External = new("fake-external", Model, "SAC2450", 2, false);
    static uint panelBrightness = 70;
    // Simulated readback, 17 values. High word holds the upper frequency bits.
    static readonly Dictionary<byte, uint> values = new()
    {
        [Brightness] = 100,
        [0x12] = 100,
        [0x14] = 8,
        [0x16] = 41,
        [0x18] = 40,
        [0x1A] = 44,
        [Input] = Hdmi2,
        [0xAA] = 1,
        [0xAC] = 214300,
        [0xAE] = 14470,
        [0xB2] = 1,
        [0xB6] = 3,
        [0xC8] = 0x5605,
        [0xC9] = 0,
        [0xD6] = 1,
        [0xDC] = 0,
        [0xDF] = 0x0201
    };

    internal static int Writes;
    internal static string LastId;
    internal static uint LastSource;
    // Simulates loss of DDC replies after a switch, not a missing physical panel.
    internal static volatile bool Offline;
    internal static volatile bool SourceOnly;
    internal static int Probes;
    internal static void ReturnByButton()
    {
        values[Input] = Hdmi2;
        values[Brightness] = 57;
        Offline = false;
    }
    readonly DisplayDevice device;
    internal readonly string DisplayName;

    internal static DisplayDevice[] Enumerate() => [Panel with { Name = L.T("内置显示器", "Built-in display") }, External];
    internal Monitor() : this(External) { }
    internal Monitor(DisplayDevice selected)
    {
        device = selected;
        DisplayName = $"DISPLAY{device.Number}";
    }

    internal MonitorFeature[] Scan() => ReadValues(ParseCapabilities(device.Internal ? "vcp(10)" : Capabilities));

    internal MonitorFeature[] ReadValues(MonitorFeature[] features)
    {
        foreach (var item in features)
        {
            if (device.Internal)
            {
                if (item.Code != Brightness)
                    throw new NotSupportedException("内置显示器只支持调节亮度。");
                item.Max = 100;
                item.Current = panelBrightness;
                item.Display = $"{panelBrightness}%";
                continue;
            }
            if (!values.TryGetValue(item.Code, out uint value))
                continue;
            if (Offline || (SourceOnly && item.Code != Input))
            {
                item.Current = null;
                item.Display = "读取失败（模拟断开）";
                continue;
            }
            item.Max = item.Code is 0x10 or 0x12 or 0x16 or 0x18 or 0x1A ? 100u : value >> 16;
            uint current = value & 0xFFFF;
            item.Current = current;
            item.Display = item.Code == Input && current is Hdmi1 or Hdmi2
                ? (current == Hdmi1 ? "HDMI 1" : "HDMI 2")
                : FeatureValue(item.Code, current, item.Max);
        }
        return features;
    }

    internal int ReadBrightness(out uint maximum)
    {
        maximum = 100;
        if (device.Internal)
            return (int)panelBrightness;
        if (Offline)
            throw new Win32Exception("读取亮度失败（模拟断开）");
        return (int)values[Brightness];
    }

    internal int SetBrightness(int percent)
    {
        if (percent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(percent));
        if (ReadBrightness(out _) == percent)
            return percent;
        if (device.Internal)
            panelBrightness = (uint)percent;
        else
            values[Brightness] = (uint)percent;
        LastId = device.Id;
        Writes++;
        return percent;
    }

    internal void SetAdvanced(byte code, uint raw)
    {
        if (device.Internal)
            throw new NotSupportedException("内置显示器只支持调节亮度。");
        if (code is not (0x12 or 0x14 or 0x16 or 0x18 or 0x1A))
            throw new ArgumentOutOfRangeException(nameof(code));
        if (Offline)
            throw new Win32Exception("设置失败（模拟断开）");
        values[code] = raw;
        LastId = device.Id;
        Writes++;
    }

    internal uint ReadSource()
    {
        System.Threading.Interlocked.Increment(ref Probes);
        if (device.Internal)
            throw new NotSupportedException("内置显示器没有外部输入。");
        if (Offline)
            throw new Win32Exception("读取输入源失败（模拟断开）");
        return values[Input];
    }

    internal void SwitchTo(uint source)
    {
        if (device.Internal)
            throw new NotSupportedException("内置显示器没有外部输入。");
        values[Input] = LastSource = source;
        LastId = device.Id;
        Writes++;
    }

    public void Dispose()
    {
    }
}
