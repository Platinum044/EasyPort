using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyPort;

internal sealed record Port(uint Code, string Name);

internal sealed class Screen(DisplayDevice device)
{
    internal readonly DisplayDevice Device = device;
    internal MonitorFeature[] Items = [];
    internal string Note = "";
    internal MonitorFeature Get(byte code) => Items.FirstOrDefault(i => i.Code == code);
    internal Port[] Ports = [];
    internal int Active => Array.FindIndex(Ports, p => p.Code == Get(0x60)?.Current);
    internal bool Adjustable(MonitorFeature f) => f.Current != null &&
        (f.Code is 0x10 or 0x12 or 0x16 or 0x18 or 0x1A || f.Code == 0x14 && f.Choices.Length > 0 ||
         f.Code == 0x60 && Ports.Length > 0);

    internal static Port[] DiscoverPorts(DisplayDevice device, MonitorFeature source)
    {
        if (source == null)
            return [];
        // The SAC2450 exposes two usable HDMI inputs under non-standard values.
        // Keep the firmware list untouched for the scan report.
        if (device.Model == Monitor.Model)
            return [new(0x05, "HDMI 1"), new(0x06, "HDMI 2")];
        return source.Choices.Distinct().Select(code => new Port(code, code switch
        {
            0x01 => "VGA 1",
            0x02 => "VGA 2",
            0x03 => "DVI 1",
            0x04 => "DVI 2",
            0x05 => L.T("复合 1", "Composite 1"),
            0x06 => L.T("复合 2", "Composite 2"),
            0x07 => L.T("S 视频 1", "S-Video 1"),
            0x08 => L.T("S 视频 2", "S-Video 2"),
            >= 0x09 and <= 0x0B => L.T("调谐器 ", "Tuner ") + (code - 8),
            >= 0x0C and <= 0x0E => L.T("分量 ", "Component ") + (code - 11),
            0x0F => "DP 1",
            0x10 => "DP 2",
            0x11 => "HDMI 1",
            0x12 => "HDMI 2",
            _ => L.T($"端口 0x{code:X2}", $"Port 0x{code:X2}")
        })).ToArray();
    }

    internal Port[] Visible(Preferences prefs) =>
        prefs.ExcludedPorts.TryGetValue(Device.Id, out var hidden)
            ? Ports.Where(p => !hidden.Contains(p.Code)).ToArray() : Ports;
    internal void UpdateSourceName()
    {
        var source = Get(0x60);
        if (source?.Current != null && Active >= 0)
            source.Display = Ports[Active].Name;
    }

    internal Port Target(Preferences prefs)
    {
        uint saved = prefs.QuickTargets.GetValueOrDefault(Device.Id);
        var visible = Visible(prefs);
        return visible.FirstOrDefault(p => p.Code == saved) ?? visible.FirstOrDefault();
    }

    internal void Read(bool full)
    {
        Note = "";
        try
        {
            using var monitor = new Monitor(Device);
            if (full || Items.Length == 0)
            {
                Items = monitor.Scan();
                Ports = DiscoverPorts(Device, Get(0x60));
            }
            else
            {
                monitor.ReadValues(Items.Where(f => f.Code is 0x10 or 0x60).ToArray());
            }
            UpdateSourceName();
            if (!Items.Any(i => i.Current != null))
                Note = L.T("未收到显示器回应，请检查连接、输入源和 DDC/CI。", "No response from the monitor. Check the connection, input source and DDC/CI settings.");
            else if (!Device.Internal && Get(0x60) != null && Get(0x60).Current == null)
                Note = L.T("输入源未响应。", "The monitor did not report its input source.");
        }
        catch (Exception ex)
        {
            Items = [];
            Ports = [];
            Note = ex.Message;
        }
    }
}
