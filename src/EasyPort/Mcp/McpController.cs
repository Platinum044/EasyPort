using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace EasyPort;

sealed partial class Controller
{
    McpPipe pipe;
    string mcpError = "";

    void SetMcpAccess(McpAccess access)
    {
        mcpError = "";
        if (access == McpAccess.Off)
        {
            prefs.McpAccess = access;
            pipe?.Dispose();
            pipe = null;
            return;
        }
        if (pipe == null)
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            try
            {
                pipe = new McpPipe((method, parameters) =>
                {
                    var reply = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (!queue.TryEnqueue(async () =>
                    {
                        try
                        {
                            reply.SetResult(await HandleToolRequestAsync(method, parameters));
                        }
                        catch (Exception ex) { reply.SetException(ex); }
                    }))
                        throw new McpPipeException(-32603, "EasyPort 正在退出。");
                    return reply.Task;
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                prefs.McpAccess = McpAccess.Off;
                mcpError = L.T($"无法启动 MCP（0x{e.HResult:X8}）。", $"Could not start MCP (0x{e.HResult:X8}).");
                return;
            }
        }
        prefs.McpAccess = access;
    }

    async Task<string> ApplyMcpAsync(Screen panel, byte code, uint raw)
    {
        if (code == 0x60)
            return await SwitchSourceAsync(main, panel, panel.Ports.Single(p => p.Code == raw), null, true);

        pendingLevels[(panel, code)] = raw;
        await ApplyPending();
        return panel.Get(code)?.Current == raw ? null : "显示器未确认调节结果。";
    }
}
