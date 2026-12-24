# EasyPort

[简体中文](../README.md) | [MIT license](../LICENSE)

EasyPort is a Windows 10 and 11 tray utility for multi-monitor setups. Adjust brightness per display, switch between HDMI and DisplayPort inputs with global hotkeys, and see which color controls your monitor supports.

**[Download the x64 installer](https://github.com/Platinum044/EasyPort/releases/latest)** for Windows 10 version 1809 (build 17763) or later, including Windows 11. Setup includes .NET 10 and the WinUI runtime. On Windows 10, windows use solid theme backgrounds and system corners.

If v2.2.1 reports a missing `themeresources.xaml` at startup, install v2.2.2 or later over it. Setup preserves your settings.

Built with C# and WinUI 3, EasyPort uses DDC/CI for external monitors and WMI for built-in display brightness.

![EasyPort display controls](images/english.png)

## Build on Windows

Install the .NET 10 x64 SDK. From the repository root, run the following PowerShell commands.

~~~powershell
dotnet restore .\src\EasyPort\EasyPort.csproj --locked-mode
dotnet publish .\src\EasyPort\EasyPort.csproj -c Release --no-restore -o .\artifacts\publish
.\artifacts\publish\EasyPort.exe
~~~

Keep all published files together. To run the simulated dual-display tests on an interactive Windows desktop, use `.\scripts\Test.ps1`. The test build excludes the hardware transport and uses isolated preferences.

## Controls

- Enable DDC/CI in the monitor menu. Use **All features** to see supported controls, reported values and advertised capabilities. Each monitor can expose different settings.
- Use **Inputs** to choose which ports appear on the home page and in the tray. Advertised ports may have no signal. Switching away can interrupt communication. Make sure you can switch back using the monitor buttons.
- In **Settings → Appearance**, select the system language, English or Simplified Chinese and choose an installed font. The reset button restores the default font.
- In **Settings → Hotkeys**, assign a combination per display to a port or to cycling through visible ports. Use Ctrl, Alt or Shift with A–Z, 0–9 or F1–F11. No keys are reserved by default. The input confirmation setting also applies to hotkeys.
- **AI access** is off by default. Choose read-only access or allow control, then copy the configuration into an MCP client that supports local stdio servers. Keep EasyPort running. Local clients under your Windows account can use the selected permissions. The configuration contains your local path.
- Closing the window keeps the app in the tray. Use **Quit** to unregister shortcuts and exit. Preferences are stored under `%LOCALAPPDATA%\ScreenPanel` for compatibility with earlier versions.

Do not share unredacted configuration files or logs. Third-party libraries have [separate terms](dependencies.md).
