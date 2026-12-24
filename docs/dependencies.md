# 第三方组件与分发

[MIT](../LICENSE) 适用于 EasyPort 自有代码和图标。仓库通过 NuGet 还原依赖，版本和包哈希记录在 [packages.lock.json](../src/EasyPort/packages.lock.json)。

| 组件 | 用途 | 来源 |
| --- | --- | --- |
| Microsoft.WindowsAppSDK.WinUI | WinUI 控件和窗口 | [NuGet](https://www.nuget.org/packages/Microsoft.WindowsAppSDK.WinUI/2.6.5) |
| Microsoft.WindowsAppSDK.Runtime | 应用目录内的 Windows App Runtime | [NuGet](https://www.nuget.org/packages/Microsoft.WindowsAppSDK.Runtime/2.6.5) |
| System.Management | 内置屏幕 WMI | [NuGet](https://www.nuget.org/packages/System.Management/10.0.14) |

- 源码仓库不包含 SDK、运行库、第三方 DLL 或字体文件。应用使用 Windows 已安装字体。
- 构建后，检查实际发布目录以及各包中的许可证、NOTICE 和第三方声明。应用宿主、Windows SDK 和传递依赖也可能附带条款。
- 发布二进制文件前，核对 Microsoft Windows App SDK 许可中第 3 节关于可分发代码、分发者和最终用户条款的要求。保留适用的许可与声明，并审查分发方式。工作流仅检查构建结果，不发布安装包。
- 不要将用户偏好、设备导出、本机 MCP 配置、证书或未脱敏的测试截图加入仓库。
