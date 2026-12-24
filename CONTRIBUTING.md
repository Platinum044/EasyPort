# 参与 EasyPort

## 报告显示器问题

在仓库的 Issues → New issue 中选择「显示器兼容性问题」，说明显示器型号、连接顺序、DDC/CI 状态和复现步骤。遇到切源后失去画面时，可以用显示器按键选回原端口，无需为了报告问题再次切换。

请先遮盖截图或日志中的序列号、设备实例 ID、用户名、路径和私人备注。MCP 配置包含本机程序路径，设置文件可能包含设备标识和别名，请勿直接上传。

## 构建与测试

在 Windows 11 x64 上安装 .NET 10 SDK 和 Windows App Runtime 2.x x64。在仓库根目录打开 PowerShell，执行以下命令。

~~~powershell
dotnet restore .\src\EasyPort\EasyPort.csproj --locked-mode
dotnet publish .\src\EasyPort\EasyPort.csproj -c Release --no-restore -o .\artifacts\publish
.\scripts\Test.ps1
~~~

测试脚本需要本机可交互桌面。Mock 构建用模拟设备替代显示器通信和 WMI，不会调节真实显示器或切换输入源。GitHub Actions 构建 Release 和 Mock 并检查发布文件，图形界面测试需在本机运行。

## 提交前检查

- 每次提交聚焦一项改动，说明复现方式、修复效果和已完成的测试。区分模拟结果与实机结果。
- 界面改动请检查中英文、宽窄窗口和托盘显示。涉及输入源时，检查切换确认与取消行为。
- 变更依赖时同步更新并检查 `src/EasyPort/packages.lock.json`。
- 使用 `git diff --cached` 检查提交内容，排除构建产物、自动生成的测试截图和个人配置。
