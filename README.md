# BotHead · 机器脑壳

**一个人，一整个 AI 工作室。**

在 Codex 或 Antigravity 里说清目标。让另一台 Windows 电脑接一个独立任务，让 NAS 记住双方的进展。需要盯一眼时，打开置顶小屏。

[下载 Windows x64 预览版](https://github.com/Munable/BotHead/releases/latest) · [22 秒演示视频](https://github.com/Munable/BotHead/releases/download/v0.8.0/BotHead-0.8-preview.mp4) · [首次使用](docs/START.md) · [接入资源](docs/RESOURCES.md) · [English](docs/EN.md) · [MIT](LICENSE)

在发布页选择文件名以 **win-x64.zip** 结尾的包。使用 NAS 的用户建议两台电脑一起更新到 0.8.2，然后在原生客户端刷新工具。本版修复了部分 SMB 共享上反复读到旧状态的问题。

![BotHead 工作室的双机状态，使用示例数据](docs/images/overview.png)

截图和视频使用 Windows 客户端渲染的示例数据。我们在两台 Windows 真机和一台 NAS 上验证了文件往返、冲突保留和远端 FFmpeg 封面回传。[查看实测范围](docs/VERIFY.md)。

## 可以直接这样问

> 先看两台电脑的占用。第一台继续做方向 A，不要碰它的输出。在本机尝试方向 B，只共享参考素材和失败经验。

> 让剪辑机取一张共享视频的封面，把图带回本机。不需要开另一个模型对话。

> 把刚才失败的原因记到项目里。下一次开始前，查一下有没有踩过同一个坑。

- **原生对话。** 主线程负责分工。工具按需返回状态、文件或简短结论。不会自动群聊，也不会转发整个聊天记录。
- **个人资源。** 选择 AI 可以看到的硬件、软件和订阅，设置优先级、手动占用或限时预约。默认关闭。
- **融合工作区。** 每台电脑各用本地副本。共享位置保存 Git 历史、在编文件和项目笔记。可手动同步单个文件，也可开启自动同步。同一个文件冲突时保留两份。
- **媒体处理。** 在受信任的共享工作区用另一台机器的 FFmpeg 检查媒体或生成一张封面。这个路径无需 LLM。
- **小屏与接管。** 两端另行配对并授权后，可以看真实画面、接管或交还。远程 AI 派活使用对方自己的客户端和账号，可能消耗其模型额度。

## 先让一个项目跑起来

1. 两台 Windows 电脑分别解压整个发行包，打开 **BotHead.exe**。在「原生对话」连接常用客户端，刷新工具或新开对话。
2. 在「资源与额度」只打开愿意提供的项目。只用本机时，到这里就能试着查一下资源。
3. 在「融合工作区」分别选独立的本地副本和同一个私有 NAS 或 Windows 共享子目录。两台电脑同名的盘符可能指向不同位置。先用样例文件预览。
4. 需要委派给另一台电脑的原生 AI 或看屏幕时，另进「小屏与接管」完成配对、项目关联和授权。只用 NAS 协作时可以跳过。

BotHead 自身无需注册、云中转或单独部署服务。局域网功能依赖可信网络和共享权限。启用在线服务时，原生客户端、Google 和可选组件各自处理授权和数据。请务必阅读[安全边界](SECURITY.md)。

<details>
<summary>查看资源、工作区和对话接入界面</summary>

![资源权限与查询方式，余额为演示数据](docs/images/resources.png)
![版本同步与项目笔记，数据为示例](docs/images/workspace.png)
![连接现有原生应用，状态为示例](docs/images/native.png)

</details>

## 本次发布的范围

Windows x64 预览版，中文界面，未签名。没有 macOS 客户端。一个配置同时绑定一个工作区。项目同步按整个变更文件传输，默认上限为每个文件 512 MiB、每个项目 12,000 个文件。请把大缓存、渲染帧和私钥留在工作区外。共享盘里的历史不是加密备份。

本版接入 Google 官方授权库、Colab CLI、Antigravity CLI、社区 Flow Browser MCP、LibGit2Sharp 和 FFmpeg。不同服务的额度不通用。Flow Music 和 Cloud 目前在官网人工核对。详见[连接方式与限制](docs/RESOURCES.md)。

[从源码构建与复测](docs/BUILD.md) · [验证范围](docs/VERIFY.md) · [开源组件](THIRD_PARTY.md) · [反馈问题](https://github.com/Munable/BotHead/issues)

*One person. A whole AI studio. Keep your native AI client and put your other PCs to work.*
