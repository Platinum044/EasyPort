using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace EasyPort;

internal static class Program
{
    internal const string AppName = "EasyPort";
    internal static bool TrayLaunch;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int MessageBox(IntPtr hwnd, string message, string title, uint flags);

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--mcp"])
            return McpServer.Run();
        TrayLaunch = args is ["--tray"];
        try
        {
            if (args.Length > 0 && !TrayLaunch)
            {
                Console.OutputEncoding = new System.Text.UTF8Encoding(false);
                return Cli.RunCommand(args);
            }
            using var reopen = new EventWaitHandle(false, EventResetMode.AutoReset,
#if TEST
                @"Local\EasyPort.Tests." + Environment.ProcessId, out bool owner);
#else
                @"Local\EasyPort.Controller.2", out bool owner);
#endif
            if (!owner)
            {
                if (!TrayLaunch)
                    reopen.Set();
                return 0;
            }
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new Controller(reopen);
            });
            return Environment.ExitCode;
        }
        catch (Exception e)
        {
            if (args.Length == 0 || TrayLaunch)
                MessageBox(0, e.Message, Program.AppName, 16);
            else
                Console.WriteLine("ERROR " + e.Message);
            return 1;
        }
    }
}

sealed partial class Controller : Application, IXamlMetadataProvider
{
    static readonly bool Windows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
    readonly IXamlMetadataProvider provider = new Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider();
    public IXamlType GetXamlType(Type t) => provider.GetXamlType(t);
    public IXamlType GetXamlType(string name) => provider.GetXamlType(name);
    public XmlnsDefinition[] GetXmlnsDefinitions() => provider.GetXmlnsDefinitions();

    Window main, quick;
    TrayIcon tray;
    RegisteredWaitHandle reopenWait;
    MainView settings;
    TrayView popup;
    bool quitting, asking;
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PointInt32 point);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    static void Place(Window w, bool flyout)
    {
        GetCursorPos(out var pt);
        var work = DisplayArea.GetFromPoint(pt, DisplayAreaFallback.Primary).WorkArea;
        var aw = w.AppWindow;
        aw.Move(new PointInt32(work.X + 10, work.Y + 10));
        double scale = GetDpiForWindow(WindowNative.GetWindowHandle(w)) / 96.0;
        int width = Math.Min(work.Width - 32, (int)((flyout ? 410 : 1016) * scale));
        int height = Math.Min(work.Height - 64, (int)((flyout ? 430 : 696) * scale));
        aw.ResizeClient(new SizeInt32(width, height));
        var size = aw.Size;
        if (flyout)
            aw.Move(new PointInt32(work.X + work.Width - size.Width - 12, work.Y + work.Height - size.Height - 12));
        else
            aw.Move(new PointInt32(work.X + (work.Width - size.Width) / 2, work.Y + (work.Height - size.Height) / 2));
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            main = new Window { Title = Program.AppName };
            Resources.MergedDictionaries.Add(new XamlControlsResources());
            if (Windows11 && MicaController.IsSupported())
                main.SystemBackdrop = new MicaBackdrop();
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                main.ExtendsContentIntoTitleBar = true;
                if (Windows11)
                {
                    var caption = main.AppWindow.TitleBar;
                    caption.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
                    caption.ButtonBackgroundColor = caption.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
                }
            }
            var normal = (OverlappedPresenter)main.AppWindow.Presenter;
            normal.PreferredMinimumWidth = (int)(675 * GetDpiForWindow(WindowNative.GetWindowHandle(main)) / 96.0);
            normal.PreferredMinimumHeight = 470;
            main.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "EasyPort.ico"));
            quick = new Window();
            if (Windows11 && DesktopAcrylicController.IsSupported())
                quick.SystemBackdrop = new DesktopAcrylicBackdrop();
            var presenter = OverlappedPresenter.CreateForContextMenu();
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            quick.AppWindow.SetPresenter(presenter);
            quick.AppWindow.IsShownInSwitchers = false;
            if (Windows11)
            {
                const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
                int round = 2; // DWMWCP_ROUND
                Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(WindowNative.GetWindowHandle(quick),
                    DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int)));
            }
#if TEST
            prefs.Language=InterfaceLanguage.Chinese;
#endif
            BuildViews();
            hotkeys = new GlobalHotkeys(WindowNative.GetWindowHandle(main), HandleHotkey);
            main.AppWindow.Closing += (s, e) =>
            {
                if (!quitting)
                {
                    e.Cancel = true;
                    if (!asking)
                        main.AppWindow.Hide();
                }
            };
            quick.AppWindow.Closing += (s, e) =>
            {
                if (!quitting)
                {
                    e.Cancel = true;
                    if (!asking)
                        quick.AppWindow.Hide();
                }
            };
            quick.Activated += (s, e) =>
            {
                if (e.WindowActivationState == WindowActivationState.Deactivated && !asking && !popup.FlyoutOpen)
                    quick.AppWindow.Hide();
            };
            tray = new TrayIcon(WindowNative.GetWindowHandle(main), ShowQuick, ShowPreferences, Quit);
            if (prefs.McpAccess != McpAccess.Off)
                SetMcpAccess(prefs.McpAccess);
            Place(main, false);
#if TEST
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            TestRun();
#else
            if (Program.TrayLaunch)
                Scan(true);
            else
                ShowMain();
#endif
        }
        catch (Exception ex)
        {
#if TEST
            Console.WriteLine(ex);
#else
            Program.MessageBox(0, ex.Message, Program.AppName, 16);
#endif
            Environment.ExitCode = 1;
            Exit();
        }
    }

    void ShowMain()
    {
        if (asking)
            return;
        ActivateMain();
        Scan(true);
    }

    void ActivateMain()
    {
        quick.AppWindow.Hide();
        if (((OverlappedPresenter)main.AppWindow.Presenter).State == OverlappedPresenterState.Minimized)
            ((OverlappedPresenter)main.AppWindow.Presenter).Restore();
        main.AppWindow.Show();
        main.Activate();
        SetForegroundWindow(WindowNative.GetWindowHandle(main));
    }
    void ShowQuick()
    {
        if (asking)
            return;
        Place(quick, true);
        quick.AppWindow.Show();
        quick.Activate();
        SetForegroundWindow(WindowNative.GetWindowHandle(quick));
        Scan(false);
    }
    void Quit()
    {
        quitting = true;
        returnTimer.Stop();
        timer.Stop();
        pipe?.Dispose();
        reopenWait.Unregister(null);
        hotkeys.Dispose();
        tray.Dispose();
        quick.Close();
        main.Close();
        Exit();
    }
}
