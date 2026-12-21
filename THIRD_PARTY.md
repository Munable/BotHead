# Components and notices

BotHead's own code is released under the [MIT license](LICENSE). Included dependencies retain their own terms. The package graph is in [packages.lock.json](BotHead/packages.lock.json). BotHead is an independent project.

| Included in the Windows application | Upstream and notices |
|---|---|
| .NET 10 Windows Desktop, runtime, Microsoft.Extensions, Microsoft.Extensions.AI.Abstractions, System.Management, diagnostics | Microsoft and .NET contributors. [Runtime](https://github.com/dotnet/runtime), [WPF](https://github.com/dotnet/wpf), [Extensions](https://github.com/dotnet/extensions). [MIT](licenses/dotnet.txt), [Windows desktop](licenses/WindowsDesktop.txt), [runtime notices](licenses/dotnet-notices.txt), [extensions notices](licenses/Extensions-notices.txt), [management notices](licenses/SystemManagement-notices.txt) |
| LibGit2Sharp 0.32.0 | LibGit2Sharp contributors. [Project](https://github.com/libgit2/libgit2sharp), [license](licenses/LibGit2Sharp.md) |
| LibGit2Sharp.NativeBinaries 2.0.324 and libgit2 | libgit2 contributors. [Build sources](https://github.com/libgit2/libgit2sharp.nativebinaries/tree/2b95030f15e55dfe70e9fdbb2b3d304a5c95ad23), [corresponding libgit2 sources](https://github.com/libgit2/libgit2/tree/5853918c4c6a7b12f8becf4bd11ff4362ebb9020), [GPL v2 with linking exception and third-party notices](licenses/libgit2.txt) |
| Google.Apis.Auth, Google.Apis.Core and Google.Apis 1.80.0 | Google LLC and contributors. [Google API client](https://github.com/googleapis/google-api-dotnet-client), [Apache 2.0](licenses/Apache-2.0.txt) |
| ModelContextProtocol.Core 2.5.0 | © Model Context Protocol a Series of LF Projects, LLC. [C# SDK](https://github.com/modelcontextprotocol/csharp-sdk), [Apache 2.0](licenses/Apache-2.0.txt) |
| Newtonsoft.Json 13.0.4 | James Newton-King. [Json.NET](https://github.com/JamesNK/Newtonsoft.Json), [MIT](licenses/Json.NET.md) |

## Separately installed tools

Optional installations use [Setup.ps1](adapters/Setup.ps1). The Windows ZIP provides installer instructions and dependency manifests. Third-party executables for these integrations are acquired separately. Each tool has its own license, updates, login requirements and service terms.

- [Google Colab CLI](https://github.com/googlecolab/google-colab-cli), [uv](https://github.com/astral-sh/uv), [Python](https://www.python.org/). See the [pinned Python packages](adapters/colab/requirements.txt).
- [Google Flow browser MCP by hitjcl](https://github.com/hitjcl/google-flow-mcp) is an independent community integration. It uses a dedicated browser profile. [Node.js](https://nodejs.org/), [Playwright](https://playwright.dev/) and additional dependencies are listed in the [npm lockfile](adapters/flow/package-lock.json).
- [FFmpeg](https://ffmpeg.org/) and ffprobe can use an existing installation or a separately obtained [Windows essentials build](https://www.gyan.dev/ffmpeg/builds/). See the downloaded build's license.
- [Codex](https://github.com/openai/codex) and [Antigravity](https://antigravity.google/) are external clients. Use your own installations and accounts.
