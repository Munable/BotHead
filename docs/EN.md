# BotHead for Windows · Quick start

[English](../README.md) · [中文指南](START.md) · [Download v0.9.7](https://github.com/Munable/BotHead/releases/tag/v0.9.7)

This public preview runs on Windows x64. The app is in Chinese. The steps below use the exact button labels you’ll see on screen.

You need two PCs you trust on the same private IPv4 subnet. Use your everyday PC as the **host**. Install Blender on the other PC for the render example. Both PCs need to stay awake with BotHead running in the tray.

## Verify the download

Download [the Windows ZIP](https://github.com/Munable/BotHead/releases/download/v0.9.7/BotHead-0.9.7-win-x64.zip) and its [SHA-256 file](https://github.com/Munable/BotHead/releases/download/v0.9.7/BotHead-0.9.7-win-x64.zip.sha256) from the official release. The executable is unsigned. Run this in PowerShell from the download folder.

```powershell
$zip = 'BotHead-0.9.7-win-x64.zip'
$expected = ((Get-Content -LiteralPath "$zip.sha256" -Raw).Trim() -split '\s+')[0]
(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -eq $expected
```

Continue only if the result is `True` and you trust the source. The hash checks that the file matches the published download.

## Set up the host

1. Extract the whole ZIP into a folder you plan to keep. Open `BotHead.exe` and click **设为主机** (Set as host).
2. Open **设置** (Settings) and choose **保存个人安装包** (Save private installer). Transfer this private ZIP to your other PC.
3. On the other PC, extract the private ZIP and run **安装 BotHead.exe**. Review what will be shared and click **安装并打开** (Install and open).

**Keep the private ZIP and its extracted files private.** They contain credentials for connecting your devices. Two independent copies of the public ZIP do not share an identity.

The host discovers the other PC automatically. Look under **我的资源** (My resources). If it is missing, check that both tray apps are running, the computers can reach each other and Windows allows BotHead on the trusted network. On the other PC, use **本机资源 → 选择程序** to locate an undetected program or **暂停共享** to pause new work.

## Run a first render

On the host, click **运行** (Run) beside the computer with Blender. Select a trusted, packed `.blend` scene and frames 1 through 3. Click **开始运行** (Start).

Open **使用记录** (History) and choose **打开结果** (Open results) when the work finishes. BotHead checks the returned files before marking the work complete. Results live under `.bothead-local/results` beside the selected scene or inside the registered project.

## Use your usual AI client

In **设置 → 原生对话** (Settings → AI clients), check that Codex or Antigravity has a single `bothead` MCP server. For manual setup, use the path to the host’s `BotHead.exe` with the argument `--mcp`. Open a new chat on the host. The other PCs do not need AI clients.

> Show the PCs and services available through BotHead. Check their status only.

Use **设置 → 添加项目** (Add project) for a folder you trust. Selecting one file in the desktop app only shares it for that run. Keep secrets outside shared projects.

> Render frames 1–3 of `shot.blend` from this project on an available remote GPU. Bring the PNGs back here.

Auto-selection only uses eligible remote PCs. The host tracks progress without asking the model to poll. If the chat closes, ask for the most recent jobs or use `task_status` with the original `requestId`. A lost connection leaves the job unconfirmed until the original PC reconnects. Avoid resubmitting it under a new ID.

### Cloud services

> Connect my existing Flow, Colab and Google Drive accounts for this workflow. Check access only. Don’t generate anything or start a runtime.

Your existing browser, CLI or connector handles sign-in and service actions. BotHead remembers the approved use and shows verified readings when available. A verified account or remaining balance alone cannot establish live capacity. Native permissions, billing and sharing controls still apply.

## Updating

For 0.9.x, back up projects and results. Finish active work, exit the tray app and wait for any MCP processes using the folder to close. Keep the same Windows profile and install path.

For **0.9.4+gpu.1**, first copy `Update-BotHead.ps1` from the verified new ZIP into the existing app directory. This step is also recommended for 0.9.4 and 0.9.5. Run **原位更新.cmd** (Update in place) and choose the complete generic Windows ZIP. Keep the original private identity.

The 0.8.x series used different permissions and workspaces. Direct in-place migration from 0.8.x is unverified. Keep the old data and check each device, program and permission before using the new version.

[Current test results](VERIFY.md) · [Back to BotHead](../README.md)

Further technical documentation in Chinese covers [MCP](MCP.md), [service access](CONNECTIONS.md), [recovery](RECOVERY.md), [security](../SECURITY.md) and [building from source](BUILD.md).
