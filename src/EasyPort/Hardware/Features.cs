using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace EasyPort
{
    internal sealed class MonitorFeature
    {
        internal byte Code;
        internal string Name;
        internal string Display = L.T("仅声明", "Declared only");
        internal uint? Current;
        internal uint Max;
        internal uint[] Choices;
    }

    internal sealed partial class Monitor : IDisposable
    {
        internal const string Model = "SAC2450";
        internal const uint Hdmi1 = 0x05, Hdmi2 = 0x06;
        private const byte Brightness = 0x10, Input = 0x60;

        // Capability values are hexadecimal. The nested list after a code belongs to
        // that feature and is never a list of additional features to query.
        internal static MonitorFeature[] ParseCapabilities(string text)
        {
            var start = Regex.Match(text, @"\bvcp\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!start.Success)
                throw new FormatException(L.T("显示器未提供 VCP 功能列表。", "The monitor did not report a VCP feature list."));
            int pos = start.Index + start.Length;
            bool Take(char token)
            {
                while (pos < text.Length && char.IsWhiteSpace(text[pos]))
                    pos++;
                if (pos >= text.Length || text[pos] != token)
                    return false;
                pos++;
                return true;
            }
            byte HexByte()
            {
                if (pos + 2 > text.Length || !byte.TryParse(text.AsSpan(pos, 2),
                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte value))
                    throw new FormatException(L.T($"显示器 VCP 列表在第 {pos + 1} 个字符处格式无效。", $"Invalid monitor VCP list at character {pos + 1}."));
                pos += 2;
                return value;
            }

            var features = new List<MonitorFeature>();
            while (!Take(')'))
            {
                byte code = HexByte();
                var choices = new List<uint>();
                if (Take('('))
                    while (!Take(')'))
                        choices.Add(HexByte());
                string name = code switch
                {
                    0x02 => L.T("控制值更新状态", "Control update status"),
                    0x04 => L.T("恢复出厂设置", "Factory reset"),
                    0x05 => L.T("重置亮度和对比度", "Reset brightness and contrast"),
                    0x08 => L.T("重置颜色", "Reset colors"),
                    0x10 => L.T("亮度", "Brightness"),
                    0x12 => L.T("对比度", "Contrast"),
                    0x14 => L.T("色温预设", "Color temperature preset"),
                    0x16 => L.T("红色增益", "Red gain"),
                    0x18 => L.T("绿色增益", "Green gain"),
                    0x1A => L.T("蓝色增益", "Blue gain"),
                    0x52 => L.T("控制项变更队列", "Control change queue"),
                    0x60 => L.T("输入源", "Input source"),
                    0xAA => L.T("屏幕方向", "Screen orientation"),
                    0xAC => L.T("水平扫描频率", "Horizontal frequency"),
                    0xAE => L.T("垂直刷新率", "Vertical refresh rate"),
                    0xB2 => L.T("子像素排列", "Subpixel layout"),
                    0xB6 => L.T("显示技术", "Display technology"),
                    0xC6 => L.T("应用程序启用密钥", "Application enable key"),
                    0xC8 => L.T("显示控制器类型", "Display controller type"),
                    0xC9 => L.T("固件版本", "Firmware version"),
                    0xD6 => L.T("电源模式", "Power mode"),
                    0xDC => L.T("图像模式", "Picture mode"),
                    0xDF => L.T("MCCS 版本", "MCCS version"),
                    0xFD => L.T("厂商自定义功能", "Vendor-specific feature"),
                    _ => L.T($"未知功能 0x{code:X2}", $"Unknown feature 0x{code:X2}")
                };
                features.Add(new MonitorFeature { Code = code, Name = name, Choices = choices.ToArray() });
            }
            return features.ToArray();
        }

        internal static string FeatureValue(byte code, uint value, uint max = 0) => (code, value) switch
        {
            (0x10 or 0x12 or 0x16 or 0x18 or 0x1A, _) when max > 0 => $"{Math.Round(value * 100.0 / max)}%",
            (0x14, 0x05) => "6500 K",
            (0x14, 0x08) => "9300 K",
            (0x14, 0x0B) => L.T("用户 1", "User 1"),
            (0x14, 0x0C) => L.T("用户 2", "User 2"),
            (0x60, 0x11) => "HDMI 1",
            (0x60, 0x12) => "HDMI 2",
            (0x60, 0x0F) => "DisplayPort 1",
            (0x60, 0x10) => "DisplayPort 2",
            (0xAA, 1) => "0°",
            (0xAA, 2) => "90°",
            (0xAC or 0xAE, _) when ((max << 16) | value) is 0 or uint.MaxValue => L.T("未同步", "Not synchronized"),
            (0xAC, _) => $"{((max << 16) | value) / 1000.0:0.###} kHz",
            (0xAE, _) => $"{((max << 16) | value) / 100.0:0.##} Hz",
            (0xB2, 1) => L.T("RGB 垂直条纹", "RGB vertical stripes"),
            (0xB6, 3) => L.T("有源矩阵 LCD", "Active-matrix LCD"),
            (0xC8, _) when (value & 255) == 5 => L.T($"MStar（0x{value:X4}）", $"MStar (0x{value:X4})"),
            (0xC9, _) => $"{value >> 8}.{value & 255}",
            (0xD6, 1) => L.T("开启", "On"),
            (0xD6, 4) => L.T("关闭", "Off"),
            (0xD6, 5) => L.T("关机指令", "Power-off command"),
            (0xDC, 0) => L.T("标准", "Standard"),
            (0xDC, 2) => L.T("混合", "Mixed"),
            (0xDC, 3) => L.T("电影", "Movie"),
            (0xDC, 5) => L.T("游戏", "Game"),
            (0xDF, _) => $"{value >> 8}.{value & 255}",
            _ => $"0x{value:X2}"
        };
    }
}
