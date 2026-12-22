# BotHead · One person. A whole AI studio.

Keep working in Codex or Antigravity. Check which PC is free, send a separate task to a trusted peer, and bring back just the file or finding you need. The Windows preview has a Chinese interface.

[Download the Windows x64 preview](https://github.com/Munable/BotHead/releases/latest) · [22-second demo](https://github.com/Munable/BotHead/releases/download/v0.8.0/BotHead-0.8-preview.mp4) · [Source and builds](BUILD.md) · [Security](../SECURITY.md) · [MIT](../LICENSE)

Choose the **win-x64.zip** asset. Version 0.8.3 opens Flow, Flow Music and Google Cloud in your default browser. Restart BotHead and refresh your native client’s tools after an update.

![Windows desktop app showing a sample two-PC studio, with simulated usage and credit data](images/overview.png)

## Try it

1. Verify the ZIP's SHA-256 and extract everything to a permanent directory. Launch **BotHead.exe**. The preview is unsigned.
2. In **原生对话** (Native clients), connect an installed client. Refresh its MCP tools or open a new conversation. BotHead does not require a BotHead account.
3. In **资源与额度** (Resources), enable just the resources you want the assistant to see. Start with local hardware. Try asking “Use BotHead to check capacity. Do not start any jobs.”
4. For shared work, point each PC's **融合工作区** (Workspace) to a separate local working copy and the same trusted SMB directory. Preview changes before syncing. Keep different experiments in separate folders. Record short decisions, results and failed approaches.
5. Optionally pair PCs under **小屏与接管** (Live view and control) and map the same project key on both. Set permissions independently for jobs, viewing and full desktop control. Keep both LAN clients running. Press Esc to return control. An interrupted exclusive task may need to be resumed.

A private Git store on your NAS tracks changed files independently of the project's existing repository. Concurrent changes keep both copies for review. Local deletion does not delete a file elsewhere. File reservations are advisory. One active workspace per profile, up to 12,000 files and 512 MiB per file. Shared media jobs can inspect a clip or retrieve one poster using FFmpeg on a peer, with a 96 MiB input limit. No model turn is required for that job.

Only use trusted peers and private shares. Everyone with access to the share can see its contents and history. Jobs sent to another AI can use that PC’s subscription. Tool output can reach your model provider. Colab and Drive usage readings need separate authorization. For websites, the native client can use a browser extension or Computer Use if available. BotHead opens registered sites without reading cookies, binding projects or submitting requests. Check balances on the service’s own page. No managed relay, macOS client or unattended cloud generation is included.

See the [verification notes](VERIFY.md), [adapter guide](RESOURCES.md) and [component notices](../THIRD_PARTY.md).
