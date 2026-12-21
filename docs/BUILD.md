# 从源码构建

需要 Windows x64、.NET 10 SDK（含 Windows Desktop）、PowerShell 7 及首次还原 NuGet 包的网络连接。建议使用短路径的独立源码目录。构建本身不需要管理员权限、Google 账号、NAS 或第二台电脑。发布包自带 .NET 运行时。

```powershell
./build.ps1 -Publish -OutDir dist
./tools/Package.ps1 -Output dist
```

第一步生成 `dist/BotHead.exe`、校验值、启动入口和可选组件安装清单。第二步用白名单生成 Windows 包及源码包，并从 ZIP 逐项回读核对 SHA-256。发布不包含本机配置、云账号、配对密钥、测试结果或外部工具。用 `Get-FileHash -Algorithm SHA256` 比较下载文件。不同 SDK 或构建路径下的二进制哈希可能不同。

## 从 Git 仓库打包

主分支的构建脚本已统一处理 Git 工作目录和源码 ZIP。直接使用上面的命令即可。打包版本采用三段数字。[.NET SDK 会在 Git 工作目录中自动带上提交号](https://learn.microsoft.com/dotnet/core/compatibility/sdk/8.0/source-link)。如果你检出的是原始 `v0.8.2` 标签，请在当前 PowerShell 会话中先运行以下三行，再执行上面的构建和打包命令。通过发布页下载的源码 ZIP 解压到 Git 仓库之外时可以跳过这一步。

```powershell
$env:IncludeSourceRevisionInInformationalVersion = 'false'
$env:EnableSourceControlManagerQueries = 'false'
$env:EnableSourceLink = 'false'
```

在同一台机器、相同 SDK 和依赖下，从该标签构建的程序、Windows ZIP 和源码 ZIP 已分别与发布附件核对。后续主分支的文档或脚本变更会改变压缩包校验值。

## 运行测试

在项目根目录下执行。建议使用隔离的 Windows 测试用户。界面测试需要交互桌面，基础回归会使用回环网络、临时目录和模拟输入设备。

```powershell
dotnet run --project BotHead.Tests -c Release -- --software
dotnet run --project BotHead.Tests -c Release -- --resources
dotnet run --project BotHead.Tests -c Release -- --studio
dotnet run --project BotHead.Tests -c Release -- --studio-ui artifacts/screens
node tools/Test-Resources.cjs dist/BotHead.exe
```

最后一项使用 Node 自带模块对发布程序做 stdio 握手。它读取当前用户的已配置状态，若启用了后台同步，启动进程时可能继续执行该用户的正常同步。没有必要给测试账号开放付费资源。工作室测试在已安装可选组件时会追加 Flow 连接器健康检查和 FFmpeg 用例，检查总数随环境变化。

## 程序入口

| 启动参数 | 用途 |
|---|---|
| 无参数、`--resources` | 工作室界面 |
| `--resource-mcp` | 资源、笔记、文件、媒体等本地 MCP 工具 |
| `--lan` | 局域网设备、配对、小屏、授权和接管 |
| `--tray` | 在托盘运行局域网客户端 |
| `--outbound --tray` | 仅主动连接之前配对的设备 |
| `--mcp` | 与本机局域网客户端通信的派活工具 |

标准构建不包含实验室调试入口。不要把测试用的特殊构建当作发行版。发布脚本在普通构建时禁用 LabBuild。编译时也不需要把第三方登录信息写入代码。

## 项目结构

- `BotHead/ResourceMcp.cs`、`ResourceAccess.cs` 和 `Bridge.cs` 定义两组独立工具。
- `StudioFolder.cs` 校验项目边界，`StudioSync.cs` 管理文件版本与冲突，`StudioWorker.cs` 在同一用户的进程间选择一个后台工作者，`StudioBoard.cs` 管理伙伴状态和笔记。
- `ResourcePolicy.cs`、`ResourceSlots.cs` 管理偏好、占用与预约。`QuotaSources.cs`、`FlowProvider.cs` 和 `StudioMedia.cs` 分别接到现有工具。
- `StudioPage.cs`、`StudioInventory.cs`、`StudioWorkspaceView.cs`、`StudioClientsView.cs` 处理四个主页面。`Dashboard.cs` 和 `Viewer.cs` 处理局域网与观看。
- `adapters/` 含可选安装脚本与版本清单。下载地址内容变更导致哈希不匹配时，先核对上游和许可证再更新锁文件。不要跳过校验。

欢迎用最小的无隐私样例说明问题。请一并说明系统、客户端和 BotHead 版本、期望行为及实际结果。见[安全说明](../SECURITY.md)。
