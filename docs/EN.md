# BotHead 0.9.7 for Windows x64

Keep using your usual AI client on one host. BotHead puts your other computers, the programs they offer and your connected cloud services in one view. The interface is in Chinese. This preview is unsigned. Check the version on the [download page](https://github.com/Munable/BotHead/releases) before following the setup steps. You can also [build from source](BUILD.md).

![Host resource list with sample data](images/resources.png)

## Set up your computers

1. Extract the generic Windows ZIP to a stable folder on your host. Open `BotHead.exe` and select **设为主机** once.
2. Use **设置 → 保存个人安装包** to export a private copy. Extract it on each of your other computers and run **安装 BotHead.exe**. Leave the tray apps running on the same private IPv4 subnet.
3. Go to **我的资源** on the host. Pick a computer with Blender, click **运行**, choose a trusted packed scene and render a few frames. Open the verified output in **使用记录**.

The private installer contains enrollment credentials. Keep the ZIP and extracted files private. Computers running independent generic copies cannot grant each other access just by sharing a network. You can pause new work on a resource computer.

## What the AI can see

Use one `bothead --mcp` registration on the host. The other computers only need their tray apps and relevant programs. The six default tools cover discovery, submission, receipts, cancellation, service queries and authorized changes. The model can query on demand. BotHead handles progress and file transfer without model polling. The default `auto` target uses remote computers only.

A device may have CPU capacity while the GPU is busy. Device status and job confirmations expire independently. Cloud access, last checked facts and observed occupancy are separate. Existing services such as Flow, Colab and Drive still use their original browser, CLI or connector. Native permissions and payment controls remain in force.

## Recover an interrupted submission

Call `task_status` with the original `requestId`. This reads the existing job without scheduling another. A disconnected device or expired execution receipt leaves the job unconfirmed. Reconnect the same computer. The host verifies each file before reporting completion. An unreadable job record blocks new work on the affected computer while preserving readable history. Keep backups. There is no automatic host failover.

## Updating

For 0.9.x, keep the installation path and Windows profile. Back up data, finish active work and exit the tray app and MCP processes using that folder. Copy `Update-BotHead.ps1` from the verified new archive into the old application folder first for the `0.9.4+gpu.1` hotfix. This step is also recommended for 0.9.4 and 0.9.5. Run **原位更新.cmd** and select the full generic Windows ZIP. Preserve the existing private identity.

The public 0.8.x series used a different workspace and permission model. Direct in-place migration from 0.8.x has not been verified. Preserve the old data and check the host, devices and permissions before use.

[Setup](START.md) · [MCP and token measurements](MCP.md) · [Recovery](RECOVERY.md) · [Security](../SECURITY.md) · [Checks](VERIFY.md)
