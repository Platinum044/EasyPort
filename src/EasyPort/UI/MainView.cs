using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace EasyPort;

sealed partial class Controller
{
    void ShowPreferences()
    {
        if (asking)
            return;
        settings.Show(null);
        ShowMain();
    }

    sealed partial class MainView : View
    {
        internal readonly NavigationView Nav = new()
        {
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsTitleBarAutoPaddingEnabled = false,
            IsPaneOpen = true,
            IsSettingsVisible = false,
            IsPaneToggleButtonVisible = false,
            OpenPaneLength = 196
        };
        readonly NavigationViewItem preferences = new() { Content = DeviceText(L.T("设置", "Settings")), Icon = Icon("\uE713") };
        readonly Dictionary<string, NavigationViewItem> devices = new();
        readonly TextBlock title = Text(L.T("显示器", "Displays"), 24, true);
        readonly TextBlock sub = Small("");
        internal readonly Button rename;
        readonly StackPanel info = Column(4);
        internal readonly SelectorBar Tabs = new();
        internal ComboBox Temp, Mode, TargetChoice;
        internal readonly Dictionary<byte, ToggleSwitch> Toggles = new();
        internal ToggleSwitch Confirmation;
        internal string chosen;
        internal int tab;
        bool selecting;
        readonly Button scan;
        readonly Grid header;
        bool SettingsOpen => ReferenceEquals(Nav.SelectedItem, preferences);

        void ArrangeNavigation(double width)
        {
            bool narrow = width < 850;
            bool compact = narrow && !SettingsOpen;
            var mode = compact ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;
            if (Nav.PaneDisplayMode != mode)
            {
                Nav.PaneDisplayMode = mode;
                Nav.IsPaneOpen = !compact;
            }
            settingsMenu.Visibility = SettingsOpen && !narrow ? Visibility.Visible : Visibility.Collapsed;
        }

        internal MainView(Controller controller, Window window) : base(controller, window)
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(Nav, 1);
            root.Children.Add(Nav);
            window.Content = root;
            if (window.ExtendsContentIntoTitleBar)
            {
                var bar = new TitleBar
                {
                    Title = window.Title,
                    IconSource = new BitmapIconSource
                    {
                        UriSource = new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "EasyPort.png")),
                        ShowAsMonochrome = false
                    }
                };
                root.Children.Insert(0, bar);
                window.SetTitleBar(bar);
            }

            Nav.FooterMenuItems.Add(preferences);
            ConfigureSettingsMenu();
            Nav.SelectionChanged += (s, e) =>
            {
                if (!selecting && e.SelectedItem is NavigationViewItem item)
                    Navigate(item.Tag as string);
            };
            Nav.PaneHeader = Text(L.T("显示器", "Displays"), 13, true);
            ((TextBlock)Nav.PaneHeader).Margin = new Thickness(20, 8, 0, 9);
            Nav.SizeChanged += (s, e) =>
            {
                var before = settingsMenu.Visibility;
                ArrangeNavigation(e.NewSize.Width);
                if (SettingsOpen && before != settingsMenu.Visibility && !string.IsNullOrWhiteSpace(search.Text))
                    FilterSettings();
            };
            scan = new Button { Content = Line(Icon("\uE72C", 14), Text(L.T("扫描显示器", "Scan displays"), 13)) };
            scan.Click += (s, e) => App.Scan(true);
            rename = Tool("\uE70F", L.T("设置备注", "Edit nickname"), EditName);
            rename.Visibility = Visibility.Collapsed;
            var caption = Pair(title, rename, 6);
            caption.HorizontalAlignment = HorizontalAlignment.Left;
            var captionArea = Column(0, caption, sub);
            header = Pair(captionArea, scan);
            header.Margin = new Thickness(0, 0, 0, 13);
            Tabs.Items.Add(new SelectorBarItem { Text = L.T("常用控制", "Controls") });
            Tabs.Items.Add(new SelectorBarItem { Text = L.T("全部功能", "All features") });
            Tabs.Items.Add(new SelectorBarItem { Text = L.T("输入端口", "Inputs") });
            Tabs.SelectedItem = Tabs.Items[0];
            Tabs.Margin = new Thickness(-10, 0, 0, 0);
            Tabs.SelectionChanged += (s, e) =>
            {
                if (selecting || Tabs.SelectedItem == null)
                    return;
                tab = Tabs.Items.IndexOf(Tabs.SelectedItem);
                Viewer.ChangeView(null, 0, null, true);
                RefreshPage();
            };
            Viewer.Content = Page;
            Page.Padding = new Thickness(0, 0, 0, 16);
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.Children.Add(settingsMenu);
            Grid.SetColumn(Viewer, 1);
            body.Children.Add(Viewer);
            var content = new Grid { Padding = new Thickness(24, 18, 24, 0) };
            foreach (var child in new FrameworkElement[] { header, info, Tabs, Progress, body })
            {
                Grid.SetRow(child, content.RowDefinitions.Count);
                content.RowDefinitions.Add(new RowDefinition
                {
                    Height = child == body ? new GridLength(1, GridUnitType.Star) :
                    child == Progress ? new GridLength(5) : GridLength.Auto
                });
                content.Children.Add(child);
            }
            Nav.Content = content;
            Progress.VerticalAlignment = VerticalAlignment.Top;
        }

        internal void Show(string id)
        {
            if (id != null && !devices.ContainsKey(id))
                return;
            selecting = true;
            Nav.SelectedItem = id == null ? preferences : devices[id];
            selecting = false;
            Navigate(id);
        }
        void Navigate(string id)
        {
            chosen = id;
            tab = 0;
            selecting = true;
            Tabs.SelectedItem = Tabs.Items[0];
            selecting = false;
            Viewer.ChangeView(null, 0, null, true);
            RefreshPage();
        }

        internal void Refresh()
        {
            if (!devices.Keys.SequenceEqual(App.screens.Select(s => s.Device.Id)) ||
                App.screens.Any(s => !devices.TryGetValue(s.Device.Id, out var entry) || ((TextBlock)entry.Content).Text != DeviceLabel(s)))
            {
                selecting = true;
                bool inPreferences = SettingsOpen;
                devices.Clear();
                Nav.MenuItems.Clear();
                foreach (var panel in App.screens)
                {
                    var d = panel.Device;
                    var item = new NavigationViewItem
                    {
                        Tag = d.Id,
                        Content = DeviceText(DeviceLabel(panel)),
                        Icon = Icon(d.Internal ? "\uE7F8" : "\uE7F4")
                    };
                    ToolTipService.SetToolTip(item, L.T($"显示器 {d.Number}", $"Display {d.Number}") + "  " + App.prefs.Name(d));
                    devices.Add(d.Id, item);
                    Nav.MenuItems.Add(item);
                }
                if (!inPreferences && (chosen == null || !devices.ContainsKey(chosen)))
                {
                    chosen = (App.screens.FirstOrDefault(p => !p.Device.Internal) ?? App.screens.FirstOrDefault())?.Device.Id;
                    tab = 0;
                }
                Nav.SelectedItem = chosen != null ? devices[chosen] : inPreferences ? preferences : null;
                selecting = false;
            }
            RefreshPage();
        }

        string DeviceLabel(Screen screen) => $"{screen.Device.Number}   {App.prefs.Name(screen.Device)}";

        async void EditName()
        {
            if (App.busy || App.asking || App.timer.IsRunning)
                return;
            var d = App.screens.First(p => p.Device.Id == chosen).Device;
            var input = new TextBox
            {
                Text = App.prefs.Aliases.GetValueOrDefault(d.Id, ""),
                PlaceholderText = d.Name,
                MaxLength = Preferences.MaxAliasLength,
                Header = L.T($"显示器 {d.Number}  {d.Model}", $"Display {d.Number}  {d.Model}")
            };
            var dialog = new ContentDialog
            {
                XamlRoot = Host.Content.XamlRoot,
                Title = L.T("设置备注", "Edit nickname"),
                Content = input,
                PrimaryButtonText = L.T("保存", "Save"),
                CloseButtonText = L.T("取消", "Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };
            dialog.Opened += (s, e) => { input.Focus(FocusState.Programmatic); input.SelectAll(); };
            App.asking = true;
#if MOCK
            App.testDialog=dialog;
#endif
            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            finally { App.asking = false; }
            if (result != ContentDialogResult.Primary)
                return;
            App.prefs.Rename(d, input.Text);
            App.Save();
            App.Render();
        }

        void RefreshPage()
        {
            Reset();
            Temp = null;
            Toggles.Clear();
            info.Children.Clear();
            sub.Text = App.fault;
            sub.Visibility = App.fault.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var panel = App.screens.FirstOrDefault(s => s.Device.Id == chosen);
            ArrangeNavigation(Nav.ActualWidth);
            scan.Visibility = SettingsOpen ? Visibility.Collapsed : Visibility.Visible;
            Viewer.VerticalScrollBarVisibility = SettingsOpen
                ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
            rename.Visibility = panel == null ? Visibility.Collapsed : Visibility.Visible;
            Tabs.Visibility = Visibility.Collapsed;
            if (SettingsOpen)
            {
                title.Text = L.T("设置", "Settings");
                Options();
                return;
            }
            if (panel == null)
            {
                title.Text = L.T("显示器", "Displays");
                return;
            }
            var d = panel.Device;
            title.Text = App.prefs.Name(d);
            ToolTipService.SetToolTip(title, title.Text);
            var stats = new Grid { ColumnSpacing = 10 };
            var values = new[] {
                (L.T("分辨率","Resolution"), d.Width>0 ? $"{d.Width} × {d.Height}" : "—"),
                (L.T("刷新率","Refresh rate"), d.RefreshHz>1 ? $"{d.RefreshHz} Hz" : "—"),
                (L.T("连接方式","Connection"),d.Connection),
                (d.Internal ? L.T("屏幕类型","Display type") : L.T("当前输入","Current input"),
                    d.Internal ? L.T("内置屏幕","Built-in") : panel.Get(0x60)?.Current!=null ? panel.Get(0x60).Display : L.T("未知","Unknown"))
            };
            foreach (var (key, value) in values)
            {
                var field = Column(4, Small(key), Text(value, 15, true));
                Grid.SetColumn(field, stats.ColumnDefinitions.Count);
                stats.ColumnDefinitions.Add(new ColumnDefinition());
                stats.Children.Add(field);
            }
            var displayNumber = L.T($"显示器 {d.Number}", $"Display {d.Number}");
            var label = Text("", 13);
            label.Inlines.Add(new Run { Text = displayNumber, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            label.Inlines.Add(new Run { Text = "\u2002" + d.Model, Foreground = (Brush)Current.Resources["TextFillColorSecondaryBrush"] });
            AutomationProperties.SetName(label, $"{displayNumber}  {d.Model}");
            var identity = Pair(label, Text(d.Internal ? "WMI" : "DDC/CI", 13));
            var divider = (Border)XamlReader.Load("""
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Background="{ThemeResource DividerStrokeColorDefaultBrush}" Height="1"/>
                """);
            info.Children.Add(Card(Column(9, identity, divider, stats), 10));
            if (panel.Note.Length > 0)
                info.Children.Add(Small(panel.Note));
            Tabs.Visibility = Visibility.Visible;
            selecting = true;
            Tabs.Items[2].Visibility = panel.Get(0x60) != null ? Visibility.Visible : Visibility.Collapsed;
            if (tab == 2 && panel.Get(0x60) == null)
                tab = 0;
            Tabs.SelectedItem = Tabs.Items[tab];
            selecting = false;
            if (tab == 0)
                Home(panel);
            else if (tab == 1)
                Features(panel);
            else
                PortsPage(panel);
        }

        bool VisibleOnHome(Screen p, MonitorFeature f)
        {
            if (p.Adjustable(f))
                return !App.prefs.Hidden.TryGetValue(p.Device.Id, out var set) || !set.Contains(f.Code);
            return App.prefs.ShownInfo.TryGetValue(p.Device.Id, out var selected) && selected.Contains(f.Code);
        }

        void Home(Screen p)
        {
            var list = Page.Children;
            var shown = p.Items.Where(f => VisibleOnHome(p, f)).ToArray();
            var level = shown.FirstOrDefault(f => f.Code == 0x10 && p.Adjustable(f));
            if (level != null)
                list.Add(Card(Level(p, level), 8));
            if (shown.Any(f => f.Code == 0x60 && p.Adjustable(f)))
                list.Add(Card(Source(p, false)));
            var colors = shown.Where(f => f.Code is 0x12 or 0x14 or 0x16 or 0x18 or 0x1A && p.Adjustable(f)).ToArray();
            if (colors.Length > 0)
            {
                list.Add(Heading(L.T("图像和颜色", "Picture and color")));
                var controls = Column(6);
                foreach (var feature in colors)
                {
                    if (feature.Code != 0x14)
                        controls.Children.Add(Level(p, feature));
                    else
                    {
                        Temp = new ComboBox { MinWidth = 148, PlaceholderText = feature.Display };
                        foreach (uint value in feature.Choices)
                            Temp.Items.Add(Monitor.FeatureValue(0x14, value));
                        Temp.SelectedIndex = Array.IndexOf(feature.Choices, feature.Current.Value);
                        var colorTemperature = L.T("色温", "Color temperature");
                        AutomationProperties.SetName(Temp, colorTemperature);
                        Temp.SelectionChanged += (s, e) =>
                        {
                            var combo = (ComboBox)s;
                            if (combo.SelectedIndex >= 0 && feature.Choices[combo.SelectedIndex] != feature.Current && !App.busy && !App.asking)
                            {
                                App.pendingLevels[(p, 0x14)] = feature.Choices[combo.SelectedIndex];
                                App.FlushLevels();
                            }
                        };
                        controls.Children.Add(Pair(Line(Icon("\uE790"), Text(colorTemperature)), Temp));
                    }
                }
                list.Add(Card(controls, 12));
            }
            var extra = shown.Where(f => !p.Adjustable(f)).ToArray();
            if (extra.Length > 0)
            {
                list.Add(Heading(L.T("显示器信息", "Display information")));
                foreach (var f in extra)
                    list.Add(Card(Pair(Text(f.Name), Text(f.Display))));
            }
            if (shown.Length == 0 && p.Items.Length > 0)
                list.Add(Small(L.T("可在“全部功能”中选择要显示的项目。", "Choose what to show here in All features.")));
        }

        void Features(Screen p)
        {
            var list = Page.Children;
            foreach (bool canEdit in new[] { true, false })
            {
                var items = p.Items.Where(f => p.Adjustable(f) == canEdit).ToArray();
                if (items.Length == 0)
                    continue;
                var label = Small(L.T("主页显示", "Show in Controls"));
                label.Margin = new Thickness(0, 8, 16, 0);
                var group = canEdit ? L.T("可调整", "Adjustable") : L.T("仅查看", "Read-only");
                list.Add(Pair(Heading(group + L.T($"（{items.Length}）", $" ({items.Length})")), label));
                foreach (var f in items)
                {
                    var show = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Width = 48, IsOn = VisibleOnHome(p, f) };
                    var description = L.T($"在主页显示{f.Name}", $"Show {f.Name} in Controls");
                    AutomationProperties.SetName(show, description);
                    ToolTipService.SetToolTip(show, description);
                    Toggles[f.Code] = show;
                    show.Toggled += (s, e) =>
                    {
                        var store = canEdit ? App.prefs.Hidden : App.prefs.ShownInfo;
                        if (!store.TryGetValue(p.Device.Id, out var ids))
                            store[p.Device.Id] = ids = [];
                        if (show.IsOn != canEdit)
                            ids.Add(f.Code);
                        else
                            ids.Remove(f.Code);
                        App.Save();
                        sub.Text = App.fault;
                        sub.Visibility = App.fault.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                    };
                    var value = Small(f.Display);
                    value.MaxWidth = 180;
                    list.Add(Card(Pair(Pair(Column(2, Text(f.Name), Small(p.Device.Internal ? "WMI" : $"VCP  0x{f.Code:X2}")), value), show, 19), 7));
                }
            }
        }

        void PortsPage(Screen p)
        {
            var list = Page.Children;
            var id = p.Device.Id;
            var f = p.Get(0x60);
            string active = f.Current != null ? L.T($"{f.Display}（0x{f.Current:X2}）", $"{f.Display} (0x{f.Current:X2})") : L.T("未能读取", "Unavailable");
            list.Add(Card(Pair(Text(L.T("当前输入", "Current input")), Text(active, 14, true))));
            list.Add(Heading(L.T("可切换端口", "Available inputs")));
            var available = p.Visible(App.prefs);
            foreach (var port in p.Ports)
            {
                var check = new CheckBox { Content = port.Name, IsChecked = available.Contains(port), MinWidth = 100 };
                ToolTipService.SetToolTip(check, L.T("在主页和托盘显示", "Show in Controls and the tray"));
                AutomationProperties.SetName(check, L.T($"在主页和托盘显示 {port.Name}", $"Show {port.Name} in Controls and the tray"));
                check.IsEnabled = available.Length > 1 || !available.Contains(port);
                check.Click += (s, e) =>
                {
                    if (!App.prefs.ExcludedPorts.TryGetValue(id, out var hidden))
                        App.prefs.ExcludedPorts[id] = hidden = [];
                    if (check.IsChecked == true)
                        hidden.Remove(port.Code);
                    else
                        hidden.Add(port.Code);
                    App.Save();
                    App.Render();
                };
                var button = new Button { Content = port.Code == f.Current ? L.T("当前输入", "Current input") : L.T("切换", "Switch"), IsEnabled = port.Code != f.Current, MinWidth = 88 };
                button.Click += (s, e) => App.RequestSource(Host, p, port);
                list.Add(Card(Pair(Line(check, Small($"0x{port.Code:X2}")), button)));
            }
            if (p.Ports.Length == 0)
                list.Add(Small(L.T("显示器没有列出可选择的端口。", "This display reported no selectable inputs.")));
            if (f.Choices.Length > 0)
                list.Add(Small(L.T("设备声明   ", "Reported codes   ") + string.Join("   ", f.Choices.Select(v => $"0x{v:X2}"))));
        }
    }
}
