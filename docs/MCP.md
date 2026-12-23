# 主机给 AI 的六个工具

在主机的原生客户端注册一个 `bothead` 服务。命令指向本机安装的 `BotHead.exe`，参数为 `--mcp`。桌面程序和 MCP 在同一 Windows 用户下使用相同版本。资源电脑保持托盘运行即可。

没有模型心跳、后台模型调用、自动创建的 AI 对话或定期进度汇报。设备通信、执行回执和文件校验由程序处理。模型按需查询，可以在另一条主机对话里继续。

| 想做的事 | 工具 | 需要知道的事 |
| --- | --- | --- |
| 看可用资源 | `task_targets` | 只读。传 `operation` 可缩小到支持该操作的可见设备 |
| 开始一项已授权工作 | `task_submit` | 写入。已知项目、操作和文件时可以直接提交 |
| 找回一笔工作或列出最近几笔 | `task_status` | 只读。任务号 `id` 和原请求编号 `requestId` 任选一个 |
| 请求停止 | `task_cancel` | 写入。只在用户要求时传 `id` 和 `execute=true`，以回执为准 |
| 查询服务或查参数 | `bothead_read` | 省略 `args` 查看指定工具的参数。实际查询用 `resource_find` 或 `resource_check` |
| 改变服务授权或用量记录 | `bothead_action` | 明确要求时使用 `resource_connect` 或 `resource_use`。`execute=true` 只放外层 |

## 一次渲染

传 `{}` 给 `task_targets` 可同时看 `host`、`targets`、`services`、`projects` 以及可用时的 `inbox`。本机负载用于参考。`protectHost` 表示主机保护。只需查 Blender 时使用下面的参数。

```json
{"operation":"blender.render","detail":true}
```

看目标的 `tools`、`state`、`occupied` 和 `waiting`。整体 `partial` 时可能正忙着渲染，但仍能处理 CPU 操作。筛选后状态只描述所选操作。详细查询中的 `confirmedAt` 表示主机上一次确认该设备状态的时间。缺少证据时不要推断空闲。操作筛选会省略云端服务，也可能省略暂时没有可信能力清单的设备。诊断断线时看完整清单。详见[状态字段](RESOURCES.md)。

将可信的场景放在已登记项目下。没有项目且清单给出 `inbox` 时，可用原生文件工具将本次输入放到 `inbox.folder` 下，使用其 `project`。以下假设键为 `lab`，调用 `task_submit`。

```json
{"requestId":"shot01-trial-001","title":"第一镜试渲","project":"lab","operation":"blender.render","file":"scene/shot.blend","first":1,"last":3,"execute":true}
```

- `requestId` 由调用方为每笔工作生成，使用 8 至 96 个英文字母、数字或 `._-`。同一笔工作保留原编号和参数，不把示例编号复用于不同工作。
- `file` 和可选的 `assets` 使用项目内相对路径。最多 512 个文件、总计 32 GiB，Blender 一次最多 1000 帧。主机界面的一次性选文件不会把整个目录登记为项目。
- `machine` 省略或 `auto` 只使用远端。指定设备时传清单里的 ID。`local` 需用户明确允许、本机已开放该程序且已关闭主机保护。无法执行时说明原因，不能用任意命令或付费云服务替代。

## 提交后对话中断

正常收到 `id` 时，按 `id` 查询。没拿到提交回执时，把**同一个 `requestId`** 传给 `task_status`。

```json
{"requestId":"shot01-trial-001","detail":true}
```

此查询不创建工作，不依赖原文件或执行端在线。找不到时报告未找到，不拿最近一笔充当答案。既无任务号也无请求编号时传 `{}` 列出最近三条，可用 `project` 和 `limit`（1 至 50）筛选历史。历史查询不传 `detail`。

- `queued`、`staging`、`sending` 分别表示排队、准备和传输。`starting`、`running` 需要本次连接上有效的工作回执。
- `checking` 仍需等原设备确认。`hold` 需根据 `note` 核对。`cancelling` 是停止请求，`cancelled` 仍需看说明，可能只停止了结果取回。
- `fetching` 正在传回。主机 `done` 才能按 `outputFolder` 和 `count` 交付，`detail=true` 可看最多 12 项文件摘要。`failed` 查看原因。出现 `warning` 时先处理记录问题，参见[恢复指南](RECOVERY.md)。

## 云端资源

只看清单不会访问服务。需要实际使用时，先用 `bothead_read` 取已保存的入口。

```json
{"tool":"resource_check","args":{"action":"list"}}
```

按 `saved` 里的 `how` 和 `next` 用原生工具核对当前入口。再以 `once` 传入对应的 `check` 和真实观察值。编号有效期 8 分钟，每批最多 8 项。只有该项 `canUse=true` 时，才按已授权用途复用现有额度。核对成功不代表已经生成图片或启动实例。按用途查线上服务时，`resource_find` 需要 `allowOnline=true`。

添加新服务先 `inspect` 核对，`add` 授权工作流，`remember` 仅记住用法。登录、付费、共享、发布和原生工具审批由对应客户端或服务管理。不能把密码、令牌或验证码传给 BotHead。详见[云端接入和示例](CONNECTIONS.md)。

Codex 的程序直提只覆盖 `task_submit`。其他写操作独立。`--mcp-full` 的 9 个工具和 `--resource-mcp` 的 4 个工具仅供兼容，新安装无需再注册。标准入口不提供远程桌面、委派 AI 或任意命令。

## 从 0.9.4 切换

0.9.7 主机能接收仍在运行的 0.9.4 MCP 进程发来的程序和资源请求。它只接受新版允许的操作，仍按当前主机、项目、权限和参数范围校验。旧客户端的历史查询取回程序记录，旧的委派列表为空。未开放的操作会被拒绝。

旧对话继续使用它启动时的工具定义。要看到云端总览、新的设备状态和按原请求编号查找，请用 0.9.7 的 MCP 打开新对话。切换托盘时如果一笔提交没有收到回执，先查原编号。常规更新器仍会在程序占用时停止，按[已有安装](START.md#已有安装)操作。

## Token 实测

2026 年 12 月 23 日，同一台 Windows 电脑，6 种测试操作，用 `o200k_base` 计数。前两行采用不同口径，不能相加。调用样例只计参数和返回，归一化路径、时间和编号。

| 测量项 | 0.9.6 | 0.9.7 |
| --- | ---: | ---: |
| Codex CLI 请求中的 BotHead 工具定义 | 769 | 769 |
| MCP 原始工具定义和说明合计 | 891 | 891 |
| 空闲时 BotHead 触发的模型请求次数 | 0 | 0 |
| 已知参数直接提交 | 93 | 93 |
| 全量查询再提交 | 391 | 395 |
| 按操作筛选再提交 | 250 | 254 |
| 提交并在完成后查一次 | 188 | 188 |
| 查最近三条 | 189 | 189 |
| 凭原请求编号查一次进行中的工作 | 不支持 | 68 |
| 列已保存的示例入口 | 168 | 168 |
| 样例批量核对 | 488 | 488 |

示例中只有一台远端，首次查询尚未接入云端服务。新增设备状态使该查询多 4 个 Token。实际消耗随设备、服务、名称和详情长度变化。客户端可能携带工具定义，不包含模型回答、其他工具、缓存折扣或第三方操作。这个测试无法判断模型质量变化、真实费用或端到端延迟。

[复测](BUILD.md) · [验证范围](VERIFY.md) · [权限与数据](../SECURITY.md)
