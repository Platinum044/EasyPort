using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace EasyPort;

sealed partial class Controller
{
    GlobalHotkeys hotkeys;
    Action<uint, uint> recording;

    static bool Available(Screen panel, Port[] ports, uint? port) =>
        panel != null && (port.HasValue ? ports.Any(p => p.Code == port) : ports.Length > 1);

    // Release inactive combinations when a display disappears or a port is hidden.
    void SyncHotkeys()
    {
        foreach (var binding in prefs.Hotkeys)
        {
            var panel = screens.FirstOrDefault(s => s.Device.Id == binding.DeviceId);
            if (!Available(panel, panel?.Visible(prefs), binding.PortCode))
                hotkeys.Remove(binding);
            else if (!hotkeys.IsRegistered(binding))
                hotkeys.TryAdd(binding, out _);
        }
    }

    string AssignHotkey(HotkeyBinding old, HotkeyBinding next)
    {
        if (old == next && (next == null || hotkeys.IsRegistered(next)))
            return "";
        if (next != null && prefs.Hotkeys.Any(b => b != old && b.Key == next.Key && b.Modifiers == next.Modifiers))
            return L.T("此快捷键已用于其他操作。", "This shortcut is already assigned.");
        // Keep the previous binding if Windows refuses the replacement.
        if (next != null && !hotkeys.TryAdd(next, out string error))
            return error;
        if (old != null)
        {
            if (old != next)
                hotkeys.Remove(old);
            prefs.Hotkeys.Remove(old);
        }
        if (next != null)
            prefs.Hotkeys.Add(next);
        Save();
        return "";
    }

    async void HandleHotkey(HotkeyBinding binding)
    {
        if (recording != null)
        {
            recording(binding.Modifiers, binding.Key);
            return;
        }
        await RunHotkey(binding);
    }

    async Task RunHotkey(HotkeyBinding binding)
    {
        if (busy || asking || quitting || timer.IsRunning || !hotkeys.IsRegistered(binding))
            return;
        var panel = screens.FirstOrDefault(s => s.Device.Id == binding.DeviceId);
        if (panel == null)
            return;
        // The monitor's physical buttons may have changed the input since our last refresh.
        busy = true;
        uint? current;
        try
        {
            current = await Task.Run(() => ProbeInput(panel.Device));
        }
        finally { busy = false; }
        if (quitting || asking || !hotkeys.IsRegistered(binding))
            return;
        var ports = panel.Visible(prefs);
        if (!Available(panel, ports, binding.PortCode))
            return;
        if (!current.HasValue)
        {
            panel.Note = L.T("无法读取当前输入，未执行快捷键。", "Cannot read the active input. No change was made.");
            Render();
            return;
        }
        var input = panel.Get(0x60);
        input.Current = current;
        panel.UpdateSourceName();
        int active = Array.FindIndex(ports, p => p.Code == current);
        var target = binding.PortCode.HasValue
            ? ports.Single(p => p.Code == binding.PortCode) : ports[(active + 1) % ports.Length];
        if (target.Code == current)
        {
            Render();
            return;
        }
#if !TEST
        if (prefs.ConfirmInput)
            ActivateMain();
#endif
        await SwitchSourceAsync(main, panel, target, null, false);
    }

    sealed partial class MainView
    {
        void HotkeyOptions(StackPanel area)
        {
            foreach (var screen in App.screens.Where(s => s.Ports.Length > 0))
            {
                var device = screen.Device;
                var ports = screen.Visible(App.prefs);
                area.Children.Add(Heading($"{device.Number}   {App.prefs.Name(device)}"));
                foreach (var port in ports)
                    AddBinding(area, device.Id, port.Code, port.Name);
                if (ports.Length > 1)
                    AddBinding(area, device.Id, null, L.T("循环切换可见端口", "Cycle visible inputs"));
            }
            foreach (var b in App.prefs.Hotkeys.Where(b => !App.hotkeys.IsRegistered(b)))
            {
                var panel = App.screens.FirstOrDefault(p => p.Device.Id == b.DeviceId);
                if (!Available(panel, panel?.Visible(App.prefs), b.PortCode))
                    AddBinding(area, b.DeviceId, b.PortCode, L.T("设备离线或端口已隐藏", "Display offline or input hidden"), false);
            }
            if (area.Children.Count == 1)
                area.Children.Add(Small(L.T("没有可切换输入源的显示器。", "No display with selectable inputs.")));
        }

        void AddBinding(StackPanel area, string deviceId, uint? port, string name, bool available = true)
        {
            var binding = App.prefs.Hotkeys.SingleOrDefault(b => b.DeviceId == deviceId && b.PortCode == port);
            var button = new Button { MinWidth = 148, IsEnabled = available };
            AutomationProperties.SetName(button, name + L.T(" 快捷键", " hotkey"));
            var warning = Small("");
            Border card = null;
            Button remove = null;
            remove = Tool("\uE711", L.T("清除快捷键", "Clear hotkey"), () => Set(null));
            void Refresh()
            {
                button.Content = binding?.Label ?? L.T("设置快捷键", "Set hotkey");
                remove.IsEnabled = binding != null;
                warning.Text = binding != null && available && !App.hotkeys.IsRegistered(binding)
                    ? L.T("快捷键已被占用", "Shortcut unavailable") : "";
                warning.Visibility = warning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            string Set(HotkeyBinding candidate)
            {
                var error = App.AssignHotkey(binding, candidate);
                if (error.Length == 0)
                {
                    binding = candidate;
                    Refresh();
                    sub.Text = App.fault;
                    sub.Visibility = App.fault.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (!available)
                        area.Children.Remove(card);
                }
                return error;
            }
            button.Click += async (s, e) =>
            {
                if (App.asking || App.busy)
                    return;
                var prompt = Text(L.T("请按下组合键", "Press a shortcut"), 16, true);
                var instruction = Small(L.T("Ctrl、Alt 或 Shift 搭配字母、数字或 F1–F11。", "Use Ctrl, Alt or Shift with A–Z, 0–9 or F1–F11."));
                var error = Small("");
                var dialog = new ContentDialog
                {
                    XamlRoot = Host.Content.XamlRoot,
                    Title = name,
                    Content = Column(8, prompt, instruction, error),
                    PrimaryButtonText = L.T("保存", "Save"),
                    CloseButtonText = L.T("取消", "Cancel"),
                    IsPrimaryButtonEnabled = false
                };
                HotkeyBinding candidate = null;
                App.recording = (modifiers, key) =>
                {
                    candidate = new HotkeyBinding(deviceId, port, modifiers, key);
                    prompt.Text = candidate.IsValid ? candidate.Label : L.T("请按下组合键", "Press a shortcut");
                    dialog.IsPrimaryButtonEnabled = candidate.IsValid;
                    error.Text = "";
                };
                dialog.PreviewKeyDown += (sender, args) =>
                {
                    if (args.Key is VirtualKey.Tab or VirtualKey.Escape or VirtualKey.Enter or VirtualKey.Space)
                        return;
                    uint modifiers = (GetKeyState(0x11) < 0 ? 2u : 0u) | (GetKeyState(0x12) < 0 ? 1u : 0u) | (GetKeyState(0x10) < 0 ? 4u : 0u);
                    if (GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0)
                        modifiers |= 8;
                    App.recording(modifiers, (uint)args.Key);
                    args.Handled = true;
                };
                dialog.PrimaryButtonClick += (sender, args) =>
                {
                    error.Text = Set(candidate);
                    args.Cancel = error.Text.Length > 0;
                };
                App.asking = true;
                try
                {
                    await dialog.ShowAsync();
                }
                finally { App.recording = null; App.asking = false; }
            };
            Refresh();
            card = Card(Pair(Column(2, Text(name), warning), Line(button, remove)));
            area.Children.Add(card);
        }
    }
}
