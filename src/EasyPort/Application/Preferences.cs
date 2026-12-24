using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EasyPort;

internal enum TrayInputs
{
    Both, PortsOnly, ShortcutOnly
}
internal enum McpAccess
{
    Off, ReadOnly, Control
}

internal sealed class Preferences
{
    public InterfaceLanguage Language
    {
        get; set;
    }
    public string FontName { get; set; } = "";
    public List<HotkeyBinding> Hotkeys { get; set; } = new();
    public bool ConfirmInput { get; set; } = true;
    public bool Segmented { get; set; } = true;
    public TrayInputs TrayControls
    {
        get; set;
    }
    public McpAccess McpAccess
    {
        get; set;
    }
    public Dictionary<string, string> Aliases { get; set; } = new();
    internal const int MaxAliasLength = 32;
    internal string Name(DisplayDevice d) => Aliases.GetValueOrDefault(d.Id, d.Name);
    internal void Rename(DisplayDevice d, string value)
    {
        string name = value.Trim();
        if (name.Length == 0 || name == d.Name)
            Aliases.Remove(d.Id);
        else
            Aliases[d.Id] = name;
    }
    public Dictionary<string, uint> QuickTargets { get; set; } = new();
    public Dictionary<string, HashSet<uint>> ExcludedPorts { get; set; } = new();
    public Dictionary<string, HashSet<byte>> ShownInfo { get; set; } = new();
    public Dictionary<string, HashSet<byte>> Hidden { get; set; } = new();
#if TEST
    internal static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "test-"+Environment.ProcessId);
#else
    internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenPanel");
#endif
    static string FilePath => Path.Combine(Folder, "settings.json");

    internal static Preferences Open()
    {
        if (!File.Exists(FilePath))
            return new Preferences();
        var settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath));
        if (settings?.Aliases == null || !Enum.IsDefined(settings.Language) || settings.FontName == null ||
            settings.FontName.Length > 64 || settings.FontName.IndexOfAny([',', '#', '\r', '\n']) >= 0 ||
            settings.Hotkeys == null || settings.Hotkeys.Any(b => b == null || !b.IsValid) ||
            settings.Hotkeys.DistinctBy(b => (b.DeviceId, b.PortCode)).Count() != settings.Hotkeys.Count ||
            settings.Hotkeys.DistinctBy(b => (b.Modifiers, b.Key)).Count() != settings.Hotkeys.Count ||
            !Enum.IsDefined(settings.TrayControls) || !Enum.IsDefined(settings.McpAccess) ||
            settings.QuickTargets == null || settings.ExcludedPorts == null || settings.ExcludedPorts.ContainsValue(null) ||
            settings.ShownInfo == null || settings.ShownInfo.ContainsValue(null) || settings.Hidden == null || settings.Hidden.ContainsValue(null))
            throw new InvalidDataException("设置文件格式不正确，请检查 " + FilePath);
        foreach (string name in settings.Aliases.Values)
            if (string.IsNullOrWhiteSpace(name) || name.Length > MaxAliasLength || name.Contains('\n') || name.Contains('\r'))
                throw new InvalidDataException("显示器备注无效，请检查 " + FilePath);
        return settings;
    }

    internal void Save()
    {
        Directory.CreateDirectory(Folder);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this));
        File.Move(tmp, FilePath, true);
    }
}
