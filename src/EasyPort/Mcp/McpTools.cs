using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading.Tasks;

namespace EasyPort;

sealed partial class Controller
{
    static readonly Dictionary<string, byte> levelCodes = new()
    {
        ["brightness"] = 0x10,
        ["contrast"] = 0x12,
        ["red_gain"] = 0x16,
        ["green_gain"] = 0x18,
        ["blue_gain"] = 0x1A
    };
    static readonly JsonSerializerOptions toolText = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    static JsonElement ListTools(bool control)
    {
        var monitor = new
        {
            type = "integer",
            minimum = 1,
            description = "list_monitors 返回的显示器编号"
        };
        var byteCode = new
        {
            type = "integer",
            minimum = 0,
            maximum = 255,
            description = "get_monitor 返回的十进制选项码"
        };
        var tools = new List<object>();
        void Add(string name, string description, object properties, bool readOnly)
        {
            if (!readOnly && !control)
                return;
            string[] required = JsonSerializer.SerializeToElement(properties).EnumerateObject().Select(p => p.Name).ToArray();
            tools.Add(new
            {
                name,
                description,
                inputSchema = new
                {
                    type = "object",
                    properties,
                    required,
                    additionalProperties = false
                },
                annotations = new
                {
                    readOnlyHint = readOnly,
                    destructiveHint = !readOnly,
                    openWorldHint = false
                }
            });
        }
        Add("list_monitors", "列出 EasyPort 最近识别的显示器、编号、亮度与当前输入。", new
        {
        }, true);
        Add("get_monitor", "查询指定显示器的功能、读数快照、可用色温预设和输入端口。列出端口不代表有信号。", new
        {
            monitor
        }, true);
        Add("set_level", "按百分比调节单台显示器的亮度、对比度或某一颜色增益。", new
        {
            monitor,
            setting = new
            {
                type = "string",
                @enum = levelCodes.Keys
            },
            percent = new
            {
                type = "integer",
                minimum = 0,
                maximum = 100
            }
        }, false);
        Add("set_color_preset", "应用该显示器支持的色温预设。", new
        {
            monitor,
            preset = byteCode
        }, false);
        Add("switch_input", "切换输入源，遵循 EasyPort 的确认设置。画面可能变黑，可能需要机身按键切回。", new
        {
            monitor,
            port = byteCode
        }, false);
        return JsonSerializer.SerializeToElement(new
        {
            tools
        });
    }

    static JsonElement ToolResult(object value, bool isError = false) =>
        JsonSerializer.SerializeToElement(new
        {
            content = new[] { new { type = "text", text = value is string message ? message : JsonSerializer.Serialize(value, toolText) } },
            isError
        });

    object MonitorSummary(Screen s) => new
    {
        monitor = s.Device.Number,
        name = prefs.Name(s.Device),
        model = s.Device.Model,
        builtIn = s.Device.Internal,
        connection = s.Device.Connection,
        width = s.Device.Width,
        height = s.Device.Height,
        refreshHz = s.Device.RefreshHz,
        brightness = s.Get(0x10)?.Display,
        input = s.Get(0x60)?.Display,
        port = s.Get(0x60)?.Current
    };

    async Task<JsonElement> HandleToolRequestAsync(string method, JsonElement parameters)
    {
        if (quitting || prefs.McpAccess == McpAccess.Off)
            throw new McpPipeException(-32603, "EasyPort 的 MCP 访问已关闭。");
        bool control = prefs.McpAccess == McpAccess.Control;
        if (method == "tools/list")
            return ListTools(control);
        if (!parameters.TryGetProperty("name", out var key) || key.ValueKind != JsonValueKind.String)
            throw new McpPipeException(-32602, "缺少工具名称。");
        string name = key.GetString();
        int count = name switch
        {
            "list_monitors" => 0,
            "get_monitor" => 1,
            "set_level" => 3,
            "set_color_preset" or "switch_input" => 2,
            _ => throw new McpPipeException(-32602, "未知的 EasyPort 工具。")
        };
        if (count > 1 && !control)
            return ToolResult("当前 MCP 权限为只读。", true);
        var args = parameters.TryGetProperty("arguments", out var supplied) ? supplied : JsonSerializer.SerializeToElement(new
        {
        });
        if (args.ValueKind != JsonValueKind.Object || args.EnumerateObject().Count() != count)
            throw new McpPipeException(-32602, "参数不符合工具定义。");
        int Number(string field, int min, int max)
        {
            if (!args.TryGetProperty(field, out var v) || v.ValueKind != JsonValueKind.Number ||
               !v.TryGetInt32(out int n) || n < min || n > max)
                throw new McpPipeException(-32602, $"{field} 必须是 {min} 至 {max} 的整数。");
            return n;
        }

        if (busy || asking || timer.IsRunning)
            return ToolResult("EasyPort 正在处理其他操作，请稍后重试。", true);
        if (name == "list_monitors")
            return ToolResult(new
            {
                monitors = screens.Select(MonitorSummary)
            });
        int number = Number("monitor", 1, int.MaxValue);
        var matches = screens.Where(s => s.Device.Number == number).ToArray();
        if (matches.Length != 1)
            return ToolResult("无法唯一定位显示器，请用 list_monitors 核对编号。", true);
        var panel = matches[0];
        if (name == "get_monitor")
        {
            var presets = panel.Get(0x14)?.Choices ?? [];
            return ToolResult(new
            {
                display = MonitorSummary(panel),
                features = panel.Items.Select(f => new { code = f.Code, name = f.Name, value = f.Display, raw = f.Current, adjustable = panel.Adjustable(f) }),
                presets = presets.Select(value => new { preset = value, name = Monitor.FeatureValue(0x14, value) }),
                ports = panel.Ports.Select(p => new { port = p.Code, name = p.Name, active = p.Code == panel.Get(0x60)?.Current })
            });
        }

        byte code;
        if (name == "set_level")
        {
            if (!args.TryGetProperty("setting", out var level) || level.ValueKind != JsonValueKind.String ||
               !levelCodes.TryGetValue(level.GetString(), out code))
                throw new McpPipeException(-32602, "不支持该调节项。");
        }
        else
            code = name == "switch_input" ? (byte)0x60 : (byte)0x14;
        var item = panel.Get(code);
        if (item == null || !panel.Adjustable(item))
            return ToolResult("该显示器当前不支持此操作。", true);
        uint raw = code switch
        {
            0x60 => (uint)Number("port", 0, 255),
            0x14 => (uint)Number("preset", 0, 255),
            _ => (uint)Math.Round(Number("percent", 0, 100) * item.Max / 100.0)
        };
        if (code == 0x60 && !panel.Ports.Any(p => p.Code == raw) || code == 0x14 && !item.Choices.Contains(raw))
            throw new McpPipeException(-32602, "请使用 get_monitor 返回的端口或预设。");
        string error = await ApplyMcpAsync(panel, code, raw);
        return error != null ? ToolResult(error, true) : ToolResult(new
        {
            monitor = number,
            setting = item.Name,
            value = item.Display,
            raw = item.Current
        });
    }
}
