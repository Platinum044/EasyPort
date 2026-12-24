using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace EasyPort;

internal static class Cli
{
    private const string Usage =
        "EasyPort.exe --list\n" +
        "EasyPort.exe [--monitor N] --status | --scan | --brightness 0..100 | --hdmi 1|2 | --input 0xNN\n" +
        "用 --list 查看当前屏幕编号，用 --scan 查看允许的输入码。切换命令直接执行，目标无信号时可能需用机身按键切回。";

    private static int Reject(string reason)
    {
        Console.WriteLine("ERROR " + reason);
        return 2;
    }

    private static string SourceName(DisplayDevice display, uint code) => (display.Model, code) switch
    {
        (Monitor.Model, Monitor.Hdmi1) => "HDMI 1",
        (Monitor.Model, Monitor.Hdmi2) => "HDMI 2",
        _ => Monitor.FeatureValue(0x60, code)
    };

    private static int Scan(Monitor monitor, DisplayDevice display)
    {
        Console.WriteLine($"{display.Name} {monitor.DisplayName}");
        foreach (var item in monitor.Scan())
        {
            Console.WriteLine($"0x{item.Code:X2} {item.Name}  {item.Display}");
            if (item.Code != 0x60)
                continue;
            var ports = Screen.DiscoverPorts(display, item);
            string raw = item.Current.HasValue ? $"0x{item.Current:X2}" : "未知";
            string declared = string.Join(", ", item.Choices.Select(c => $"0x{c:X2}"));
            string allowed = string.Join(", ", ports.Select(p => $"0x{p.Code:X2} ({p.Name})"));
            Console.WriteLine($"  当前原始值 {raw}，显示器声明值 {(declared.Length == 0 ? "无" : declared)}");
            Console.WriteLine($"  --input 可用值 {(allowed.Length == 0 ? "无" : allowed)}。列出接口不代表当前有信号。");
        }
        return 0;
    }

    // In PowerShell, pipe the WinExe's output to Out-Host to wait for completion.
    internal static int RunCommand(string[] args)
    {
        if (args is ["--list"])
        {
            foreach (var d in Monitor.Enumerate())
            {
                string name = d.Name == d.Model ? d.Name : $"{d.Name} ({d.Model})";
                Console.WriteLine($"--monitor {d.Number}  {name}  {(d.Internal ? "WMI" : "DDC/CI")}");
            }
            return 0;
        }

        int number = 0;
        int at = Array.IndexOf(args, "--monitor");
        if (at >= 0)
        {
            if (at + 1 >= args.Length || at != 0 && at != args.Length - 2 ||
                !int.TryParse(args[at + 1], NumberStyles.None, CultureInfo.InvariantCulture, out number) || number <= 0)
                return Reject(Usage);
            args = at == 0 ? args[2..] : args[..^2];
        }

        int level = 0;
        uint input = 0;
        bool valid = args switch
        {
            ["--status"] or ["--scan"] or ["--hdmi", "1" or "2"] => true,
            ["--brightness", var percent] => int.TryParse(percent, NumberStyles.None, CultureInfo.InvariantCulture,
                out level) && level <= 100,
            ["--input", var raw] => raw.Length == 4 && raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                uint.TryParse(raw.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out input),
            _ => false
        };
        if (!valid)
            return Reject(Usage);

        var displays = Monitor.Enumerate();
        var targets = number > 0 ? displays.Where(d => d.Number == number).ToArray()
                                 : displays.Where(d => !d.Internal && d.Model == Monitor.Model).ToArray();
        if (number == 0 && targets.Length == 0)
            targets = displays.Where(d => !d.Internal).ToArray();
        if (targets.Length != 1)
            return Reject("无法唯一定位目标。请用 --list 核对屏幕编号并指定 --monitor N。");

        var display = targets[0];
        using var monitor = new Monitor(display);
        if (args[0] == "--scan")
            return Scan(monitor, display);
        if (args[0] == "--status")
        {
            int brightness = monitor.ReadBrightness(out _);
            string status = $"{display.Model} {monitor.DisplayName} brightness={brightness}%";
            if (!display.Internal)
            {
                uint source = monitor.ReadSource();
                status += $" input={SourceName(display, source)} vcp=0x{source:X2}";
            }
            Console.WriteLine(status);
            return 0;
        }
        if (args[0] == "--brightness")
        {
            int actual = monitor.SetBrightness(level);
            Console.WriteLine($"brightness={actual}%");
            return actual == level ? 0 : 3;
        }

        if (display.Internal)
            return Reject("内置显示器没有可切换的输入源。");
        var feature = monitor.Scan().FirstOrDefault(f => f.Code == 0x60);
        var ports = Screen.DiscoverPorts(display, feature);
        var port = args[0] == "--hdmi"
            ? ports.FirstOrDefault(p => p.Name == "HDMI " + args[1])
            : ports.FirstOrDefault(p => p.Code == input);
        if (port == null)
            return Reject("此显示器未提供该输入选项。请用 --scan 查看可用码。");

        monitor.SwitchTo(port.Code);
        Thread.Sleep(1600);
        try
        {
            uint actual = monitor.ReadSource();
            bool confirmed = actual == port.Code;
            string name = ports.FirstOrDefault(p => p.Code == actual)?.Name ?? $"0x{actual:X2}";
            Console.WriteLine($"requested={port.Name} current={name} vcp=0x{actual:X2} " +
                (confirmed ? "已确认输入码。" : "已发送指令，未确认切换。"));
            return confirmed ? 0 : 3;
        }
        catch (Win32Exception error)
        {
            Console.WriteLine($"已发送 {port.Name} 指令，回读失败（0x{error.NativeErrorCode:X8}）。可用显示器按键切回。");
            return 3;
        }
    }
}
