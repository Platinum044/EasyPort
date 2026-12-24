using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace EasyPort;

internal sealed class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 0x251, IconId = 0x251;
    private const uint WmLeftUp = 0x0202, WmRightUp = 0x0205, WmNcDestroy = 0x0082;
    private const uint NimAdd = 0, NimDelete = 2, NifMessage = 1, NifIcon = 2, NifTip = 4;
    private const uint ImageIcon = 1, LoadFromFile = 0x10, TpmRightButton = 2, TpmReturnCmd = 0x100;
    private readonly Action showFlyout, showSettings, exit;
    private readonly SubclassProc callback;
    private NotifyIconData data;

    internal TrayIcon(IntPtr hwnd, Action showFlyout, Action showSettings, Action exit)
    {
        this.showFlyout = showFlyout;
        this.showSettings = showSettings;
        this.exit = exit;
        callback = WindowProc;
        data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = hwnd,
            Id = IconId,
            Flags = NifMessage | NifIcon | NifTip,
            Message = Callback,
            Tip = Program.AppName,
            Info = "",
            Title = ""
        };
        string file = Path.Combine(AppContext.BaseDirectory, "EasyPort.ico");
        data.Icon = LoadImageW(0, file, ImageIcon, GetSystemMetrics(49), GetSystemMetrics(50), LoadFromFile);
        if (data.Icon == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error(), L.T("加载托盘图标失败。", "Could not load the tray icon."));
        if (!SetWindowSubclass(hwnd, callback, IconId, 0))
        {
            DestroyIcon(data.Icon);
            throw new InvalidOperationException(L.T("无法接收托盘消息。", "Could not receive system tray messages."));
        }
        if (!Shell_NotifyIconW(NimAdd, ref data))
        {
            RemoveWindowSubclass(hwnd, callback, IconId);
            DestroyIcon(data.Icon);
            throw new InvalidOperationException(L.T("无法添加托盘图标。", "Could not add the tray icon."));
        }
    }

    private nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint extra)
    {
        if (message == Callback && wParam == IconId)
        {
            if ((uint)lParam == WmLeftUp)
                showFlyout();
            else if ((uint)lParam == WmRightUp)
                OpenMenu();
            return 0;
        }
        if (message == WmNcDestroy)
            Dispose();
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void OpenMenu()
    {
        if (!GetCursorPos(out Point point))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        nint menu = CreatePopupMenu();
        if (menu == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        uint choice;
        try
        {
            if (!AppendMenuW(menu, 0, 1, L.T("打开设置", "Open settings")) || !AppendMenuW(menu, 0, 2, L.T("退出", "Exit")))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            SetForegroundWindow(data.Window);
            choice = TrackPopupMenu(menu, TpmRightButton | TpmReturnCmd, point.X, point.Y, 0, data.Window, 0);
            PostMessageW(data.Window, 0, 0, 0); // WM_NULL lets the next tray menu dismiss normally.
        }
        finally { DestroyMenu(menu); }
        if (choice == 1)
            showSettings();
        else if (choice == 2)
            exit();
    }

    public void Dispose()
    {
        if (data.Icon == 0)
            return;
        Shell_NotifyIconW(NimDelete, ref data);
        RemoveWindowSubclass(data.Window, callback, IconId);
        DestroyIcon(data.Icon);
        data.Icon = 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }
    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint extra);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);
    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint extra);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImageW(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool AppendMenuW(nint menu, uint flags, nuint item, string label);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
}
