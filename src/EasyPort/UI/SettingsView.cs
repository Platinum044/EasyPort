using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Windows.ApplicationModel.DataTransfer;

namespace EasyPort;

sealed partial class Controller
{
    sealed partial class MainView
    {
        internal readonly ListView Groups = new() { SelectionMode = ListViewSelectionMode.Single, MinHeight = 0 };
        internal readonly StackPanel settingsMenu = new() { Width = 172, Spacing = 8, Margin = new Thickness(0, 0, 24, 0), Visibility = Visibility.Collapsed };
        internal readonly TextBox search = new() { PlaceholderText = L.T("搜索设置", "Search settings") };
        readonly TextBlock noResults = Small(L.T("没有匹配的设置", "No settings found"));
        const int AppearanceSection = 4;
        readonly (string Title, string Icon, string Terms)[] categories = [
            (L.T("托盘面板","Tray panel"),"\uE7F4","托盘 预览 样式 亮度 快捷按钮 输入源控件 端口选择 分段按钮 两者都显示 tray preview ports shortcut both"),
            (L.T("输入源","Input"),"\uE8B5","输入源 显示方式 下拉列表 样式 按钮 切换 确认 快捷目标 HDMI source selector segments confirm shortcut dropdown"),
            (L.T("AI 访问","AI access"),"\uE99A","AI MCP 权限 调节 服务 只读 配置 人工智能 access permission configuration"),
            (L.T("启动与后台","Startup"),"\uE7E8","常规 启动 登录 自动 开机 自启动 后台 系统托盘 退出 版本 关于 startup background quit version sign-in"),
            (L.T("语言与外观","Appearance"),"\uE790","界面 英文 简体中文 语言 字体 外观 language english font display appearance"),
            (L.T("快捷键","Hotkeys"),"\uE765","全局快捷键 指定端口 切换 循环 keyboard shortcuts hotkey cycle port")
        ];
        internal ComboBox Access;
        internal TextBox ClientConfig;
        internal readonly RadioButton[] LayoutChoices = new RadioButton[3];
        readonly Viewbox[] previews = new Viewbox[3];
        internal ToggleSwitch AutoStart;
        StackPanel[] sections;
        bool tracking;
        double? sectionOffset;

        void ConfigureSettingsMenu()
        {
            AutomationProperties.SetName(search, L.T("搜索设置", "Search settings"));
            settingsMenu.Children.Add(search);
            settingsMenu.Children.Add(Groups);
            foreach (var group in categories)
            {
                var item = new ListViewItem { Content = Line(Icon(group.Icon), Text(group.Title)), MinHeight = 40 };
                AutomationProperties.SetName(item, group.Title);
                Groups.Items.Add(item);
            }
            Groups.SelectedIndex = 0;
            Groups.SelectionChanged += (s, e) =>
            {
                if (tracking || sections == null || Groups.SelectedIndex < 0)
                    return;
                GoToSection(Groups.SelectedIndex);
            };
            search.TextChanged += (s, e) => FilterSettings();
            Viewer.ViewChanged += (s, e) =>
            {
                if (e.IsIntermediate || sections == null || settingsMenu.Visibility != Visibility.Visible)
                    return;
                // The last sections can share a scroll position. Keep the one the user picked.
                if (Viewer.ScrollableHeight <= 0 || (sectionOffset is double target &&
                    Math.Abs(target - Viewer.VerticalOffset) < 1))
                    return;
                sectionOffset = null;
                bool atEnd = Viewer.ScrollableHeight - Viewer.VerticalOffset < 1;
                var current = Array.FindLastIndex(sections, p => p.Visibility == Visibility.Visible &&
                    (atEnd || p.TransformToVisual(Viewer).TransformPoint(new Windows.Foundation.Point()).Y < 12));
                if (current < 0)
                    return;
                tracking = true;
                Groups.SelectedIndex = current;
                tracking = false;
            };
        }

        void GoToSection(int index)
        {
            if (index < 0 || !SettingsOpen)
                return;
            Viewer.UpdateLayout();
            var offset = sections[index].TransformToVisual(Page).TransformPoint(new Windows.Foundation.Point()).Y;
            sectionOffset = Math.Clamp(offset, 0, Viewer.ScrollableHeight);
            Viewer.ChangeView(null, sectionOffset, null, true);
        }

        void FilterSettings()
        {
            var filter = settingsMenu.Visibility == Visibility.Visible ? search.Text.Trim() : "";
            int first = -1;
            tracking = true;
            for (int i = 0; i < sections.Length; i++)
            {
                var group = categories[i];
                bool show = (group.Title + " " + group.Terms).Contains(filter, StringComparison.OrdinalIgnoreCase);
                if (show && first < 0)
                    first = i;
                sections[i].Visibility = ((ListViewItem)Groups.Items[i]).Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
            noResults.Visibility = first < 0 ? Visibility.Visible : Visibility.Collapsed;
            Groups.SelectedIndex = first;
            tracking = false;
            sectionOffset = 0;
            Viewer.ChangeView(null, 0, null, true);
        }


        void PersistOption()
        {
            App.Save();
            sub.Text = App.fault;
            sub.Visibility = App.fault.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void PreviewTray(Screen panel)
        {
            if (panel == null)
                return;
            for (int i = 0; i < previews.Length; i++)
            {
                var sample = Source(panel, true, (TrayInputs)i);
                // Center single-control previews within the same canvas as the two-control style.
                var surface = new Grid { MinWidth = 180, Height = 78 };
                surface.Children.Add(sample);
                previews[i].Child = surface;
            }
        }

        Border TrayLayouts(Screen panel)
        {
            string[] names = [L.T("两者都显示", "Show both"), L.T("仅端口选择", "Ports only"), L.T("仅快捷按钮", "Shortcut only")];
            var tiles = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            for (int i = 0; i < names.Length; i++)
            {
                var layout = (TrayInputs)i;
                var choice = new RadioButton
                {
                    Content = names[i],
                    GroupName = "TrayLayout",
                    MinWidth = 0,
                    MinHeight = 30,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    IsChecked = App.prefs.TrayControls == layout
                };
                LayoutChoices[i] = choice;
                AutomationProperties.SetName(choice, names[i]);
                var canvas = (Border)XamlReader.Load("""
                    <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      CornerRadius="4" Height="74" Padding="6,4" IsHitTestVisible="False"
                      Background="{ThemeResource ApplicationPageBackgroundThemeBrush}"/>
                    """);
                canvas.Child = previews[i] = new Viewbox();
                if (panel == null)
                    canvas.Visibility = Visibility.Collapsed;
                var tile = (Border)XamlReader.Load("""
                    <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      CornerRadius="7" BorderThickness="1" Padding="5,5,5,2"
                      Background="Transparent" BorderBrush="{ThemeResource DividerStrokeColorDefaultBrush}"/>
                    """);
                var selected = (Border)XamlReader.Load("""
                    <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      CornerRadius="7" BorderThickness="1" IsHitTestVisible="False"
                      Background="{ThemeResource ControlFillColorDefaultBrush}"
                      BorderBrush="{ThemeResource AccentFillColorDefaultBrush}"/>
                    """);
                selected.Visibility = choice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                tile.Child = Column(2, canvas, choice);
                tile.Tapped += (s, e) => choice.IsChecked = true;
                choice.Checked += (s, e) =>
                {
                    selected.Visibility = Visibility.Visible;
                    if (App.prefs.TrayControls == layout)
                        return;
                    App.prefs.TrayControls = layout;
                    PersistOption();
                    App.popup.Refresh();
                };
                choice.Unchecked += (s, e) => selected.Visibility = Visibility.Collapsed;
                var cell = new Grid();
                cell.Children.Add(selected);
                cell.Children.Add(tile);
                tiles.Children.Add(cell);
            }
            tiles.SizeChanged += (s, e) =>
            {
                int count = e.NewSize.Width < 426 ? 2 : 3;
                if (tiles.ColumnDefinitions.Count == count)
                    return;
                tiles.ColumnDefinitions.Clear();
                tiles.RowDefinitions.Clear();
                for (int i = 0; i < count; i++)
                    tiles.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 0; i < names.Length; i++)
                {
                    if (i % count == 0)
                        tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetColumn((FrameworkElement)tiles.Children[i], i % count);
                    Grid.SetRow((FrameworkElement)tiles.Children[i], i / count);
                    Grid.SetColumnSpan((FrameworkElement)tiles.Children[i], i == 2 && count == 2 ? 2 : 1);
                }
            };
            PreviewTray(panel);
            return Card(Column(10, Line(Icon("\uE8B5"), Text(L.T("输入源控件", "Input controls"))), tiles), 12);
        }

        void UpdateTray(Screen panel)
        {
            PersistOption();
            App.popup.Refresh();
            PreviewTray(panel);
        }

        static ComboBox Choice(string name, int index, params string[] entries)
        {
            var combo = new ComboBox { MinWidth = 164, MinHeight = 34 };
            // The native popup borrows the selected item. Keep its row height stable.
            // Focus may bring the control into view, but not its popup margins.
            combo.BringIntoViewRequested += (s, e) =>
            {
                if (e.TargetElement == combo)
                    e.TargetRect = new Windows.Foundation.Rect(0, 0, combo.ActualWidth, combo.ActualHeight);
            };
            combo.ItemsSource = entries;
            combo.SelectedIndex = index;
            AutomationProperties.SetName(combo, name);
            return combo;
        }

        static StackPanel SwitchWithState(ToggleSwitch toggle, string name)
        {
            AutomationProperties.SetName(toggle, name);
            toggle.OnContent = toggle.OffContent = "";
            toggle.MinWidth = 0;
            toggle.Width = 40;
            var state = Text(toggle.IsOn ? L.T("开", "On") : L.T("关", "Off"));
            toggle.Toggled += (s, e) => state.Text = toggle.IsOn ? L.T("开", "On") : L.T("关", "Off");
            var row = Line(state, toggle);
            row.HorizontalAlignment = HorizontalAlignment.Right;
            return row;
        }

        void Options()
        {
            int last = Groups.SelectedIndex;
            var tray = Column(8);
            var source = Column(8);
            var ai = Column(8);
            var general = Column(8);
            var appearance = Column(8);
            var keys = Column(8);
            sections = [tray, source, ai, general, appearance, keys];
            for (int i = 0; i < sections.Length; i++)
            {
                var heading = Text(categories[i].Title, 16, true);
                heading.Margin = new Thickness(0, i == 0 ? 4 : 16, 0, 4);
                sections[i].Children.Add(heading);
                Page.Children.Add(sections[i]);
            }
            Page.Children.Add(noResults);

            var samplePanel = App.screens.FirstOrDefault(p => p.Visible(App.prefs).Length > 0);
            tray.Children.Add(TrayLayouts(samplePanel));

            Mode = Choice(L.T("输入源显示方式", "Input style"), App.prefs.Segmented ? 0 : 1, L.T("分段按钮", "Segments"), L.T("下拉列表", "Dropdown"));
            Mode.SelectionChanged += (s, e) =>
            {
                if (Mode.SelectedIndex < 0)
                    return;
                App.prefs.Segmented = Mode.SelectedIndex == 0;
                UpdateTray(samplePanel);
            };
            source.Children.Add(Card(Pair(Line(Icon("\uE8FD"), Text(L.T("端口选择样式", "Port selector"))), Mode)));
            Confirmation = new ToggleSwitch { IsOn = App.prefs.ConfirmInput };
            Confirmation.Toggled += (s, e) =>
            {
                App.prefs.ConfirmInput = Confirmation.IsOn;
                PersistOption();
            };
            source.Children.Add(Card(Pair(Line(Icon("\uE8FB"), Text(L.T("切换输入源前确认", "Confirm input changes"))),
                SwitchWithState(Confirmation, L.T("切换输入源前确认", "Confirm input changes")))));
            source.Children.Add(Heading(L.T("快捷切换目标", "Shortcut targets")));
            TargetChoice = null;
            foreach (var p in App.screens.Where(p => p.Ports.Length > 0))
            {
                var options = p.Visible(App.prefs);
                var combo = Choice(App.prefs.Name(p.Device) + L.T(" 快捷目标", " shortcut target"), Array.IndexOf(options, p.Target(App.prefs)),
                    options.Select(port => port.Name).ToArray());
                combo.SelectionChanged += (s, e) =>
                {
                    if (combo.SelectedIndex < 0)
                        return;
                    App.prefs.QuickTargets[p.Device.Id] = options[combo.SelectedIndex].Code;
                    UpdateTray(samplePanel);
                };
                TargetChoice = combo;
                source.Children.Add(Card(Pair(Column(3, Text(App.prefs.Name(p.Device)), Small(L.T("显示器 ", "Display ") + p.Device.Number)), combo)));
            }
            if (TargetChoice == null)
                source.Children.Add(Small(L.T("没有可切换输入源的显示器。", "No display with selectable inputs.")));

            McpOptions(ai);
            StartupOptions(general);
            AppearanceOptions(appearance);
            HotkeyOptions(keys);
            FilterSettings();
            if (last > 0 && sections[last].Visibility == Visibility.Visible)
            {
                tracking = true;
                Groups.SelectedIndex = last;
                tracking = false;
                Host.DispatcherQueue.TryEnqueue(() => GoToSection(last));
            }
        }

        void McpOptions(StackPanel area)
        {
            Access = Choice(L.T("MCP 访问权限", "MCP access"), (int)App.prefs.McpAccess, L.T("关闭", "Off"), L.T("只读", "Read only"), L.T("允许调节", "Allow control"));
            area.Children.Add(Card(Pair(Line(Icon("\uE774"), Text(L.T("MCP 访问权限", "MCP access"))), Access)));
            var status = Small("");
            var config = JsonSerializer.Serialize(new
            {
                mcpServers = new
                {
                    easyport = new
                    {
                        command = Environment.ProcessPath,
                        args = new[] { "--mcp" }
                    }
                }
            }, new JsonSerializerOptions { WriteIndented = true });
            ClientConfig = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                FontSize = 13
            };
            // A single-line WinUI TextBox discards everything after the first newline.
            ClientConfig.Text = config;
            AutomationProperties.SetName(ClientConfig, L.T("MCP 客户端配置", "MCP client configuration"));
            var copy = new Button { Content = L.T("复制配置", "Copy config") };
            copy.Click += (s, e) =>
            {
                var data = new DataPackage();
                data.SetText(config);
                Clipboard.SetContent(data);
                copy.Content = L.T("已复制", "Copied");
            };
            var details = Column(8, Pair(Heading(L.T("客户端配置", "Client configuration")), copy), ClientConfig, Small(L.T("仅限当前 Windows 用户。连接时请保持 EasyPort 运行。", "Only the current Windows user can connect. Keep EasyPort running.")));
            void RefreshAccess()
            {
                status.Text = App.mcpError.Length > 0 ? App.mcpError : App.prefs.McpAccess switch
                {
                    McpAccess.Off => L.T("未启用本机 MCP 服务。", "The local MCP service is off."),
                    McpAccess.ReadOnly => L.T("允许读取显示器名称、参数、功能和输入端口。", "Clients can read display names, details, features and inputs."),
                    _ => L.T("允许读取和调节显示器。切源遵循「切换输入源前确认」设置。", "Clients can read and adjust displays. Input changes follow the confirmation setting.")
                };
                details.Visibility = App.prefs.McpAccess == McpAccess.Off ? Visibility.Collapsed : Visibility.Visible;
            }
            RefreshAccess();
            Access.SelectionChanged += (s, e) =>
            {
                if (Access.SelectedIndex < 0 || Access.SelectedIndex == (int)App.prefs.McpAccess)
                    return;
                App.SetMcpAccess((McpAccess)Access.SelectedIndex);
                Access.SelectedIndex = (int)App.prefs.McpAccess;
                PersistOption();
                RefreshAccess();
            };
            area.Children.Add(status);
            area.Children.Add(details);
        }

        void StartupOptions(StackPanel area)
        {
            AutoStart = new ToggleSwitch();
            var error = Small("");
            error.Visibility = Visibility.Collapsed;
            void ConfigureStartup(bool? value)
            {
                try
                {
                    if (value.HasValue)
                        Startup.Enabled = value.Value;
                    AutoStart.IsOn = Startup.Enabled;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    AutoStart.IsEnabled = false;
                    error.Text = L.T("启动项访问失败。", "Could not access startup settings. ") + ex.Message;
                    error.Visibility = Visibility.Visible;
                }
            }
            ConfigureStartup(null);
            AutoStart.Toggled += (s, e) => ConfigureStartup(AutoStart.IsOn);
            area.Children.Add(Card(Pair(Column(3, Text(L.T("登录 Windows 时启动", "Start at Windows sign-in")), Small(L.T("启动到系统托盘", "Start in the system tray"))),
                SwitchWithState(AutoStart, L.T("登录 Windows 时启动", "Start at Windows sign-in")))));
            area.Children.Add(error);
            var quit = new Button { Content = L.T("退出程序", "Quit") };
            quit.Click += (s, e) => App.Quit();
            area.Children.Add(Card(Pair(Column(3, Text("EasyPort", 15, true),
                Small(typeof(Program).Assembly.GetName().Version.ToString(3))), quit)));
        }
    }
}
