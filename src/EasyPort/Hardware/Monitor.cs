using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace EasyPort
{
    internal sealed partial class Monitor
    {
        private readonly IntPtr handle;
        internal readonly string DisplayName;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfo
        {
            public int size, left, top, right, bottom, workLeft, workTop, workRight, workBottom, flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Device
        {
            public int size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string description;
            public int state;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string key;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        struct Physical
        {
            public IntPtr handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string description;
        }

        delegate bool EnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr rect, EnumProc callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string name, uint i, ref Device device, uint flags);
        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, out Physical physical);
        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool DestroyPhysicalMonitor(IntPtr physical);
        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr physical, byte vcp, out uint type, out uint value, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool SetVCPFeature(IntPtr physical, byte vcp, uint value);
        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetCapabilitiesStringLength(IntPtr physical, out uint length);
        [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr physical, StringBuilder text, uint length);

        static void Check(bool ok, string operationZh, string operationEn)
        {
            if (!ok)
            {
                int code = Marshal.GetLastWin32Error();
                string message = L.T($"{operationZh}失败（0x{code:X8}）", $"Could not {operationEn} (0x{code:X8}).");
                const int InvalidDdcciMessageCommand = unchecked((int)0xC0262589);
                if (code == InvalidDdcciMessageCommand)
                    message += L.T("。DDC/CI 回复无效。请确认显示器已选中本机输入并开启 DDC/CI，然后重新扫描。",
                        " Invalid DDC/CI response. Check that the monitor is displaying this PC and DDC/CI is enabled, then rescan.");
                throw new Win32Exception(code, message);
            }
        }

        internal MonitorFeature[] Scan()
        {
            if (internalId != null)
                return ReadValues([new MonitorFeature { Code = Brightness, Name = L.T("亮度", "Brightness"), Choices = [] }]);
            Check(GetCapabilitiesStringLength(handle, out uint length), "获取功能列表长度", "get the length of the capabilities list");
            var text = new StringBuilder(checked((int)length));
            Check(CapabilitiesRequestAndCapabilitiesReply(handle, text, length), "读取显示器功能", "read monitor capabilities");
            return ReadValues(ParseCapabilities(text.ToString()));
        }

        internal MonitorFeature[] ReadValues(MonitorFeature[] features)
        {
            if (internalId != null)
            {
                foreach (var item in features)
                {
                    if (item.Code != Brightness)
                        throw new NotSupportedException(L.T("内置显示器只支持调节亮度。", "Only brightness can be adjusted on the built-in display."));
                    item.Current = (uint)ReadBrightness(out item.Max);
                    item.Display = $"{item.Current}%";
                }
                return features;
            }
            foreach (var item in features)
            {
                bool continuous = item.Code is 0x10 or 0x12 or 0x16 or 0x18 or 0x1A;
                if (!continuous && item.Code is not (0x14 or 0x60 or 0xAA or 0xAC or 0xAE or 0xB2 or 0xB6 or 0xC8 or 0xC9 or 0xD6 or 0xDC or 0xDF))
                    continue;
                item.Current = null;
                if (!GetVCPFeatureAndVCPFeatureReply(handle, item.Code, out _, out uint current, out uint maximum))
                {
                    int error = Marshal.GetLastWin32Error();
                    item.Display = L.T($"读取失败（0x{error:X8}）", $"Read failed (0x{error:X8})");
                    continue;
                }
                item.Max = maximum;
                if (continuous && (maximum == 0 || current > maximum))
                {
                    item.Display = L.T($"读取失败（范围异常 {current}/{maximum}）", $"Invalid reading ({current}/{maximum})");
                    continue;
                }
                item.Current = current;
                item.Display = sac && item.Code == Input && current is Hdmi1 or Hdmi2
                    ? (current == Hdmi1 ? "HDMI 1" : "HDMI 2")
                    : FeatureValue(item.Code, current, maximum);
            }
            return features;
        }

        // The caller converts to raw units using the latest scan's Max or Choices.
        internal void SetAdvanced(byte code, uint raw)
        {
            if (code is not (0x12 or 0x14 or 0x16 or 0x18 or 0x1A))
                throw new ArgumentOutOfRangeException(nameof(code));
            Check(SetVCPFeature(ExternalHandle, code, raw), $"设置 VCP 0x{code:X2}", $"set VCP 0x{code:X2}");
        }

        internal uint ReadSource()
        {
            uint type, value, max;
            Check(GetVCPFeatureAndVCPFeatureReply(ExternalHandle, Input, out type, out value, out max), "读取输入源", "read the input source");
            return value;
        }

        internal void SwitchTo(uint source)
        {
            Check(SetVCPFeature(ExternalHandle, Input, source), "切换输入源", "switch inputs");
        }

        internal int ReadBrightness(out uint maximum)
        {
            if (internalId != null)
            {
                maximum = 100;
                return PanelBrightness();
            }
            uint type, current;
            Check(GetVCPFeatureAndVCPFeatureReply(handle, Brightness, out type, out current, out maximum), "读取亮度", "read brightness");
            if (maximum == 0 || current > maximum)
                throw new InvalidOperationException(L.T("屏幕返回的亮度超出范围。", "The monitor reported an invalid brightness level."));
            return (int)Math.Round(current * 100.0 / maximum);
        }

        internal int SetBrightness(int percent)
        {
            if (percent < 0 || percent > 100)
                throw new ArgumentOutOfRangeException("percent");
            uint max;
            if (ReadBrightness(out max) == percent)
                return percent;
            if (internalId != null)
                SetPanelBrightness((byte)percent);
            else
            {
                uint raw = (uint)Math.Round(percent * (double)max / 100.0);
                Check(SetVCPFeature(handle, Brightness, raw), "设置亮度", "set brightness");
            }
            Thread.Sleep(120);
            return ReadBrightness(out max);
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
                Check(DestroyPhysicalMonitor(handle), "释放屏幕连接", "release the monitor connection");
        }
    }
}
