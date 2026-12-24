# EasyPort

[English](docs/README.en.md) | [使用指南](docs/guide.md) | [贡献指南](CONTRIBUTING.md) | [MIT](LICENSE)

EasyPort 是一款适用于 Windows 10 和 11 的多显示器控制工具。你可以从系统托盘单独调节每块屏幕的亮度，也可以用全局快捷键切换 HDMI 和 DisplayPort 输入源。

**[下载 Windows x64 安装包](https://github.com/Platinum044/EasyPort/releases/latest)**　从附件中选择 `EasyPort-版本号-Setup-x64.exe`。如果 v2.2.1 启动时提示找不到 `themeresources.xaml`，请直接安装 v2.2.2 或更高版本，原有设置会保留。

![EasyPort 显示器主页](docs/images/main.png)

## 功能

- 按屏幕查看分辨率、刷新率、连接方式和当前输入，支持自定义名称与常用控件。
- 扫描显示器的 VCP 功能，区分可调、只读和仅声明项。支持亮度、对比度、色温预设与 RGB 增益。
- 使用分段按钮或下拉列表切源。全局快捷键可直达某个端口，也可在该屏的可见端口之间循环。
- 托盘面板可同时显示端口和快捷按钮，也可只保留其中一项。设置中可预览布局。
- 简体中文、English 和跟随系统，支持已安装字体与登录启动。
- 可选本地 MCP 接口，默认关闭，支持只读或允许调节两种权限。

![托盘快速调节面板](docs/images/tray.png)

## 运行条件

支持 Windows 10 1809（内部版本 17763）及以上的 x64 系统，包括 Windows 11。用 `winver` 查看系统版本。安装包自带 .NET 10 和 WinUI 运行库，无需单独安装。Windows 10 使用纯色主题背景和系统窗口边角。

EasyPort 使用 C# 和 WinUI 3 开发，通过 WMI 调节内置屏亮度，通过 DDC/CI 控制外接显示器。可调项目因型号而异。请在显示器菜单中开启 DDC/CI，扩展坞、转接器及视频线也会影响通信。

**切换到其他输入可能让本机失去画面和控制通道。** 首次使用前请确认能通过显示器按键选回原输入。设备声明的端口不一定有信号。

## 从源码构建

安装 [.NET 10 SDK x64](https://dotnet.microsoft.com/download/dotnet/10.0)，在仓库根目录用 PowerShell 运行。首次还原需要连接 NuGet。

~~~powershell
dotnet restore .\src\EasyPort\EasyPort.csproj --locked-mode
dotnet publish .\src\EasyPort\EasyPort.csproj -c Release --no-restore -o .\artifacts\publish
.\artifacts\publish\EasyPort.exe
~~~

也可以打开 `EasyPort.slnx`。请保留整个发布目录，尤其是与 `EasyPort.exe` 同目录的 WinUI 资源索引 `EasyPort.pri`。

## 验证与目录

运行 `.\scripts\Test.ps1` 可执行模拟双屏测试。需要 Windows 交互桌面，测试使用独立配置和模拟显示器，不写真实硬件或登录启动项。截图输出到 `artifacts/test-snapshots/`，其中可能包含本机路径，请勿上传。

| 路径 | 内容 |
| --- | --- |
| `src/EasyPort/Application` | 调节队列、切回检测、设置、语言、快捷键与启动 |
| `src/EasyPort/Hardware` | 枚举显示器、解析能力、DDC/CI 与 WMI |
| `src/EasyPort/UI` | 主窗口、托盘、设置与外观 |
| `src/EasyPort/Mcp` | stdio 服务、命名管道与权限检查 |
| `src/EasyPort/Assets` | 应用图标与生成脚本 |
| `tests/EasyPort.Tests` | 通过 Mock 构建编入的 UI、设备和 MCP 集成测试 |

## 许可

EasyPort 自有源码及自绘图标采用 [MIT License](LICENSE)。NuGet 包和运行库遵循各自许可。公开分发编译产物前请核对[第三方组件说明](docs/dependencies.md)。
