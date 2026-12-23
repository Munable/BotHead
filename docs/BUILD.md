# 构建和复测 BotHead 0.9.7

使用 Windows x64、.NET 10 SDK 和 PowerShell 7。在源码根目录运行。构建脚本优先使用 `.tools\sdk\dotnet.exe`，找不到时使用 PATH 中的 `dotnet`。第一次还原 NuGet 依赖需要可访问的包源或已有缓存。

```powershell
$env:BOTHEAD_TEST_BLENDER = 'C:\Program Files\Blender Foundation\Blender 5.2\blender.exe'
.\build.ps1 -Test -Publish -OutDir dist\0.9.7 -TestDir artifacts\tests
.\tools\Package.ps1 -Output dist\0.9.7
```

将示例路径替换为可信的 Blender。FFmpeg 和 ffprobe 使用本地可发现的程序。没有相应程序的测试可能跳过，请检查输出。只构建时可以省去 `-Test` 和测试目录。常规构建关闭实验入口，生成自包含的 Windows 单文件程序，保留适配器和更新脚本。发行脚本依据白名单分别打包 Windows 程序与源代码，生成 SHA-256 清单并重新读取每个条目。它不签名或上传文件。

## 个人安装包

日常使用在主机「设置 → 保存个人安装包」导出已指定主机的副本。通用发行包不携带设备身份。开发或分发给一位新用户时，若需要安装顺序不限的个人副本，可在上一步测试构建后单独生成。路径必须位于发行目录外，父目录应已存在且仅限本人访问。

```powershell
$test = 'BotHead.Tests\bin\Release\net10.0-windows10.0.19041.0\BotHead.Tests.dll'
dotnet $test --private-kit .\dist\0.9.7\BotHead.exe 'C:\Private\BotHead-0.9.7-个人安装包.zip'
```

每次执行都会生成新的随机安装凭据。同一组全新电脑使用**同一份** ZIP。保管好 ZIP 和其中的 `BotHead.personal`，不要提交到仓库、上传、放入公共下载或作为渲染输入。安装包只含当前版本的安装程序、个人身份文件、许可和简要说明。旧版升级使用[原位更新](START.md#已有安装)。

## 常规回归

`build.ps1 -Test` 顺序运行 14 组。需要复测单组时用上面的 `$test`，如 `dotnet $test --station-discovery .\artifacts\discovery`。使用新的输出目录，保留用例之间的隔离。

| 用例 | 覆盖内容 |
| --- | --- |
| `--software`、`--resources`、`--connections` | 软件基础能力、资源规则、原生入口、工作流授权与变更 |
| `--studio`、`--studio-ui` | 旧数据和旧组件回归。正式应用只启动资源界面 |
| `--station`、`--station-recovery` | 程序、传输、取回、取消、断线、输入变化、重启和缓存 |
| `--station-discovery` | 私有安装包、错误身份、多主机、已停用设备、禁止远程控制、占用和服务状态 |
| `--station-routing`、`--station-processes` | 多设备、并发、主机保护、受控子进程故障 |
| `--station-mcp` | 独立 stdio 进程、命名管道、真实回环通信和空闲开销，生成 `mcp.json` |
| `--station-ui`、`--station-journey` | 新装、主机和资源界面、暂停、长路径、提交、断线恢复及结果 |
| `--station-render` | Blender 工厂场景渲染 32 帧，检查窗口的中间帧数和实际输出 |

`--connections`、`--studio-ui` 和所有 `--station` 开头的用例需要输出目录。WPF 用例需要可用的桌面。原始测试目录可能含机器名、绝对路径、临时身份、输入、输出和日志。对外只使用核对过的脱敏样例。

## 可选的双机界面验收

两台可信电脑上使用相同的测试编译产物和单独生成的临时个人身份。在每台机的测试程序集目录放置同一个 `BotHead.personal`。工作目录为该程序集目录下新的子目录，例如 `round1`。先在主机准备 `round1\demo\shot.blend`，使用已打包、可信的小场景。资源机需可自动识别 Blender 和可用的 RTX。双方使用同一个未占用的测试端口，避开正式端口 47835。

```powershell
# 在测试程序集目录内，两机分别运行各自的一行。替换对方的实际计算机名。
dotnet .\BotHead.Tests.dll --join-ui resource .\round1 48971 MAIN-PC
dotnet .\BotHead.Tests.dll --join-ui host .\round1 48971 RENDER-PC
```

主机改用 `outbound` 可测仅出站模式。两边都要换新的目录和测试端口。自动化触发 WPF 安装和运行按钮，用临时目录测试安装、凭据和快捷方式，隔离原生客户端注册。检查两边最后的 `PASS UI complete`、主机记录、资源机记录和三帧文件摘要。此项不替换正式安装，不配置防火墙。

## 可选的客户端、Token 和升级验证

以下命令在源码根目录执行。Codex 用例需要可用的 `codex.exe`。Node 工具中只有两项测量脚本需要可解析的 `js-tiktoken`，产品运行不依赖 Node。使用可信测试输入。

```powershell
dotnet $test --submission-approval
node tools\Test-Resources.cjs dist\0.9.7\BotHead.exe
node tools\Test-Workflow.cjs .\shot.blend
node tools\Measure-Codex.cjs dist\0.9.7\BotHead.exe
node tools\Measure-Mcp.cjs artifacts\tests\station-mcp\mcp.json
pwsh -NoProfile -File tools\Test-Update.ps1 -OldZip dist\0.9.6\BotHead-0.9.6-win-x64.zip -NewZip dist\0.9.7\BotHead-0.9.7-win-x64.zip
```

- 审批测试使用临时 `CODEX_HOME`，检查仅允许程序提交、恢复默认、并发修改和不受管理的配置。工作流脚本在 8 个临时 Codex App Server 线程中连接测试主机。模型由本机脚本模拟，服务读数使用测试数据。指定场景时用 Blender CPU 渲染 24 帧，省略时只验证文件校验。对照组收到审批请求后停止。
- `Measure-Codex` 通过回环服务截取实际 CLI 请求中的 BotHead 工具定义。`Measure-Mcp` 支持传入多个不同版本的记录，请保持操作集合一致。它默认统一路径、编号和时间等变量，传 `--raw` 查看原始读数。见[测量口径](MCP.md#token-实测)。
- 升级测试展开到临时目录，在 Windows PowerShell 5.1 下运行新版更新器，验证运行中进程保护、异常路径、摘要、回滚、升级和拒绝降级。仅用可信的本地 ZIP。测试机已有热修版时，也只在其**副本**中测试新版更新器。

## 故障回归

使用隔离目录运行 `--station-recovery`，复查断线、丢确认、重启、损坏记录和恢复副本。用 `--station-mcp` 检查按原请求编号找回、过期回执以及无人轮询时的状态。用 `--station-discovery` 交叉核对 UI、MCP、服务查找和额度预留。不要对实际的用户目录注入故障。

## 代码入口

| 位置 | 责任 |
| --- | --- |
| `Program.cs`、`DesktopApp.cs`、`DesktopInstall.cs`、`PersonalInstall.cs` | 应用、托盘、安装、个人身份和导出 |
| `DeviceDiscovery.cs`、`Link.cs`、`StationConnect.cs` | 局域网识别、连接和主机选择 |
| `ResourceSnapshot.cs`、`StationPage.cs`、`StationWorkerPage.cs` | 共用状态、主机首页和资源电脑 |
| `Station*.cs` | 固定程序、文件、占用、队列、回执、权限和结果 |
| `CompactMcp.cs`、`Bridge.cs`、`ToolArguments.cs` | MCP、命名管道和参数校验 |
| `Resource*.cs`、`Connection*.cs`、`QuotaSources.cs` | 服务接入、核对、额度和授权 |
| `SubmissionApproval.cs`、`StudioClientsView.cs` | 客户端程序提交选项和连接界面 |

[验证记录](VERIFY.md) · [权限和数据范围](../SECURITY.md)
