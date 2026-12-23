![BotHead — one host, your other PCs and cloud services](docs/images/bothead.png)

<p align="center">
  <strong>Keep working on one PC while another renders.</strong><br>
  在主机上继续和 AI 对话，让另一台电脑渲染。
</p>

<p align="center">
  <a href="https://github.com/Munable/BotHead/releases/download/v0.9.7/BotHead-0.9.7-win-x64.zip"><strong>Download for Windows x64</strong></a>
  &nbsp; · &nbsp; <a href="docs/EN.md">Quick start</a>
  &nbsp; · &nbsp; <a href="https://github.com/Munable/BotHead/releases/tag/v0.9.7">Release notes</a>
  &nbsp; · &nbsp; <a href="#中文">中文</a>
</p>

**v0.9.7 · Public preview · Chinese interface · [MIT](LICENSE)**

BotHead lets you use your other Windows PCs and check cloud services from Codex or Antigravity. Connect one MCP server on your main PC. Your other PCs only need BotHead and the programs you want to share.

> Render the first three frames of `shot.blend` on a free remote GPU and bring the PNGs back here.

BotHead sends the selected files, tracks the render and verifies each frame on return. You can close the chat and find the results later in **使用记录** (History).

## Try it on two PCs

1. **Choose a host.** [Verify the unsigned ZIP](docs/EN.md#verify-the-download), extract it, open `BotHead.exe` and click **设为主机**.
2. **Connect your other PC.** Choose **设置 → 保存个人安装包** on the host. Install that private copy on your other PC. The PCs discover each other on the same private network.
3. **Try a render.** Open **我的资源** (My resources), click **运行** beside the other PC and choose a trusted, packed Blender scene.

Keep both tray apps running. **Never share the private installer publicly.** It contains device credentials.

## What works today

- **Local network** — Check CPU, GPU and memory use. Run Blender, FFmpeg or file checks. Automatic selection only uses remote PCs.
- **Cloud services** — Check Flow, Colab and Google Drive through your existing browser, CLI or connector. If a service doesn’t report usage, BotHead displays “unknown”.
- **Recovery** — Each job runs on one PC. After a disconnect, the host checks that same PC before continuing. There’s no automatic host failover.

[**Tested on two PCs**](docs/VERIFY.md) · An RTX 4070 host submitted a Blender job over MCP. An RTX 4060 rendered six frames with OptiX. All six came back with matching hashes. Cloud checks were read-only.

<details>
<summary>See the host dashboard · 查看主机界面</summary>

![The host dashboard with sample device and service readings](docs/images/resources.png)

</details>

## 中文

**机器脑壳 · 0.9.7 公开体验版 · Windows x64 · 中文界面**

在常用电脑的 Codex 或 Antigravity 里查看其他电脑的负载、调用 Blender 和 FFmpeg，或核对云服务。只在主机连接一个 MCP，其他电脑无需安装 AI 客户端。

1. [下载通用版和校验文件](https://github.com/Munable/BotHead/releases/tag/v0.9.7)。当前程序未签名，核对后完整解压，打开 `BotHead.exe`，点「设为主机」。
2. 在「设置 → 保存个人安装包」导出副本，装到自己的其他电脑。保持托盘运行，同一私有局域网内会自动发现。**个人安装包含私密凭据，切勿公开。**
3. 在「我的资源」里点「运行」，或在主机对话里说「用空闲的远端显卡试渲前三帧，把结果带回项目」。

**当前实测**　4070 主机提交，4060 用 OptiX 渲染，6 帧全部取回并通过校验。Flow、Colab 和 Google 云盘已通过只读核对。每项工作由一台电脑执行，断线后等待原设备恢复，主机不会自动切换。

[开始使用](docs/START.md) · [短片示例](docs/EXPERIENCE.md) · [云端接入](docs/CONNECTIONS.md) · [MCP](docs/MCP.md) · [故障恢复](docs/RECOVERY.md) · [安全](SECURITY.md) · [构建](docs/BUILD.md) · [第三方许可](THIRD_PARTY.md)
