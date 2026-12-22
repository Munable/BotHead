# 资源怎么接入

**发现 → 选择开放 → 按需要使用**。主界面能看到的资源，并不都会发给助手。列表里的开关决定推荐范围。开通会员、查到余额和允许发起付费任务，是三件不同的事。

| 资源 | 如何获得数据 | 在本版能做的事 |
|---|---|---|
| 本机 GPU、内存、磁盘 | Windows 本地采样与可用的硬件工具 | 报告能读取的占用和剩余空间。驱动信息缺失时会出现未知。可手动标忙或预约 |
| 同一工作区的电脑 | 另一台在共享目录里更新状态 | 显示在线者和对方愿意公开的硬件、媒体能力。没有心跳时不推断它闲着 |
| FFmpeg | 检测现有程序，或从 **工作区设置** 安装 | 对已经同步的受支持媒体读取信息、取一张封面，无需远端模型 |
| Colab | [Google Colab CLI](https://github.com/googlecolab/google-colab-cli) 登录后执行 `colab usage` | 查询返回的计算单元、消耗速率和运行时数量。不会申请 GPU 或运行笔记本 |
| Colab 订阅 | 自有桌面 OAuth 客户端及 [Colab API](https://developers.google.com/colab/api/reference/rest/v1beta/TopLevel/getSubscription) | 单独查询订阅等级。不能用等级推算实时 CU |
| Google Drive | 自有桌面 OAuth 客户端及 [Drive about.get](https://developers.google.com/workspace/drive/api/reference/rest/v3/about/get) | 只读存储总量与用量，不会列文件或把它作为 NAS |
| Antigravity | 已登录的 [官方 CLI](https://antigravity.google/docs/cli/commands/usage/) | 独立查额要求 1.5.22 或以上。用 `usage --json` 读窗口与重置时间。旧版本可单独检查 MCP 接入 |
| [Flow 图像与视频](https://flow.google.com/)、[Flow Music](https://www.flowmusic.app/)、[Cloud 权益](https://developers.google.com/program/my-benefits) | 系统默认浏览器 | 可直接打开官网。项目、登录状态和用量以当前网页为准 |
| 其他资源 | 在应用中添加，或由原生助手提出登记建议 | 可以选填公开的 HTTPS 网址。新资源默认关闭，只有你能设置和修改网址 |

## Google AI Ultra 的第一次连接

先确认正在使用哪个 Google 账号。不会读取日常浏览器的 Cookie，也没有一个能打通全部服务的“Ultra 登录”。方案展示的月配额仅供参考，当前余额和收费规则以当前账号的官方页面为准。

1. 在 **资源与额度** 打开 Colab 接入页。按需安装独立 CLI，点 **用 Colab 登录并读余额**。在官方终端和浏览器内完成授权。不要向聊天发送授权码。Windows 兼容性取决于上游版本，遇到问题可以先在官网核对。
2. 需要只读的等级或 Drive 存储查询时，按[桌面授权说明](https://developers.google.com/identity/protocols/oauth2/native-app)在自己的 Cloud 项目启用对应 API，下载桌面 OAuth 客户端 JSON，在应用里为该项单独授权。请确认系统浏览器显示的项目、账号和范围无误。Colab 使用 `colaboratory.readonly`，Drive 使用 `drive.file`。后者本身允许管理用户给此应用的文件，当前程序仅请求存储统计。
3. 成功读到数据后可以选择每 8 分钟更新。须保持 BotHead 或资源 MCP 进程运行。失败、权限不足、过期和旧版客户端都不会换算成可用余额。
4. Flow、Flow Music 和 Cloud 点 **打开官网** 即可。沿用默认浏览器当前账号，登录是否有效由网站决定。BotHead 不绑定项目，不读取 Cookie，不会要求每天重连。
5. 关闭资源开关会停止向助手提供该项。已打开的网页和 CLI 登录仍然保留。移除 OAuth 授权不会删除原始 JSON，也可以到 [Google 账号连接](https://myaccount.google.com/connections) 撤销授权。

## 在原生对话里用网页

在 **资源与额度** 打开 Flow 的开关。回到原来的对话，试着说

> 用我正在用的浏览器查看 Flow 剩余积分。已有标签页就用它，只查看，不生成。

如果当前客户端有浏览器插件或 Computer Use，可以直接在网页上查看。缺少这类工具时，BotHead 仍能请求打开网页，无法替你确认网页内容。遇到登录、账号选择或授权，请本人操作。上传素材、提交提示或消费额度需要相应许可。

常用的其他网站可以在 **添加资源** 里填名称、用途和公开网址。不要填登录链接、私密项目路径或含参数的地址。点击名称可以修改。改网址会清空旧余额并关闭这一项，确认后再自主开启。手填余额超过一天就停止作为当前读数，网页仍然可以打开。记录为零的资源不会被推荐，核对后可更新或清空。

## 原生工具

`bothead-resources` 使用本机标准输入输出。只在长任务或确有需要时调用，不要求助手反复转发全文。

- `resource_find` 按用途查询已开放资源。在线服务需 `allowOnline=true`，点名可用 `label`，如 `kind=video` 和 `label=Flow`。查询不会打开网页。优先级数字越小越靠前。
- `resource_use` 的 `open` 只接受当前有效的 `route`，调用系统默认浏览器。返回的 `requested` 仅说明发起了打开请求。`reserve` 和 `release` 表示限时占用，`refresh` 查询支持的来源。预约无法阻止其他程序直接使用设备。
- `studio_read` 查看当前工作区、近期版本或检索项目笔记。`studio_update` 预览、收发文件、登记在编、解锁和记笔记。写入前核对工作区标识。
- `studio_media` 只允许 `info`、`poster` 和 `result`。不接受任意命令、模型名或网络地址。
- `resource_propose` 提交需要本人确认的资源或余额建议。`resource_prepare` 和 `resource_receipt` 保留给主动要求登记的手工事项，日常使用无需创建回执。

独立的 `bothead` 入口提供设备状态、委派、进度、结果、追问、撤回和历史。要在两端分别配对、连接和开启相应权限。不要因看见一种可用资源就强制使用它。
