# BotHead 0.9.7 · Test results / 验证记录

**Windows x64 · Public preview · 2026-12-23**

## What we verified

| Test | Result |
| --- | --- |
| Two physical PCs | An RTX 4070 host submitted a Blender job through the six-tool MCP server. Cycles ran on an RTX 4060 using OptiX. The host received six 360 × 640 PNGs. All six SHA-256 hashes matched the files on the rendering PC. |
| Live service checks | The host verified the existing Flow plan and credits, Colab balance and instance count, and Google Drive account. No images were generated in Flow, no cloud runtime was started and no Drive files were opened. |
| Local tests | 1,420 checks across 14 suites. A separate eight-chat simulation used scripted model replies and sample cloud data. Blender performed the actual CPU render. |

The two-PC test used one GPU for one job. It does not measure distributed rendering speed or guarantee access to future cloud sessions. The public Windows ZIP was downloaded after publication and its executable matched both installations.

[English setup guide](EN.md) · [Release and checksums](https://github.com/Munable/BotHead/releases/tag/v0.9.7)

## 0.9.7 正式安装后的双机验收

两台 Windows 电脑都升级到 0.9.7 后，RTX 4070 作为唯一主机，保留主机保护。RTX 4060 作为资源电脑，远程控制软件保持运行。

- 通过主机的新版 MCP 提交一次工作。资源电脑用 Blender Cycles OptiX 渲染，NVIDIA 采样确认该 Blender 进程在使用显卡。
- 主机取回 6 张 360 × 640 PNG，合计 1,830,324 字节。逐一比对两端的文件名、大小和 SHA-256，全部匹配。另一条 MCP 连接凭原请求编号查到了同一笔结果。
- 通过原生入口核对 Flow Ultra 套餐和点数、Colab 余额和实例数，以及 Google 云盘账号。三项均允许按原工作流使用。只读核对没有生成内容、启动云实例或打开云盘文件。
- 升级前的 MCP 客户端进程保持运行。另用旧版客户端验证了切换后的历史记录读取。公开发布后重新下载两份压缩包和校验文件，公开版程序与两台电脑上的程序摘要一致。

以下是独立测试环境中的回归记录。文末另列 0.9.6 的早期物理双机测试。

## 对话中断以后还能找到原工作吗

用真实 Codex App Server、独立配置和 8 个临时对话跑一遍短片流程。工作流写在测试项目里，用户输入只有「帮我做一个短片」。模型按脚本调用工具，测试实际经过 MCP 和主机程序。Flow、Colab、Google Drive 和一个其他入口均使用模拟数据。

| 情况 | 结果 |
| --- | --- |
| 只查资源 | 一次 `task_targets`，没有新工作 |
| 查找参考图、换对话复用、暂停授权 | 每个场景分别用两次只读调用，检查已保存入口和本次使用条件 |
| 客户端默认程序审批 | 收到 `task_submit` 审批请求，对照在此停止 |
| 仅允许程序直接提交 | 两次只读核对和一次 `task_submit`，没有程序提交审批。资源进程使用 Blender CPU 渲染 24 帧 |
| 另开对话查结果 | 分别按任务号和仅凭原请求编号复测，每轮一次 `task_status` 找到同一任务的 24 个输出，执行端仍只有一笔记录 |
| 独立写入 | `bothead_action` 仍要求审批，未执行变更 |

另有 9 项配置检查覆盖允许直提、恢复默认、并发修改和保留禁用或外部管理的配置。以上没有验证真实网站的登录、付费、余额或弹窗，也无法据此判断模型会自主选择哪种策略。

## 状态可信度和故障注入

| 注入情况 | 核对的行为 |
| --- | --- |
| 同一请求经 5 个客户端并发到达 | 复用同一工作，换编号会视为另一笔。不存在的请求只读查询不会创建工作 |
| 设备在线，工作回执不再更新 | 单独查设备、资源或工作无法刷新执行证据。过期后显示核对中 |
| 上传、启动回执、下载和最后确认分别断开 | 回到原设备继续传输或核对。丢启动回执后只执行一次，丢最后确认只补确认 |
| 重启主机或资源进程 | 原工作仍可查。未确认的执行保留待核对，不自动改派。已核验的结果不会因确认投递失败消失 |
| 单份工作记录无法读取 | 仍能查资源与其他已完成记录。保留原件，阻止新工作和清缓存。还原原件、重启后恢复 |
| 写入结束状态失败，原执行程序已退出 | 缺少执行器时不能重复确认旧的「执行中」 |
| GPU 忙、CPU 可用 | 设备整体部分可用，单查 GPU 操作可见等待，CPU 操作仍可用 |
| 余额耗尽、切换账号、读数延迟到达和实例数过期 | 清单和按用途查找采用同一读数，耗尽时不能预留。旧账号余额不再显示，过期的实例数和费率同时移除 |

测试覆盖常见中断，依赖本地数据仍在。没有模拟主机磁盘永久丢失、恢复第三方服务操作或多主机自动切换。[恢复边界和操作步骤](RECOVERY.md)

## 打包和回归

14 组共 1,420 项检查通过。截图来自独立的 WPF 窗口，使用演示身份和示例硬件读数。

| 范围 | 通过项 |
| --- | ---: |
| 软件基础、资源、连接 | 875、43、83 |
| 旧组件和兼容界面 | 58、72 |
| 程序工作、恢复、局域网发现、选机、独立进程 | 32、30、50、33、8 |
| MCP、资源界面、完整使用流程、真实 CPU 渲染 | 22、63、45、6 |

- 兼容测试用 0.9.4 的进程间协议读取历史、查询工作和重试同一请求。只取回原工作，未重复启动。旧委派、未声明操作、非法参数和不支持的版本均被拒绝。
- 另一次回环资源端测试使用真实 Blender CPU 渲染 32 帧。窗口显示过第 4、17、31 帧，主机核对全部输出。第二项同类操作在队列等待。
- 出包后的程序在标准、完整兼容和资源兼容入口分别列出 6、9、4 个工具，拒绝 41、14、1 个无效请求。畸形 JSON、无效编号和错误参数不会触发执行，后续合法消息仍正常响应。
- 在没有模型请求的 6.1 秒内，主机自行核对了 5 次原工作的状态，未启动 AI。Codex CLI 的工具定义和上一版本均为 769 个 Token。见[测量口径](MCP.md#token-实测)。
- 发行复核包括 Windows 包与源码包的 SHA-256、文件白名单、文档链接和独立源码重建。更新测试只使用旧版副本，涵盖 0.9.6、0.9.4 标准版和 0.9.4+gpu.1。详见[复测命令](BUILD.md)。

![回环资源实际运行 Blender CPU 时的帧进度，设备名和硬件数据为示例](images/frames.png)

## 之前的物理双机测试 · 0.9.6

使用 RTX 4070 作为唯一主机，RTX 4060 作为资源。两次分别从空白测试目录、同一组私有安装身份开始，使用独立端口。两边日常使用的 BotHead 和 GameViewer 保持运行。

1. 通过 WPF 测试窗口点击「安装并打开」，只有 4070 点击「设为主机」。4060 安装后没有再点击，自动发现主机并识别便携版 Blender 5.2.1 和 OptiX。
2. 在 4070 的「我的资源」点目标电脑旁的「运行」，选择 Blender，输入可信的打包场景路径和结束帧 3，点「开始运行」。全程没有邀请、验证码、预设角色或目录绑定。单文件运行后项目目录清单仍为空。
3. 4060 用 GPU 渲染，4070 自动取回 PNG。核对两端每个文件的名字、字节数和 SHA-256，两轮共 6 个文件均一致。

| 4070 启动方式 | 4060 设备 | 取回结果 | 总字节 | 登记到完成 |
| --- | --- | --- | ---: | ---: |
| 默认 | OptiX | 3 帧，360 × 640 | 914,050 | 6.830 秒 |
| 仅出站 | OptiX | 3 帧，360 × 640 | 914,193 | 5.527 秒 |

第一轮主机界面当时读到 4070 的 GPU 占用为 99%，4060 为 0%。这次渲染实际在 4060 上执行。第二轮确认主机没有 TCP 监听，发现与连接仍然成功，资源端正常接收连接。耗时包含本次工作传输、执行、取回和校验，不含安装和发现。这是一个小场景的实测，无法代表所有场景的渲染速度。

**测试范围**　这组早期测试使用 0.9.6 的应用代码、真实 WPF 控件、局域网通信、程序执行和文件传输。安装测试将文件、Windows 用户保护的凭据和快捷方式写入隔离目录，使用测试程序集作为安装源。窗口放在屏幕外，客户端注册检查使用替身。未覆盖生产目录、真实开始菜单、登录重启、系统网络弹窗或在线账号。正式安装与在用线程保持原状。

[构建与复测](BUILD.md) · [安装与更新](START.md) · [权限与数据范围](../SECURITY.md)
