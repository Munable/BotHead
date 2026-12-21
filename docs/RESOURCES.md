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
| Flow 图像与视频 | 官方页面和可选的[社区连接器](https://github.com/hitjcl/google-flow-mcp) | 经本人连接后可将指定文字填成草稿。提交、额度和扣费要在官方页面确认 |
| [Flow Music](https://support.google.com/flow/answer/17083870?hl=en)、[Cloud 权益](https://developers.google.com/program/my-benefits) | 官方网页 | 手动核对和登记。不开通计费、不调用生成 API |
| 其他资源 | 在应用中添加，或要求原生助手提出登记建议 | 用户确认后保存。不会凭一个名字自动得到访问权或执行能力 |

## Google AI Ultra 的第一次连接

先确认正在使用哪个 Google 账号。不会读取日常浏览器的 Cookie，也没有一个能打通全部服务的“Ultra 登录”。方案展示的月配额仅供参考，当前余额和收费规则以当前账号的官方页面为准。

1. 在 **资源与额度** 打开 Colab 接入页。按需安装独立 CLI，点 **用 Colab 登录并读余额**。在官方终端和浏览器内完成授权。不要向聊天发送授权码。Windows 兼容性取决于上游版本，遇到问题可以先在官网核对。
2. 需要只读的等级或 Drive 存储查询时，按[桌面授权说明](https://developers.google.com/identity/protocols/oauth2/native-app)在自己的 Cloud 项目启用对应 API，下载桌面 OAuth 客户端 JSON，在应用里为该项单独授权。请确认系统浏览器显示的项目、账号和范围无误。Colab 使用 `colaboratory.readonly`，Drive 使用 `drive.file`。后者本身允许管理用户给此应用的文件，当前程序仅请求存储统计。
3. 成功读到数据后可以选择每 8 分钟更新。须保持 BotHead 或资源 MCP 进程运行。失败、权限不足、过期和旧版客户端都不会换算成可用余额。
4. Flow 需要可用的 npm、受支持的 Chrome 环境和一个自己的 Flow 项目。可选组件使用单独的浏览器环境。本人完成登录，确认当前项目，先检查拟分享文字。仅在明确要求发送时使用草稿入口。文字可能离开本机。不要把项目密钥、未授权素材或私人信息填进去。
5. 每个服务分别断开。应用内移除 OAuth 授权不会删除你另外保存的原始 JSON。可在 [Google 账号连接](https://myaccount.google.com/connections) 撤销第三方授权。CLI 和独立浏览器的登录需要分别退出。

## 原生工具

`bothead-resources` 使用本机标准输入输出。只在长任务或确有需要时调用，不要求助手反复转发全文。

- `resource_find` 按用途查询已开放资源。默认不含在线服务。优先级数值越小越靠前。建议不等于实际占用。
- `resource_use` 用 `reserve` 和 `release` 表示限时占用，用 `refresh` 查询支持的来源。`draft` 仅用于已连接 Flow 的草稿。预约无法阻止其他程序直接使用设备。
- `studio_read` 查看当前工作区、近期版本或检索项目笔记。`studio_update` 预览、收发文件、登记在编、解锁和记笔记。写入前核对工作区标识。
- `studio_media` 只允许 `info`、`poster` 和 `result`。不接受任意命令、模型名或网络地址。
- `resource_propose` 提交需要本人确认的资源或余额建议。`resource_prepare` 和 `resource_receipt` 保留给主动要求登记的手工事项，日常使用无需创建回执。

独立的 `bothead` 入口提供设备状态、委派、进度、结果、追问、撤回和历史。要在两端分别配对、连接和开启相应权限。不要因看见一种可用资源就强制使用它。
