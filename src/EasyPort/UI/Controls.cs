using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace EasyPort;

sealed partial class Controller
{
    static TextBlock Text(string title, int size = 14, bool bold = false) => new()
    {
        Text = title,
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
        FontFamily = (FontFamily)Current.Resources["ContentControlThemeFontFamily"],
        Language = L.Tag,
        Padding = new Thickness(0, 1, 0, 1),
        FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    static TextBlock Small(string title)
    {
        var t = Text(title, 12);
        t.TextWrapping = TextWrapping.Wrap;
        t.Opacity = .75;
        return t;
    }
    static TextBlock DeviceText(string name)
    {
        var label = Text(name, 15);
        label.Padding = new Thickness(0, 3, 0, 3);
        return label;
    }
    static FontIcon Icon(string glyph, int size = 16) => new() { Glyph = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
    static StackPanel Line(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items)
            row.Children.Add(item);
        return row;
    }
    static StackPanel Column(double gap, params UIElement[] items)
    {
        var stack = new StackPanel { Spacing = gap, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items)
            stack.Children.Add(item);
        return stack;
    }
    static Grid Pair(UIElement left, FrameworkElement right, double gap = 10)
    {
        Grid row = new()
        {
            ColumnSpacing = gap
        };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(left);
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return row;
    }
    static Border Card(UIElement child, double y = 10)
    {
        var card = (Border)XamlReader.Load("""
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                Background="{ThemeResource CardBackgroundFillColorDefaultBrush}"
                BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1"
                CornerRadius="{ThemeResource OverlayCornerRadius}" />
            """);
        card.Padding = new Thickness(16, y, 16, y);
        card.Child = child;
        return card;
    }
    static Button Tool(string glyph, string name, Action invoke)
    {
        var b = new Button { Content = Icon(glyph), MinWidth = 32, Padding = new Thickness(8), Style = (Style)Current.Resources["SubtleButtonStyle"] };
        ToolTipService.SetToolTip(b, name);
        AutomationProperties.SetName(b, name);
        b.Click += (s, e) => invoke();
        return b;
    }
    static TextBlock Heading(string title)
    {
        var h = Text(title, 15, true);
        h.Margin = new Thickness(0, 10, 0, 2);
        return h;
    }

    abstract class View(Controller app, Window host)
    {
        internal readonly Window Host = host;
        protected readonly Controller App = app;
        internal readonly Dictionary<(string, byte), Slider> Sliders = [];
        internal readonly Dictionary<string, ComboBox> Inputs = [];
        internal readonly Dictionary<string, SplitButton> Shortcuts = [];
        internal readonly Dictionary<string, Button[]> Segments = [];
        internal bool FlyoutOpen;
        internal readonly ProgressBar Progress = new() { Height = 3, Visibility = Visibility.Collapsed };
        internal readonly StackPanel Page = new() { Spacing = 6 };
        internal readonly ScrollViewer Viewer = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        internal void Loading(bool active)
        {
            Progress.IsIndeterminate = active;
            Progress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            Page.IsHitTestVisible = !active;
            Viewer.IsEnabled = !active;
        }
        protected void Reset()
        {
            Page.Children.Clear();
            Sliders.Clear();
            Inputs.Clear();
            Shortcuts.Clear();
            Segments.Clear();
            FlyoutOpen = false;
        }
        protected UIElement Level(Screen screen, MonitorFeature f, bool tray = false)
        {
            string name = f.Name;
            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                StepFrequency = 1,
                SmallChange = 1,
                LargeChange = 5,
                Value = f.Current.HasValue ? Math.Round(f.Current.Value * 100.0 / f.Max) : 0,
                IsEnabled = f.Current != null,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 65
            };
            var value = Text(f.Current != null ? f.Display : "—", 13);
            value.Width = 44;
            value.TextAlignment = TextAlignment.Right;
            AutomationProperties.SetName(slider, $"{App.prefs.Name(screen.Device)} {name}");
            Sliders[(screen.Device.Id, f.Code)] = slider;
            slider.ValueChanged += (s, e) =>
            {
                if (App.busy || App.asking)
                    return;
                int percent = (int)Math.Round(e.NewValue);
                value.Text = percent + "%";
                App.ScheduleLevel(screen, f, percent);
            };
            var first = f.Code switch
            {
                0x10 => Line(Icon("\uE706"), Text(L.T("亮度", "Brightness"))),
                0x12 => Line(Windows11 ? Icon("\uE7A1") : new FontIcon
                {
                    Glyph = "\u25D0", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 16
                }, Text(L.T("对比度", "Contrast"))),
                _ => Line(Text(name))
            };
            first.MinWidth = tray ? 65 : 100;
            var grid = Pair(slider, value, 6);
            grid.ColumnDefinitions.Insert(0, new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(value, 2);
            grid.Children.Add(first);
            return grid;
        }

        protected StackPanel Source(Screen screen, bool compact, TrayInputs? sample = null)
        {
            bool preview = sample.HasValue;
            var ports = screen.Visible(App.prefs);
            var current = screen.Get(0x60).Current;
            int active = Array.FindIndex(ports, p => p.Code == current);
            string now = screen.Active >= 0 ? screen.Ports[screen.Active].Name : current.HasValue ? $"0x{current:X2}" : L.T("未知", "Unknown");
            var area = Column(8);
            if (ports.Length == 0)
            {
                area.Children.Add(Text(L.T("当前输入   ", "Current input   ") + now));
                area.Children.Add(Small(L.T("显示器没有报告可选端口。", "This display reported no selectable inputs.")));
                return area;
            }

            var layout = sample ?? (compact ? App.prefs.TrayControls : TrayInputs.Both);
            if (preview)
            {
                if (layout != TrayInputs.PortsOnly)
                {
                    var shortcut = Shortcut(screen, ports, true);
                    shortcut.HorizontalAlignment = HorizontalAlignment.Stretch;
                    area.Children.Add(shortcut);
                }
                // Show two adjacent segments at readable size in the style swatch.
                if (App.prefs.Segmented && ports.Length > 2)
                {
                    int start = Math.Max(0, active - 1);
                    ports = ports[start..(start + 2)];
                    active -= start;
                }
            }
            else
            {
                var label = Line(Icon("\uE8B5"), Text(L.T("输入源", "Input")));
                if (active < 0 || layout == TrayInputs.ShortcutOnly)
                    label.Children.Add(Small(now));
                if (layout == TrayInputs.PortsOnly)
                    area.Children.Add(label);
                else
                    area.Children.Add(Pair(label, Shortcut(screen, ports, false)));
            }
            if (layout == TrayInputs.ShortcutOnly)
                return area;

            if (!App.prefs.Segmented)
            {
                var combo = new ComboBox { PlaceholderText = now, MinWidth = 112, VerticalAlignment = VerticalAlignment.Center, IsTabStop = !preview };
                foreach (var port in ports)
                    combo.Items.Add(port.Name);
                combo.SelectedIndex = active;
                if (!preview)
                {
                    combo.DropDownOpened += (s, e) => FlyoutOpen = true;
                    combo.DropDownClosed += (s, e) => FlyoutOpen = false;
                    combo.SelectionChanged += (s, e) =>
                    {
                        if (combo.SelectedIndex >= 0)
                            App.RequestSource(Host, screen, ports[combo.SelectedIndex]);
                    };
                    Inputs[screen.Device.Id] = combo;
                }
                AutomationProperties.SetName(combo, App.prefs.Name(screen.Device) + L.T(" 输入源", " input"));
                combo.HorizontalAlignment = HorizontalAlignment.Stretch;
                area.Children.Add(combo);
            }
            else
                area.Children.Add(PortButtons(screen, ports, active, compact, preview));
            return area;
        }

        SplitButton Shortcut(Screen screen, Port[] ports, bool preview)
        {
            var target = screen.Target(App.prefs);
            var shortcut = new SplitButton
            {
                Content = Line(Icon("\uE945"), Text(L.T("切到 ", "Use ") + target.Name)),
                IsTabStop = !preview,
                Padding = new Thickness(11, 5, 11, 5),
                MinHeight = 34,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (preview)
                return shortcut;
            var choose = new MenuFlyout();
            choose.Items.Add(new MenuFlyoutItem { Text = L.T("设置快捷目标", "Set shortcut target"), IsEnabled = false });
            foreach (var port in ports)
            {
                var item = new RadioMenuFlyoutItem { Text = port.Name, GroupName = Host.Title + screen.Device.Id, IsChecked = port == target };
                item.Click += (s, e) => App.SaveTarget(screen, port);
                choose.Items.Add(item);
            }
            choose.Opened += (s, e) => FlyoutOpen = true;
            choose.Closed += (s, e) => FlyoutOpen = false;
            shortcut.Flyout = choose;
            AutomationProperties.SetName(shortcut, L.T("快捷切换到 ", "Switch to ") + target.Name);
            ToolTipService.SetToolTip(shortcut, L.T("点击箭头设置快捷目标", "Select the arrow to set the shortcut target"));
            shortcut.Click += (s, e) => App.RequestSource(Host, screen, target);
            Shortcuts[screen.Device.Id] = shortcut;
            return shortcut;
        }

        UIElement PortButtons(Screen screen, Port[] ports, int active, bool compact, bool preview)
        {
            var track = (Border)XamlReader.Load("""
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    CornerRadius="5" Background="{ThemeResource ControlFillColorSecondaryBrush}"/>
                """);
            var labels = new Grid { MinWidth = ports.Length * (compact ? 80 : 92) };
            track.Child = labels;
            var marker = (Border)XamlReader.Load("""
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    CornerRadius="5" Background="{ThemeResource AccentFillColorDefaultBrush}"/>
                """);
            if (active >= 0)
            {
                Grid.SetColumn(marker, active);
                labels.Children.Add(marker);
            }
            var buttons = new Button[ports.Length];
            if (!preview)
                Segments[screen.Device.Id] = buttons;
            for (int i = 0; i < ports.Length; i++)
            {
                var port = ports[i];
                labels.ColumnDefinitions.Add(new ColumnDefinition());
                var text = Text(port.Name, 14);
                var button = new Button
                {
                    Content = text,
                    MinHeight = 36,
                    Padding = new Thickness(6, 6, 6, 5),
                    IsTabStop = !preview,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Style = (Style)Current.Resources["SubtleButtonStyle"]
                };
                buttons[i] = button;
                if (i == active)
                    text.Foreground = (Brush)Current.Resources["TextOnAccentFillColorPrimaryBrush"];
                AutomationProperties.SetName(button, App.prefs.Name(screen.Device) + " " + port.Name);
                AutomationProperties.SetItemStatus(button, i == active ? L.T("当前输入", "Current input") : "");
                if (!preview)
                    button.Click += (s, e) => App.RequestSource(Host, screen, port, () =>
                    {
                        if (active < 0)
                            return;
                        var move = new TranslateTransform();
                        marker.RenderTransform = move;
                        var slide = new DoubleAnimation
                        {
                            To = button.ActualOffset.X - buttons[active].ActualOffset.X,
                            Duration = TimeSpan.FromMilliseconds(180),
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                        };
                        Storyboard.SetTarget(slide, move);
                        Storyboard.SetTargetProperty(slide, "X");
                        var animation = new Storyboard();
                        animation.Children.Add(slide);
                        ((TextBlock)buttons[active].Content).ClearValue(TextBlock.ForegroundProperty);
                        text.Foreground = (Brush)Current.Resources["TextOnAccentFillColorPrimaryBrush"];
                        animation.Begin();
                    });
                Grid.SetColumn(button, i);
                labels.Children.Add(button);
            }
            if (ports.Length > (compact ? 4 : 5))
                return new ScrollViewer
                {
                    Content = track,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollMode = ScrollMode.Enabled,
                    VerticalScrollMode = ScrollMode.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
                };
            return track;
        }
    }

    void SaveTarget(Screen screen, Port port)
    {
        prefs.QuickTargets[screen.Device.Id] = port.Code;
        Save();
        Render();
    }
}
