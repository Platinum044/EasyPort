using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EasyPort;

// A null port cycles through the display's currently visible inputs.
internal sealed record HotkeyBinding(string DeviceId, uint? PortCode, uint Modifiers, uint Key)
{
    private const uint Alt = 1, Ctrl = 2, Shift = 4, F1 = 0x70, F11 = 0x7A;

    internal bool IsValid =>
        !string.IsNullOrWhiteSpace(DeviceId) && PortCode is null or <= byte.MaxValue &&
        Modifiers != 0 && (Modifiers & ~(Alt | Ctrl | Shift)) == 0 &&
        Key is >= 'A' and <= 'Z' or >= '0' and <= '9' or >= F1 and <= F11;

    internal string Label =>
        ((Modifiers & Ctrl) != 0 ? "Ctrl + " : "") +
        ((Modifiers & Alt) != 0 ? "Alt + " : "") +
        ((Modifiers & Shift) != 0 ? "Shift + " : "") +
        (Key >= F1 ? $"F{Key - F1 + 1}" : ((char)Key).ToString());
}

// All registrations belong to the main window and run on its UI thread.
internal sealed class GlobalHotkeys : IDisposable
{
    private readonly Dictionary<int, HotkeyBinding> bindings = new();
    private bool disposed;

    internal GlobalHotkeys(nint hwnd, Action<HotkeyBinding> invoke)
    {
#if !MOCK
        window = hwnd;
        this.invoke = invoke;
        callback = WindowProc;
        if (!SetWindowSubclass(window, callback, SubclassId, 0))
            throw new InvalidOperationException(L.T("无法接收全局快捷键消息。", "Could not receive global shortcut messages."));
#endif
    }

    // The valid modifier and virtual-key bits fit in the application ID range.
    private static int Id(HotkeyBinding binding) => (int)((binding.Modifiers << 8) | binding.Key);

    internal bool IsRegistered(HotkeyBinding binding) =>
        bindings.TryGetValue(Id(binding), out var current) && current == binding;

    internal bool TryAdd(HotkeyBinding binding, out string error)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!binding.IsValid)
        {
            error = L.T("快捷键或输入端口无效。", "Invalid shortcut or input port.");
            return false;
        }
        int id = Id(binding);
        if (bindings.ContainsKey(id))
        {
            error = L.T("此快捷键已在 EasyPort 中使用。", "This shortcut is already in use by EasyPort.");
            return false;
        }
#if !MOCK
        if (!RegisterHotKey(window, id, binding.Modifiers | ModNoRepeat, binding.Key))
        {
            int code = Marshal.GetLastPInvokeError();
            if (code != ErrorHotkeyAlreadyRegistered)
                throw new Win32Exception(code);
            error = L.T("此快捷键已被系统或其他应用占用。", "This shortcut is in use by Windows or another app.");
            return false;
        }
#endif
        bindings.Add(id, binding);
        error = "";
        return true;
    }

    internal void Remove(HotkeyBinding binding)
    {
        if (!IsRegistered(binding))
            return;
        int id = Id(binding);
#if !MOCK
        if (!UnregisterHotKey(window, id))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
#endif
        bindings.Remove(id);
    }

    public void Dispose()
    {
        if (disposed)
            return;
#if !MOCK
        foreach (var binding in bindings.Values)
            Remove(binding);
        if (!RemoveWindowSubclass(window, callback, SubclassId))
            throw new InvalidOperationException(L.T("无法移除快捷键消息处理程序。", "Could not remove the shortcut handler."));
#else
        bindings.Clear();
#endif
        disposed = true;
    }

#if !MOCK
    private const uint WmHotkey = 0x0312, WmDestroy = 0x0002, ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private const nuint SubclassId = 0x252;
    private readonly nint window;
    private readonly Action<HotkeyBinding> invoke;
    private readonly SubclassProc callback;

    private nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint extra)
    {
        if (message == WmHotkey && bindings.TryGetValue((int)wParam, out var binding))
        {
            invoke(binding);
            return 0;
        }
        if (message == WmDestroy)
            Dispose();
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint extra);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint extra);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
#endif
}
