using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EasyPort;

sealed partial class Controller
{
    internal Preferences prefs = Preferences.Open();
    internal Screen[] screens = [];
    string scanFault = "", saveFault = "";
    internal string fault => string.Join("\n", new[] { scanFault, saveFault }.Where(t => t.Length > 0));
    bool busy;
    readonly DispatcherQueueTimer timer;
    readonly DispatcherQueueTimer returnTimer;
    readonly Dictionary<(Screen Screen, byte Code), uint> pendingLevels = new();
    [DllImport("user32.dll")] static extern short GetKeyState(int key);

    internal Controller(EventWaitHandle reopen)
    {
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        returnTimer = dispatcher.CreateTimer();
        returnTimer.Interval = TimeSpan.FromSeconds(2);
        returnTimer.IsRepeating = false;
        returnTimer.Tick += (s, e) => CheckReturns();
        reopenWait = ThreadPool.RegisterWaitForSingleObject(reopen,
            (state, timeout) => dispatcher.TryEnqueue(ShowMain), null, Timeout.Infinite, false);
        timer = dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(200);
        timer.Tick += (s, e) =>
        {
            if (GetKeyState(1) < 0)
                return;
            timer.Stop();
            FlushLevels();
        };
    }

    void Save()
    {
        try
        {
            prefs.Save();
            saveFault = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            saveFault = L.T("设置未保存，重启后将恢复之前的设置和权限。", "Changes could not be saved. Previous settings and permissions will apply on restart. ") + e.Message;
        }
    }

    void Render()
    {
        SyncHotkeys();
        UpdateReturnChecks();
        settings.Refresh();
        popup.Refresh();
    }

    void Scan(bool full)
    {
        if (!busy && !asking && !timer.IsRunning)
            ReadAll(full);
    }

    async void ReadAll(bool full)
    {
        busy = true;
        settings.Loading(true);
        popup.Loading(true);
        try
        {
            var previous = screens;
            var devices = await Task.Run(Monitor.Enumerate);
            var found = devices.Select(d => new Screen(d)).ToArray();
            await Task.WhenAll(found.Select(panel => Task.Run(() =>
            {
                var old = previous.FirstOrDefault(f => f.Device.Id == panel.Device.Id);
                if (!full && old != null && !returnChecks.ContainsKey(panel.Device.Id))
                {
                    panel.Items = old.Items;
                    panel.Ports = old.Ports;
                }
                panel.Read(full);
            })));
            screens = found;
            scanFault = found.Length == 0 ? L.T("没有找到活动显示器。", "No active displays found.") : "";
        }
        catch (Exception e) { screens = []; scanFault = L.T("识别显示器失败。", "Could not detect displays. ") + e.Message; }
        finally
        {
            busy = false;
            settings.Loading(false);
            popup.Loading(false);
            Render();
        }
    }

    void ScheduleLevel(Screen panel, MonitorFeature feature, int percent)
    {
        if (busy || asking)
            return;
        pendingLevels[(panel, feature.Code)] = (uint)Math.Round(percent * feature.Max / 100.0);
        timer.Stop();
        timer.Start();
    }

    async void FlushLevels()
    {
        await ApplyPending();
    }

    async void RequestSource(Window host, Screen panel, Port port, Action accepted = null)
    {
        if (busy || asking)
            return;
        await SwitchSourceAsync(host, panel, port, accepted, false);
    }

    async Task<string> SwitchSourceAsync(Window host, Screen panel, Port port, Action accepted, bool fromMcp)
    {
        timer.Stop();
        if (panel.Get(0x60)?.Current == port.Code)
        {
            await ApplyPending();
            return null;
        }
        if (prefs.ConfirmInput)
        {
            asking = true;
#if !TEST
            if (fromMcp)
                ActivateMain();
#endif
            var old = panel.Active >= 0 ? panel.Ports[panel.Active].Name : L.T("本机接口", "this computer’s input");
            var prompt = new ContentDialog
            {
                XamlRoot = host.Content.XamlRoot,
                Title = fromMcp ? L.T($"允许 MCP 切换到 {port.Name}？", $"Allow MCP to switch to {port.Name}?") : L.T($"切换到 {port.Name}？", $"Switch to {port.Name}?"),
                Content = L.T($"{prefs.Name(panel.Device)} 可能黑屏，需用显示器按键选回 {old}。", $"{prefs.Name(panel.Device)} may go blank. You may need the buttons on the display to return to {old}."),
                PrimaryButtonText = L.T("切换", "Switch"),
                CloseButtonText = L.T("取消", "Cancel"),
                DefaultButton = ContentDialogButton.Close
            };
#if MOCK
            testDialog=prompt;
#endif
            ContentDialogResult result;
            try
            {
                result = await prompt.ShowAsync();
            }
            finally { asking = false; }
            if (result != ContentDialogResult.Primary)
            {
                await ApplyPending();
                return L.T("用户已取消切换。", "Input change cancelled.");
            }
        }
        if (fromMcp && (quitting || prefs.McpAccess != McpAccess.Control))
            return L.T("调节权限已关闭。", "Control permission revoked.");
        accepted?.Invoke();
        var controls = panel.Items.Where(panel.Adjustable).Select(f => f.Code).ToArray();
        returnChecks.TryAdd(panel.Device.Id, new ReturnCheck(panel.Device, panel.Get(0x60)?.Current, controls));
        pendingLevels[(panel, 0x60)] = port.Code;
        await ApplyPending();
        return panel.Get(0x60)?.Current == port.Code ? null : L.T("未能确认切换，请检查显示器当前输入。", "Check the input on the display. The switch could not be confirmed.");
    }

    async Task ApplyPending()
    {
        timer.Stop();
        busy = true;
        settings.Loading(true);
        popup.Loading(true);
        try
        {
            foreach (var display in pendingLevels.Keys.Select(k => k.Screen).Distinct())
                display.Note = "";
            foreach (var ((panel, code), raw) in pendingLevels)
                await WriteValue(panel, code, raw);
        }
        finally
        {
            pendingLevels.Clear();
            busy = false;
            settings.Loading(false);
            popup.Loading(false);
            Render();
        }
    }

    static async Task WriteValue(Screen panel, byte code, uint raw)
    {
        var item = panel.Get(code);
        bool sent = false;
        try
        {
            await Task.Run(() =>
            {
                using var device = new Monitor(panel.Device);
                if (code == 0x10)
                {
                    var actual = device.SetBrightness((int)Math.Round(raw * 100.0 / item.Max));
                    item.Current = (uint)Math.Round(actual * item.Max / 100.0);
                    item.Display = $"{actual}%";
                }
                else if (code == 0x60)
                {
                    device.SwitchTo(raw);
                    sent = true;
                    Thread.Sleep(1500);
                    // Most devices stop replying when the source changes. Avoid
                    // sending a whole series of requests to an inactive input.
                    device.ReadValues([item]);
                    if (item.Current.HasValue)
                        device.ReadValues(panel.Items.Where(f => f.Code != 0x60).ToArray());
                    else
                        MarkUnavailable(panel);
                    panel.UpdateSourceName();
                }
                else
                {
                    device.SetAdvanced(code, raw);
                    Thread.Sleep(150);
                    if (code == 0x12)
                        device.ReadValues([item]);
                    else
                        device.ReadValues(panel.Items.Where(f => f.Code is 0x14 or 0x16 or 0x18 or 0x1A).ToArray());
                }
            });
            if (item.Current != raw)
                panel.Note = sent ? L.T("切换指令已发送，未能确认。切回本机后自动刷新。", "Input change sent. EasyPort will refresh when you switch back.")
                                : L.T($"{item.Name}未确认生效，屏幕返回 {item.Display}。", $"Could not verify {item.Name}. The display reported {item.Display}.");
        }
        catch (Exception ex)
        {
            item.Current = null;
            item.Display = L.T("无法确认", "Unconfirmed");
            if (code == 0x60)
                MarkUnavailable(panel);
            panel.Note = sent ? L.T("已发送切换指令，切回本机后自动刷新。", "Input change sent. EasyPort will refresh when you switch back.") : ex.Message;
        }
    }

    static void MarkUnavailable(Screen panel)
    {
        foreach (var f in panel.Items.Where(f => f.Current.HasValue))
        {
            f.Current = null;
            f.Display = L.T("等待连接", "Waiting for display");
        }
    }
}
