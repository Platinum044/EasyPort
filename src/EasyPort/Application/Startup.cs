using Microsoft.Win32;
using System;

namespace EasyPort;

internal static class Startup
{
    internal static string Command => $"\"{Environment.ProcessPath}\" --tray";
#if MOCK
    internal static bool Enabled { get; set; }
#else
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "EasyPort.DisplayControl";

    internal static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            if (value)
                key.SetValue(Name, Command, RegistryValueKind.String);
            else
                key.DeleteValue(Name, false);
        }
    }
#endif
}
