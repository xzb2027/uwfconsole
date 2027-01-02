# UWF 系统保护控制台（UwfConsole）

> 给 Windows 11 IoT 企业版 LTSC 用的统一写入筛选器（UWF）图形控制台。

**[下载最新版](https://github.com/xzb2027/uwfconsole/releases/latest)** · 安装包 `UwfConsoleSetup-v2.2.exe` / 绿色版 `UwfConsole-v2.2.exe`

- **平台**：Windows 11 IoT 企业版 LTSC（需启用 UWF 可选功能）
- **Windows 签名**：当前 Windows 产物未做 Authenticode 代码签名，SmartScreen 可能提示未知发布者。
- **技术栈**：C# WinForms（.NET 10）自包含单文件
- **界面**：原生深色面板 + 任务栏托盘 + 开机自启
- **当前版本**：2.2.0 · **许可证**：[MIT](LICENSE)

![主面板](UwfConsole/screenshots/01-主面板-未保护.png)

## 这是什么

UWF（统一写入筛选器）能把对 C 盘的写入重定向到覆盖层，重启后丢弃，适合想让系统盘保持干净的场景。UwfConsole 把 `uwfmgr` 的常用操作做成图形面板：查看当前 / 下次会话保护状态、一键开启或关闭保护、管理待重启更改、覆盖层大小与阈值、排除目录、开机自启和运行日志。

## 快速开始

1. 在 [Releases](https://github.com/xzb2027/uwfconsole/releases/latest) 下载安装包（推荐）或单文件绿色版。
2. 安装向导会检查并启用 Windows 的 UWF 可选功能；如果刚启用组件，先重启一次。
3. 打开控制台，先设置“开机自启”，再点主面板按钮开启保护；保存后需要重启才会进入保护状态。

> 注意：开启保护后 C 盘改动重启会丢弃；需要更新系统或安装软件时，先关闭保护并重启，或使用服务模式。详细说明见下方“安全语义与已知限制”。

## 功能

- **主面板**：灯与大字只表示当前这次开机会话的真实状态（红色未保护 / 绿色保护中）；三格读数（保护卷 / 覆盖层用量与上限 / 下次启动）；一键切换下次会话保护状态，执行前弹出确认框并展示将运行的 `uwfmgr` 命令。
- **待重启管理**：琥珀色横幅列出所有待生效改动，可“撤销待生效”逐项恢复为当前会话设置，或“立即重启”（`shutdown /r /t 10`，带 10 秒倒计时与取消）。
- **负载监控**：CPU / 内存每 5 秒刷新（仅面板可见时采样）；48 段刻度。
- **设置 · 控制中心**：
  - 排除清单：添加 / 移除 C 盘文件夹或文件，快捷添加桌面 / 下载 / 文档；区分生效中与待生效，可单项撤销。
  - 高级设置：覆盖层类型 RAM ↔ Disk、覆盖层最大大小 / 警告阈值 / 严重阈值、服务模式（Servicing）开关、重置所有 UWF 设置。
  - 开机自启：创建 / 删除计划任务 `UWF Console Autostart`。
  - 运行日志：查看 / 刷新 / 打开 `%LOCALAPPDATA%\UwfConsole\console.log`。
- **托盘**：左键单击弹出 / 收起面板；右键菜单（打开控制台 / 刷新状态 / 开启或关闭开机自启 / 退出）；默认自动设为常显，用户手动关闭后不再强制改回；再次启动不会开第二份，只通知已有实例弹出面板。

## 安装包与卸载

安装包由 `UwfConsoleSetup` 项目生成（自带运行时，约 99 MB，内含控制台 exe 与使用说明）：

1. **安装位置**：默认 `C:\Program Files\UwfConsole`，可改。只允许新目录、空目录或本程序上一次的安装目录；若检测到 UWF 当前已开启，会提示先关闭并重启再安装。
2. **组件与启动**：开机自启（默认开）、桌面 / 开始菜单快捷方式、装完立即启动控制台。
3. **减少写入（可选）**：默认勾选 6 项推荐优化，可逐项取消。
4. **完成**：显示 UWF 组件状态、开机自启实际结果与日志路径 `%ProgramData%\UwfConsole\setup.log`。

**自动启用 UWF 组件**：安装程序通过 DISM 检查并启用可选功能 `Client-UnifiedWriteFilter`（找不到时回退 `UnifiedWriteFilter`）；刚启用时需先重启一次 Windows。安装程序**不会自动开启写保护**，也不预先改动覆盖层 / 排除项配置；第一次在控制台点“开启保护”时，若覆盖层上限仍是出厂 1024 MB，会顺带设为 2048 / 1536 / 1900。

**卸载**：Windows 设置 → 应用 → 已安装的应用 → “UWF 系统保护控制台” → 卸载（会弹 UAC），或在管理员 PowerShell 中运行安装目录里的 `Uninstall.ps1`。卸载会停掉控制台、删除自启任务与快捷方式、按 `setup-state.json` 逐项还原“减少写入”改动、删除卸载注册表信息；**只删除程序自己写入的文件，目录为空时才移除目录**（同目录下用户自己的文件会保留）。UWF 的保护设置与已启用的 Windows 可选功能不会被改动。

### 减少写入项一览

| 项 | 做什么 | 生效 | 默认 |
| --- | --- | --- | --- |
| 遥测与诊断服务 | 停止并禁用 DiagTrack、dmwappushservice、DPS、WdiServiceHost、WdiSystemHost | 立即 | 勾选 |
| 错误报告与兼容性助手 | 停止并禁用 WerSvc、PcaSvc，崩溃不再生成报告与转储 | 立即 | 勾选 |
| Windows 搜索索引 | 停止并禁用 WSearch，不再为文件建索引（开始菜单应用搜索仍可用） | 立即 | 勾选 |
| 计划任务数据采集 | 禁用客户体验改善计划、兼容性数据收集、错误报告队列、磁盘诊断、WinSAT 等 7 个后台任务 | 立即 | 勾选 |
| 收紧事件日志上限 | Application / System 改 4 MB、Security 改 8 MB（原 20 MB），减少回卷写入；不关日志服务 | 重启后 | 勾选 |
| NTFS 最后访问时间 | `fsutil behavior set disablelastaccess 1`，读文件不再回写访问时间 | 立即 | 勾选 |
| SysMain 预读取 | 停止并禁用 SysMain，减少预读跟踪写入；常用程序首次启动可能略慢 | 立即 | 不勾 |
| 暂停自动更新 | 写策略 `NoAutoUpdate=1`，不再自动下载安装更新（仍可手动检查） | 重启后 | 不勾 |
| 关闭休眠 | `powercfg /h off`，删除 hiberfil.sys；快速启动一并失效 | 立即 | 不勾 |

刻意不碰：**Windows 事件日志服务本身**与 **Defender**。覆盖安装会合并上一次的还原记录，同一项保留最早的原始值。

## 安全语义与已知限制

- 所有 UWF 保护设置修改都通过系统自带的 `uwfmgr.exe` 执行；确认框展示命令，日志保留完整输出，失败时弹窗给出关键报错行。部分“减少写入”优化项还会调用 `sc.exe`、`powercfg`、`fsutil`、`schtasks` 等系统工具。
- 不提供自动重启：只有点击“立即重启”并二次确认才执行。
- 开启 UWF 保护后，C 盘改动重启后丢弃（包括本程序日志与设置项）；程序本体不受影响。**卸载/安装前请先关闭保护并重启**，否则改动会随覆盖层一起回滚。
- 设置页暂未提供“注册表排除”的编辑入口；可用 `uwfmgr registry` 命令编辑。
- 覆盖层类型切换要求当前会话未开启 UWF；切磁盘型要求系统盘可用空间大于覆盖层上限。
- 覆盖层“已用”读数来自 WMI，实测写入后可能延迟到下次开机才更新，仅作近似参考。

## 仓库结构

```text
UwfConsole/               主程序（托盘控制台）
  Program.cs              入口：单实例、隐藏入口（--selftest / --uitest / --uninstall / --install-autostart-task）
  MainForm.cs             窗口与交互、托盘、面板、设置页、操作编排
  MainForm.Paint.cs       全部自绘界面
  NativeMethods.cs        P/Invoke
  Services/               WMI 读状态、uwfmgr 命令拼装与执行、自启、托盘常显、硬件监控、自检、日志
  UI/                     主题色板与日志控件
  README.md               随安装包内嵌的使用说明
  screenshots/            界面截图与测试记录
UwfConsoleSetup/          安装向导 + 安装包
  Program.cs / SetupForm.cs / SetupTheme.cs   四页自绘向导与静默参数
  Tweaks.cs               “减少写入”优化项
  Installer.cs            安装 / 卸载、自动启用 UWF 组件、状态记录与还原
  screenshots/            安装向导截图与点击命中审计
VERSION.txt               版本号（单一来源）
build.ps1                 一键校验、编译、打包
编译指南.md               编译、自测入口与踩坑记录
.github/workflows/build.yml  GitHub Actions 自动构建与 Release
```

## 构建

需要 **.NET 10 SDK（x64）** 与 PowerShell 7。仓库根目录执行：

```powershell
pwsh -ExecutionPolicy Bypass -File .\build.ps1 -CheckOnly
pwsh -ExecutionPolicy Bypass -File .\build.ps1
```

默认产物：

- `dist\UwfConsoleSetup-v2.2.exe`：安装包（主程序 + 使用说明内嵌）
- `dist\UwfConsole-v2.2.exe`：单文件绿色版控制台

工具查找顺序：`-DotnetExe` 参数 → 环境变量 `DOTNET_EXE` → 仓库内 `_work\dotnet\dotnet.exe` → `PATH`。详细说明、手动编译命令、自测入口与踩坑记录见 [编译指南.md](编译指南.md)。

## 维护说明

本项目为个人业余项目，目前已暂停功能更新，按现状提供；仍欢迎提交 issue 和 PR，但不保证处理时效，也不承诺后续兼容性或安全修复。如需继续改进，欢迎自行 fork。

## 许可证

本项目以 MIT 许可发布，详见 [LICENSE](LICENSE)。第三方组件许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## 同作者的其他开源项目

- **简表** — 轻量、离线的 Windows CSV / Excel 表格查看与编辑器：[xzb2027/jianbiao](https://github.com/xzb2027/jianbiao)
- **简账** — 本地记账与财务看板（Android 记账 + Windows 只读看板）：[xzb2027/jiancai](https://github.com/xzb2027/jiancai)
- **简记** — 轻量、完全离线的 Windows Markdown 编辑器：[xzb2027/jianji](https://github.com/xzb2027/jianji)
- **简聊** — 轻量、本地的 Windows / Android AI 对话助手：[xzb2027/jianliao](https://github.com/xzb2027/jianliao)
- **简压** — Windows 本地压缩 / 解压工具（7-Zip 内核 + WPF 界面）：[xzb2027/jianya](https://github.com/xzb2027/jianya)
- **简示** — Windows 输入状态指示器（仅在可编辑输入框光标旁显示）：[xzb2027/jianshi](https://github.com/xzb2027/jianshi)
