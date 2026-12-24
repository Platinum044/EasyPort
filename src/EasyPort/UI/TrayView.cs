using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.Graphics;
using Microsoft.UI.Windowing;
using WinRT.Interop;

namespace EasyPort;

sealed partial class Controller
{
    sealed class TrayView : View
    {
        readonly Grid root = new() { CornerRadius = new CornerRadius(8) };
        internal TrayView(Controller app, Window host) : base(app, host)
        {
            var tools = Line(Tool("\uE72C", L.T("扫描显示器", "Scan displays"), () => App.Scan(true)), Tool("\uE713", L.T("设置", "Settings"), App.ShowPreferences));
            var top = Pair(Text(L.T("显示器", "Displays"), 17, true), tools);
            top.Margin = new Thickness(18, 10, 14, 3);
            root.RowDefinitions.Add(new()
            {
                Height = GridLength.Auto
            });
            root.RowDefinitions.Add(new()
            {
                Height = new GridLength(4)
            });
            root.RowDefinitions.Add(new());
            Grid.SetRow(Progress, 1);
            Grid.SetRow(Viewer, 2);
            root.Children.Add(top);
            root.Children.Add(Progress);
            root.Children.Add(Viewer);
            Viewer.Content = Page;
            Page.Spacing = 9;
            Page.Padding = new Thickness(12, 2, 12, 12);
            root.KeyDown += (s, e) =>
            {
                if (e.Key == VirtualKey.Escape && !App.asking && !FlyoutOpen)
                    Host.AppWindow.Hide();
            };
            Host.Content = root;
        }

        internal void Refresh()
        {
            Reset();
            if (App.fault.Length > 0)
                Page.Children.Add(Small(App.fault));
            foreach (var screen in App.screens)
                Page.Children.Add(MonitorCard(screen));
            if (Host.AppWindow.IsVisible)
                Fit();
        }

        Border MonitorCard(Screen screen)
        {
            var d = screen.Device;
            var name = App.prefs.Name(d);
            var open = Tool("\uE76C", L.T("打开", "Open ") + name, () =>
            {
                App.settings.Show(d.Id);
                App.ShowMain();
            });
            var title = DeviceText($"{d.Number}   {name}");
            title.Margin = new Thickness(26, 0, 0, 0);
            var row = Pair(title, open);
            var icon = Icon(d.Internal ? "\uE7F8" : "\uE7F4");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(icon);
            var block = Column(3, row);
            var light = screen.Get(0x10);
            if (light != null)
                block.Children.Add(Level(screen, light, true));
            if (screen.Get(0x60) != null && screen.Ports.Length > 0)
            {
                var ports = Source(screen, true);
                ((FrameworkElement)ports).Margin = new Thickness(0, 5, 0, 0);
                block.Children.Add(ports);
            }
            if (screen.Note.Length > 0)
                block.Children.Add(Small(screen.Note));
            else if (light == null && screen.Ports.Length == 0)
                block.Children.Add(Small(L.T("没有可用的快捷控制。", "No quick controls available.")));
            return Card(block, 9);
        }

        internal void Fit()
        {
            var aw = Host.AppWindow;
            var scale = GetDpiForWindow(WindowNative.GetWindowHandle(Host)) / 96.0;
            var area = DisplayArea.GetFromWindowId(aw.Id, DisplayAreaFallback.Primary).WorkArea;
            Page.Measure(new Windows.Foundation.Size(410, double.PositiveInfinity));
            var height = Math.Clamp((int)Math.Ceiling((Page.DesiredSize.Height + 55) * scale), (int)(230 * scale), area.Height - 40);
            aw.ResizeClient(new SizeInt32((int)Math.Round(410 * scale), height));
#if !TEST
            aw.Move(new PointInt32(area.X + area.Width - aw.Size.Width - 12, area.Y + area.Height - aw.Size.Height - 12));
#endif
        }
    }
}
