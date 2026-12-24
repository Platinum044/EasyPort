# 参与 EasyPort

## 报告显示器问题

在仓库的 Issues → New issue 中选择「显示器兼容性问题」，说明显示器型号、连接顺序、DDC/CI 状态和复现步骤。遇到切源后失去画面时，可以用显示器按键选回原端口，无需为了报告问题再次切换。

请先遮盖截图或日志中的序列号、设备实例 ID、用户名、路径和私人备注。MCP 配置包含本机程序路径，设置文件可能包含设备标识和别名，请勿直接上传。

## 构建与测试

在 Windows 10 1809 或更高版本的 x64 系统上安装 .NET 10 SDK。在仓库根目录打开 PowerShell，执行以下命令。

~~~powershell
dotnet restore .\src\EasyPort\EasyPort.csproj --locked-mode
dotnet publish .\src\EasyPort\EasyPort.csproj -c Release --no-restore -o .\artifacts\publish
.\scripts\Test.ps1
~~~

测试脚本需要本机可交互桌面。脚本从发布目录启动 Mock 版本，用模拟设备替代显示器通信和 WMI，不会调节真实显示器或切换输入源。GitHub Actions 构建 Release 和 Mock 并检查发布文件，图形界面测试需在本机运行。

发布前确认安装目录中的 `EasyPort.exe` 和 `EasyPort.pri` 同级。在 Windows 10 上分别测试直接启动和 `--tray` 启动，再次运行时应显示主窗口。仅检查 `bin` 目录无法发现发布时遗漏的 WinUI 主题资源。

## 生成安装包

使用 PowerShell 7.2 或更高版本和 NSIS 3.13。将 `makensis.exe` 所在目录加入 PATH，或用 `-MakeNSIS` 指定编译器路径。

~~~powershell
.\scripts\Build-Installer.ps1 -Revision (git rev-parse HEAD)
~~~

安装包和 SHA-256 校验文件位于 `artifacts/setup/` 下的独立目录。加上 `-TestExtract` 可生成仅在该目录中测试安装和卸载的版本，不创建快捷方式和注册表项。请勿将测试版作为发布附件。

## 提交前检查

- 每次提交聚焦一项改动，说明复现方式、修复效果和已完成的测试。区分模拟结果与实机结果。
- 界面改动请检查中英文、宽窄窗口和托盘显示。涉及输入源时，检查切换确认与取消行为。
- 变更依赖时同步更新并检查 `src/EasyPort/packages.lock.json`。
- 使用 `git diff --cached` 检查提交内容，排除构建产物、自动生成的测试截图和个人配置。
