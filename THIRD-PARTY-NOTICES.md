# 第三方组件与许可

本项目以 MIT 许可发布，详见 [LICENSE](LICENSE)。以下第三方组件随源码或产物分发，各自保持原有许可。

## 随产物分发

### .NET 10 运行时与 Windows Desktop Runtime（WinForms）
- 自包含发布（`dotnet publish --self-contained`）会把 .NET 运行时随产物一起分发。
- 版权：Microsoft Corporation；许可：MIT。
- 许可文本：https://github.com/dotnet/runtime/blob/main/LICENSE.TXT

### System.Management 10.0.0
- 用途：通过 WMI 读取 UWF 状态（`root\standardcimv2\embedded`）。
- 版权：Microsoft Corporation；许可：MIT。
- 来源：https://www.nuget.org/packages/System.Management

## 系统组件（不随产物分发）

- `uwfmgr.exe`、`dism.exe`、`schtasks.exe`、`sc.exe`、`fsutil.exe`、`powercfg.exe` 均为 Windows 自带组件，本程序只调用它们，不重新分发。

## 仅用于构建，不随产物分发

- .NET 10 SDK（MIT）
- GitHub Actions / `actions/checkout`、`actions/setup-dotnet`、`actions/upload-artifact`、`softprops/action-gh-release` 等工作流组件，遵循各自许可。