using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace EasyPort;

sealed partial class Controller
{
#if MOCK
    ContentDialog testDialog;
#endif
    void Check(bool ok, string name)
    {
        if (!ok)
            throw new Exception(name);
        Console.WriteLine("OK " + name);
    }
    static void Click(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }
    static bool Active(View v, string id, int index) =>
        AutomationProperties.GetItemStatus(v.Segments[id][index]) == "当前输入";
    async Task WaitSync()
    {
        for (int i = 0; i < 150 && (busy || timer.IsRunning); i++)
            await Task.Delay(100);
        await Task.Delay(280);
        Check(!busy, "operation finished");
    }
    async Task Snap(Window win, string name)
    {
        ((Grid)win.Content).Background = (Microsoft.UI.Xaml.Media.Brush)Resources["ApplicationPageBackgroundThemeBrush"];
        await Task.Delay(100);
        var rt = new RenderTargetBitmap();
        await rt.RenderAsync(win.Content);
        var pixels = await rt.GetPixelsAsync();
        Console.WriteLine($"Capture {name} {rt.PixelWidth}x{rt.PixelHeight}");
        using var stream = new InMemoryRandomAccessStream();
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rt.PixelWidth, (uint)rt.PixelHeight, 96, 96, pixels.ToArray());
        await enc.FlushAsync();
        stream.Seek(0);
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        uint len = await reader.LoadAsync((uint)stream.Size);
        byte[] data = new byte[len];
        reader.ReadBytes(data);
        Directory.CreateDirectory("artifacts/test-snapshots");
        File.WriteAllBytes(Path.Combine("artifacts/test-snapshots", name + ".png"), data);
    }

    async Task CheckInk(TextBlock label)
    {
        var image = new RenderTargetBitmap();
        await image.RenderAsync(label);
        var bytes = (await image.GetPixelsAsync()).ToArray();
        int stride = 4 * image.PixelWidth;
        int top = image.PixelHeight, bottom = -1;
        for (int i = 3; i < bytes.Length; i += 4)
        {
            if (bytes[i] == 0)
                continue;
            top = Math.Min(top, i / stride);
            bottom = i / stride;
        }
        Check(!label.IsTextTrimmed && top > 0 && bottom >= top && bottom < image.PixelHeight - 1,
            $"{label.Text} has clear rows above & below glyphs ({top}..{bottom} of {image.PixelHeight}px)");
    }

    async void TestRun()
    {
        try
        {
            main.AppWindow.Move(new PointInt32(-6000, 0));
            main.AppWindow.Show(false);
            Scan(true);
            await WaitSync();
            foreach (var p in screens)
                Console.WriteLine($"{p.Device.Number} {p.Device.Name} {p.Device.Connection} {p.Device.Width}x{p.Device.Height} {p.Device.RefreshHz}Hz features={p.Items.Length} {p.Note}");
            var outside = screens.Single(p => !p.Device.Internal);
            var inside = screens.Single(p => p.Device.Internal);
            string id = outside.Device.Id;
            Check(screens.Length == 2 && settings.Nav.MenuItems.Count == 2, "2 monitors in sidebar");
            Check(main.ExtendsContentIntoTitleBar == Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported(),
                "use a custom title bar only when supported");
            if (!Windows11)
            {
                Check(main.SystemBackdrop == null && quick.SystemBackdrop == null &&
                    ((Grid)main.Content).Background != null && ((Grid)quick.Content).Background != null,
                    "Windows 10 main and tray windows use theme backgrounds");
                Check(((Microsoft.UI.Xaml.Media.FontFamily)Resources["ContentControlThemeFontFamily"]).Source
                    .StartsWith("Segoe UI,"), "Windows 10 font family");
            }
            Check(outside.Items.Length == 24 && outside.Items.Count(f => f.Current != null) == 17 && inside.Items.Length == 1, "24 external/17 read + internal brightness");
            Check(settings.chosen == id && Active(settings, id, 1) && outside.Ports.Length == 2, "only HDMI1 & HDMI2, active 2");
            Check(popup.Sliders.Count == 2 && !popup.Segments.ContainsKey(inside.Device.Id), "separate tray sliders, internal no source");
            Check(settings.Temp.Items.Count == 4 && settings.Sliders.Count == 5, "image controls");
            await Snap(main, "v2-main");
            var selected = (NavigationViewItem)settings.Nav.SelectedItem;
            foreach (NavigationViewItem item in settings.Nav.MenuItems)
                await CheckInk((TextBlock)item.Content);
            Check(main.Title == "EasyPort" && selected.Icon != null &&
                  selected.Content is TextBlock caption && !caption.IsTextTrimmed &&
                  caption.ActualHeight > caption.BaselineOffset + caption.Padding.Top,
                  "EasyPort title and complete navigation label");
            settings.Tabs.SelectedItem = settings.Tabs.Items[1];
            await Task.Delay(500);
            await Snap(main, "v2-features");
            Check(settings.Toggles.Count == 24, "home toggles per feature");
            settings.Tabs.SelectedItem = settings.Tabs.Items[2];
            await Task.Delay(500);
            await Snap(main, "v2-ports");
            settings.Show(inside.Device.Id);
            await Task.Delay(400);
            Check(settings.Sliders.Count == 1 && settings.Segments.Count == 0, "internal pane");
            await Snap(main, "v2-internal");
            settings.Show(null);
            await Task.Delay(400);
            double RightEdge(FrameworkElement element) => element.TransformToVisual(settings.Viewer)
                .TransformPoint(new Windows.Foundation.Point(element.ActualWidth, 0)).X;
            void CheckSwitches()
            {
                var edge = RightEdge(settings.Mode);
                Check(Math.Abs(RightEdge(settings.Confirmation) - edge) < 1 &&
                      Math.Abs(RightEdge(settings.AutoStart) - edge) < 1 && settings.Confirmation.ActualWidth == 40,
                      "switches share the dropdown right edge");
            }
            CheckSwitches();
            Check(settings.Confirmation.IsOn && settings.Mode.SelectedIndex == 0, "confirm on & segments default");
            Check(settings.Viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Hidden &&
                settings.LayoutChoices.Count(c => c.IsChecked == true) == 1 &&
                settings.LayoutChoices[0].IsChecked == true, "settings hides scrollbar & preselects one of three previews");
            await Snap(main, "v2-options");
            await CheckDropdown(settings.Mode);
            settings.Groups.SelectedIndex = 1;
            await Task.Delay(240);
            await Snap(main, "v2-source");
            settings.Groups.SelectedIndex = 2;
            await Task.Delay(240);
            await Snap(main, "v2-access");
            var accessSection = (StackPanel)settings.Page.Children[2];
            await CheckInk((TextBlock)accessSection.Children[0]);
            var accessRow = (Grid)((Border)accessSection.Children[1]).Child;
            await CheckInk((TextBlock)((StackPanel)accessRow.Children[0]).Children[1]);
            settings.Groups.SelectedIndex = 3;
            await Task.Delay(250);
            await Snap(main, "v2-startup");
            settings.Groups.SelectedIndex = 4;
            await Task.Delay(250);
            await Snap(main, "appearance");
            settings.Groups.SelectedIndex = 5;
            await Task.Delay(240);
            Check(settings.Groups.SelectedIndex == 5 && settings.Page.Padding.Bottom <= 20 &&
                Math.Abs(settings.Viewer.ScrollableHeight - settings.Viewer.VerticalOffset) < 1,
                "last section uses the actual scroll limit and keeps selection");
            settings.Viewer.ChangeView(null, 100000, null, true);
            await Task.Delay(160);
            var last = (FrameworkElement)settings.Page.Children[5];
            var bottom = last.TransformToVisual(settings.Viewer).TransformPoint(new Windows.Foundation.Point(0, last.ActualHeight)).Y;
            Check(settings.Viewer.ViewportHeight - bottom <= 22, "last card leaves only a small bottom margin");
            await Snap(main, "hotkeys");
            var client = main.AppWindow.ClientSize;
            var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(main)) / 96.0;
            settings.search.Text = "MCP";
            await Task.Delay(220);
            main.AppWindow.ResizeClient(new SizeInt32((int)(690 * scale), (int)(690 * scale)));
            await Task.Delay(450);
            Check(settings.Nav.IsPaneOpen && settings.Nav.PaneDisplayMode == NavigationViewPaneDisplayMode.Left &&
                settings.settingsMenu.Visibility == Visibility.Collapsed && settings.Viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Hidden &&
                settings.Page.Children.Take(6).All(section => section.Visibility == Visibility.Visible),
                "narrow settings keep the left pane open & suspend hidden search");
            CheckSwitches();
            var lastChoice = settings.LayoutChoices[2];
            Check(lastChoice.TransformToVisual(settings.Viewer).TransformPoint(new Windows.Foundation.Point()).Y >
                 settings.LayoutChoices[0].TransformToVisual(settings.Viewer).TransformPoint(new Windows.Foundation.Point()).Y &&
                 settings.LayoutChoices.All(c => c.ActualWidth > 105), "narrow window wraps previews");
            await Snap(main, "narrow-preview");
            settings.Viewer.ChangeView(null, ((FrameworkElement)settings.Page.Children[1]).TransformToVisual(settings.Page).TransformPoint(new Windows.Foundation.Point()).Y, null, true);
            await Task.Delay(220);
            await Snap(main, "narrow-settings");
            settings.Show(id);
            await Task.Delay(220);
            settings.Show(null);
            await Task.Delay(350);
            Check(settings.Nav.IsPaneOpen && settings.settingsMenu.Visibility == Visibility.Collapsed &&
                settings.Page.Children.Take(6).All(section => section.Visibility == Visibility.Visible),
                "opening settings at narrow width restores the full sidebar");
            main.AppWindow.ResizeClient(client);
            await Task.Delay(400);
            Check(settings.settingsMenu.Visibility == Visibility.Visible && settings.search.Text == "MCP" &&
                 settings.Groups.SelectedIndex == 2 && ((ListViewItem)settings.Groups.Items[0]).Visibility == Visibility.Collapsed,
                 "widening restores search and categories");
            settings.search.Text = "";
            await Task.Delay(220);
#if MOCK
            settings.search.Text="MCP";
            await Task.Delay(250);
            Check(settings.Groups.SelectedIndex==2 && ((ListViewItem)settings.Groups.Items[0]).Visibility==Visibility.Collapsed,"settings search matches MCP");
            Check(settings.Viewer.ScrollableHeight==0 && settings.Viewer.VerticalOffset==0,"short search results cannot scroll past content");
            settings.search.Text="";
            await Task.Delay(250);
            Check(settings.Groups.SelectedIndex==0 && settings.Groups.Items.Cast<ListViewItem>().All(i=>i.Visibility==Visibility.Visible),"clear settings search");
            settings.AutoStart.IsOn=true;
            Check(Startup.Enabled && Startup.Command.EndsWith(" --tray"),"mock startup enabled with tray argument");
            settings.AutoStart.IsOn=false;
            Check(!Startup.Enabled,"mock startup disabled");
            settings.Groups.SelectedIndex=0;
            settings.LayoutChoices[1].IsChecked=true;
            Check(popup.Segments.ContainsKey(id) && popup.Shortcuts.Count==0,"tray segments alone");
            settings.LayoutChoices[2].IsChecked=true;
            Check(popup.Segments.Count==0 && popup.Shortcuts.ContainsKey(id) && Preferences.Open().TrayControls==TrayInputs.ShortcutOnly,"tray shortcut alone");
            Check(settings.LayoutChoices.Count(c=>c.IsChecked==true)==1,"only one style can be selected");
            settings.Show(id);
            Check(settings.Segments.ContainsKey(id) && settings.Shortcuts.ContainsKey(id),"tray settings leave main controls intact");
            settings.Show(null);
            Check(settings.LayoutChoices[2].IsChecked==true,"preview reflects saved tray preference");
            settings.LayoutChoices[0].IsChecked=true;
            Check(popup.Shortcuts.ContainsKey(id) && popup.Segments.ContainsKey(id),"both tray controls");
#endif
            await CheckAppearance(id);
            settings.Show(id);
            Place(quick, true);
            quick.AppWindow.Move(new PointInt32(-6500, 0));
            quick.AppWindow.Show(false);
            Scan(false);
            await WaitSync();
            quick.AppWindow.Move(new PointInt32(-6500, 0));
            await Snap(quick, "v2-tray");
#if MOCK
            Check(Monitor.Writes==0,"no writes on scan or navigation");
            Click(settings.rename);
            await Task.Delay(550);
            Check(asking && testDialog.Title.ToString()=="设置备注","alias dialog");
            ((TextBox)testDialog.Content).Text="游戏屏";
            testDialog.Hide();
            await Task.Delay(600);
            Check(!asking && prefs.Name(outside.Device)=="SAC2450","cancel alias");
            prefs.Rename(outside.Device," 游戏屏 ");
            Save(); Render();
            Check(Preferences.Open().Name(outside.Device)=="游戏屏" && prefs.Name(inside.Device)=="内置显示器"
                && ((TextBlock)((NavigationViewItem)settings.Nav.SelectedItem).Content).Text.EndsWith("游戏屏"),"alias persists per monitor");
            prefs.Rename(outside.Device,""); Save(); Render();
            Check(Preferences.Open().Name(outside.Device)=="SAC2450","clear restores original");
            popup.Sliders[(inside.Device.Id,0x10)].Value=68; await WaitSync();
            Check(Monitor.Writes==1 && Monitor.LastId==inside.Device.Id && popup.Sliders[(id,0x10)].Value==100,"internal isolated");
            settings.Sliders[(id,0x10)].Value=41;settings.Sliders[(id,0x10)].Value=45;
            await WaitSync();
            Check(Monitor.Writes==2 && Monitor.LastId==id && popup.Sliders[(id,0x10)].Value==45,"external isolation and debounce");
            settings.Tabs.SelectedItem=settings.Tabs.Items[1]; await Task.Delay(300);
            settings.Toggles[0x12].IsOn=false; settings.Toggles[0xAE].IsOn=true;
            settings.Show(id);
            Check(!settings.Sliders.ContainsKey((id,0x12)) && Preferences.Open().ShownInfo[id].Contains(0xAE),"pin/unpin");
            settings.Show(null);
            settings.Mode.SelectedIndex=1;
            settings.TargetChoice.SelectedIndex=1;
            await Snap(main,"dropdown-preview");
            Check(Preferences.Open().QuickTargets[id]==6 && Monitor.Writes==2,"save shortcut does not switch");
            settings.Show(id);
            Check(popup.Inputs.Count==1 && settings.Inputs[id].SelectedIndex==1,"combo sync");
            settings.Inputs[id].SelectedIndex=0;
            await Task.Delay(450);
            Check(asking && testDialog!=null,"confirm on");
            testDialog.Hide();
            await Task.Delay(650);
            Check(!asking && Monitor.Writes==2 && popup.Inputs[id].SelectedIndex==1,"cancel no write");
            settings.Show(null);
            settings.Mode.SelectedIndex=0;
            settings.Confirmation.IsOn=false;
            Check(!Preferences.Open().ConfirmInput && Preferences.Open().Segmented,"preferences persisted");
            settings.Show(id);
            Click(popup.Segments[id][0]); await Task.Delay(300);
            await WaitSync();
            Check(Monitor.Writes==3 && Monitor.LastSource==5 && !asking,"no-confirm segment on external");
            var target=screens.Single(p=>p.Device.Id==id);
            RequestSource(quick,target,target.Target(prefs));
            await WaitSync();
            Check(Monitor.Writes==4 && Monitor.LastSource==6 && Active(settings,id,1) && !returnTimer.IsRunning,"shortcut route HDMI2");
            Monitor.Offline=true;
            RequestSource(main,target,target.Ports[0]);
            await WaitSync();
            Check(target.Note.Contains("未能确认") && target.Active==-1 && popup.Sliders[(inside.Device.Id,0x10)].Value==68,"offline after input change");
            int offlineWrites=Monitor.Writes;
            await Task.Delay(2350);
            Check(Monitor.Probes>0 && Monitor.Writes==offlineWrites && returnTimer.IsRunning,"offline probe is read only");
            Monitor.SourceOnly=true;
            Monitor.ReturnByButton();
            await Task.Delay(2300);
            Check(Active(settings,id,1) && returnChecks.ContainsKey(id),"input can return before image controls");
            Monitor.SourceOnly=false;
            for(int i=0;i<55 && returnChecks.ContainsKey(id);i++) await Task.Delay(100);
            Check(settings.chosen==id && Active(settings,id,1) && Active(popup,id,1) &&
                  settings.Temp!=null && settings.Sliders[(id,0x10)].Value==57 &&
                  settings.Sliders.ContainsKey((id,0x1A)) && !settings.Sliders.ContainsKey((id,0x12)) &&
                  !returnTimer.IsRunning && !returnChecks.ContainsKey(id) && Monitor.Writes==offlineWrites,
                  "hardware button restores main & tray, respects pins, no manual scan or write, timer stops");
            int count=Monitor.Writes;
            Click(settings.Segments[id][1]); await Task.Delay(300);
            settings.Show(inside.Device.Id);
            await WaitSync();
            Check(Monitor.Writes==count && Monitor.LastSource==5,"selecting the current segment makes no write");
            popup.Sliders[(inside.Device.Id,0x10)].Value=40;
            popup.Sliders[(id,0x10)].Value=33;
            await WaitSync();
            Check(Monitor.Writes==count+2 && popup.Sliders[(inside.Device.Id,0x10)].Value==40 && popup.Sliders[(id,0x10)].Value==33,"rapid dual-screen changes");
            settings.Show(id);
            settings.Sliders[(id,0x16)].Value=37;
            settings.Sliders[(id,0x18)].Value=41;
            settings.Sliders[(id,0x1A)].Value=52;
            await WaitSync();
            settings.Temp.SelectedIndex=0;
            await WaitSync();
            Check(Monitor.Writes==count+6 && settings.Temp.SelectedIndex==0 && settings.Sliders[(id,0x1A)].Value==52,"color preset & RGB");
            var plain=new DisplayDevice("other","ABC1234","Other",3,false);
            var all=Screen.DiscoverPorts(plain,new MonitorFeature { Code=0x60, Choices=[15,16,17,18,27] });
            Check(all.Select(p=>p.Code).SequenceEqual(new uint[]{15,16,17,18,27}),"other model enumerates all declared ports unchanged");
            await CheckMcp();
            await CheckHotkeys(id);
#endif
            Console.WriteLine("UI TEST PASS");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
        finally { Quit(); }
    }
}
