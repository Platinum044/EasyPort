using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EasyPort;

internal static class FontCatalog
{
    // EnumFontFamiliesEx returns one record per script and style. Offer each family once.
    static readonly Lazy<string[]> Families = new(Enumerate);
    internal static string[] Installed => Families.Value;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    unsafe struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, CharacterSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        public fixed char FaceName[32];
    }

    unsafe delegate int FontCallback(LogFont* font, nint metrics, uint type, nint data);
    [DllImport("user32.dll")] static extern nint GetDC(nint window);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll", ExactSpelling = true)] static extern int EnumFontFamiliesExW(nint dc, ref LogFont font, FontCallback callback, nint data, uint flags);

    static unsafe string[] Enumerate()
    {
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var dc = GetDC(0);
        if (dc == 0)
            throw new InvalidOperationException(L.T("无法列出已安装字体。", "Cannot enumerate installed fonts."));
        try
        {
            var query = new LogFont { CharacterSet = 1 }; // DEFAULT_CHARSET
            EnumFontFamiliesExW(dc, ref query, (font, _, _, _) =>
            {
                string name = new(font->FaceName);
                if (!name.StartsWith('@') && name.IndexOfAny([',', '#']) < 0)
                    names.Add(name);
                return 1;
            }, 0, 0);
        }
        finally { ReleaseDC(0, dc); }
        return names.ToArray();
    }
}

sealed partial class Controller
{
    void BuildViews()
    {
        L.Use(prefs.Language);
        string defaults = Windows11 ? "Segoe UI Variable Text, Noto Sans SC" : "Segoe UI, Microsoft YaHei UI";
        string family = prefs.FontName.Length == 0 ? defaults : prefs.FontName + ", " + defaults;
        Resources["ContentControlThemeFontFamily"] = new FontFamily(family);
        quick.Title = Program.AppName + L.T(" 快捷控制", " Quick controls");
        settings = new MainView(this, main);
        popup = new TrayView(this, quick);
        foreach (var window in new[] { main, quick })
        {
            var root = (Grid)window.Content;
            root.Language = L.Tag;
            if (window.SystemBackdrop is null)
                root.Background = (Brush)Resources["ApplicationPageBackgroundThemeBrush"];
        }
    }

    void ChangeAppearance(InterfaceLanguage language, string font)
    {
        bool rescan = language != prefs.Language;
        if (!rescan && font == prefs.FontName)
            return;
        prefs.Language = language;
        prefs.FontName = font;
        Save();
        // Let the native ComboBox close before replacing the root visuals.
        main.DispatcherQueue.TryEnqueue(() =>
        {
            BuildViews();
            settings.Show(null);
            Render();
            settings.ReturnToAppearance();
            if (rescan)
                Scan(true);
        });
    }

    sealed partial class MainView
    {
        internal ComboBox LanguageChoice, FontChoice;
        internal void ReturnToAppearance()
        {
            Groups.SelectedIndex = AppearanceSection;
            if (settingsMenu.Visibility == Visibility.Collapsed)
                Host.DispatcherQueue.TryEnqueue(() => GoToSection(AppearanceSection));
        }

        void AppearanceOptions(StackPanel area)
        {
            var language = L.T("界面语言", "Language");
            LanguageChoice = Choice(language, (int)App.prefs.Language, L.T("跟随系统", "System default"), "简体中文", "English");
            LanguageChoice.SelectionChanged += (s, e) =>
            {
                if (LanguageChoice.SelectedIndex >= 0)
                    App.ChangeAppearance((InterfaceLanguage)LanguageChoice.SelectedIndex, App.prefs.FontName);
            };
            area.Children.Add(Card(Pair(Line(Icon("\uE774"), Text(language)), LanguageChoice)));

            var label = L.T("界面字体", "Font");
            var families = FontCatalog.Installed;
            int index = Array.IndexOf(families, App.prefs.FontName) + 1;
            FontChoice = Choice(label, index, [L.T("默认字体", "Default"), .. families]);
            FontChoice.Width = 190;
            FontChoice.IsTextSearchEnabled = true;
            var reset = Tool("\uE777", L.T("恢复默认字体", "Reset font"), () => FontChoice.SelectedIndex = 0);
            reset.IsEnabled = index > 0;
            FontChoice.SelectionChanged += (s, e) =>
            {
                int i = FontChoice.SelectedIndex;
                if (i >= 0)
                    App.ChangeAppearance(App.prefs.Language, i == 0 ? "" : families[i - 1]);
            };
            area.Children.Add(Card(Pair(Line(Icon("\uE8D2"), Text(label)), Line(FontChoice, reset))));
        }
    }
}
