using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace EasyPort;

sealed partial class Controller
{
    // A hardware input change does not necessarily cause a Windows display event.
    // Track only devices we switched, matched by PnP instance rather than screen number.
    sealed record ReturnCheck(DisplayDevice Device, uint? Original, byte[] Controls)
    {
        internal bool ControlsReady(Screen panel) => Controls.All(code => panel.Get(code)?.Current != null);
        internal bool Complete(Screen panel) =>
            panel.Get(0x60)?.Current is uint current &&
            (!Original.HasValue || current == Original) && ControlsReady(panel);
    }

    readonly Dictionary<string, ReturnCheck> returnChecks = new();
    bool checkingReturn;

    void UpdateReturnChecks()
    {
        if (busy)
            return;
        foreach (var panel in screens)
        {
            var id = panel.Device.Id;
            if (returnChecks.TryGetValue(id, out var check) && check.Complete(panel))
                returnChecks.Remove(id);
        }
        if (quitting || returnChecks.Count == 0)
            returnTimer.Stop();
        else if (!checkingReturn && !returnTimer.IsRunning)
            returnTimer.Start();
    }

    bool CanReadReturn => !quitting && !busy && !asking && !timer.IsRunning &&
        !settings.FlyoutOpen && !popup.FlyoutOpen &&
        (main.AppWindow.IsVisible || quick.AppWindow.IsVisible);

    static uint? ProbeInput(DisplayDevice device)
    {
        try
        {
            using var monitor = new Monitor(device);
            return monitor.ReadSource();
        }
        // A missing PnP route or an unanswered DDC read means the input is still away.
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return null; }
    }

    async void CheckReturns()
    {
        checkingReturn = true;
        try
        {
            foreach (var check in returnChecks.Values.ToArray())
            {
                if (!CanReadReturn)
                    break;
                var id = check.Device.Id;
                var previous = screens;
                var panel = previous.FirstOrDefault(s => s.Device.Id == id);
                var reported = await Task.Run(() => ProbeInput(check.Device));
                // A foreground scan, edit or another input command takes priority.
                if (!CanReadReturn || previous != screens || returnChecks.GetValueOrDefault(id) != check)
                    continue;
                if (!reported.HasValue)
                    continue;
                if (panel == null)
                {
                    Scan(true);
                    break;
                }
                bool stillAway = check.Original.HasValue && reported != check.Original;
                if (reported == panel.Get(0x60)?.Current && (stillAway || check.ControlsReady(panel)))
                    continue;

                // Read into a new snapshot. Never apply the old slider values to the monitor.
                var restored = new Screen(panel.Device);
                await Task.Run(() => restored.Read(true));
                if (!CanReadReturn || previous != screens || returnChecks.GetValueOrDefault(id) != check)
                    continue;
                if (restored.Get(0x60)?.Current == null)
                    continue;
                if (restored.Get(0x60).Current == panel.Get(0x60)?.Current &&
                   !check.Controls.Any(code => panel.Get(code)?.Current == null && restored.Get(code)?.Current != null))
                    continue;
                screens[Array.IndexOf(screens, panel)] = restored;
                Render();
            }
        }
        finally
        {
            checkingReturn = false;
            UpdateReturnChecks();
        }
    }
}
