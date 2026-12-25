# 发布检查

当前版本为预发布版。稳定版发布前需完成 docs/AUDIT.md 中的跨机和权限验证。

1. 运行 `./build.ps1 -Test` 和 `./package.ps1`。版本号位于 src/Main.cs 和 package.ps1。
2. 检查 dist 中的源码包、Windows 便携包和 SHA256SUMS.txt。便携包也附带构建所需的对应源码。源码包解压后即可用作 GitHub 仓库。
3. 检查源码中的路径、许可证、配置样例和截图。只上传源码包解压的内容，排除 build、dist、本机配置、日志和调试转储。
4. 在 GitHub 仓库根目录保留 .github/workflows/windows.yml。创建版本标签，在 Releases 附上两个 ZIP 和校验文件。工作流只构建和测试，不会自动创建公开发布。
5. 更改收集范围、进程关闭规则、提权操作或依赖时，请更新说明、第三方声明及隔离测试。
在没有个人配置的 Windows 桌面测试账户中可运行 ./tests/tray.ps1，验证重复启动唤回及关闭到托盘。该测试仅结束它自己启动的测试实例。
