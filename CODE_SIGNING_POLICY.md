# Code signing policy

**Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).**

项目：UWF 系统保护控制台（UwfConsole）（UwfConsole）  
仓库：https://github.com/xzb2027/uwfconsole  
许可证：[MIT](LICENSE)

## Team roles and members

- **Authors / committers**：xzb2027（仓库所有者，https://github.com/xzb2027）
- **Reviewers**：xzb2027（负责审核非提交者发起的 Pull Request）
- **Approvers**：xzb2027（负责审批UWF 系统保护控制台（UwfConsole）的发布签名请求）

本项目为个人维护的开源项目；所有项目成员在 GitHub 和 SignPath 均启用双因素认证（2FA/MFA）。

## Signed artifacts

仅签署由本仓库源码和构建脚本通过 GitHub Actions 构建的 Windows 产物：

- 程序本体：`UwfConsole-v<版本号>.exe`（便携版内以及安装包内的可执行文件）
- 安装包：`UwfConsoleSetup-v<版本号>.exe`（自带安装器）

构建入口为 `.github/workflows/build.yml`，签名时由 SignPath 校验构建来源。第三方系统库/开源组件按上游原样包含，不使用本项目证书重新签名。

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

UWF 系统保护控制台（UwfConsole）的数据和配置只保存在本机；程序不包含遥测、统计或广告组件。
