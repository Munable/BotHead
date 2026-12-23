# Windows PowerShell 5.1 / PowerShell 7. Install only in this program's own directory.
[CmdletBinding()]
param([string]$Package)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$exe = Join-Path $root 'BotHead.exe'

function Get-BotHeadVersion([string]$path) {
    $file = Get-Item -LiteralPath $path
    $version = $file.VersionInfo.ProductVersion
    # This exact pre-release was installed as the GPU occupancy hotfix.
    # Keep the canonical version and manifest checks for incoming packages.
    if ($file.FullName -eq $exe -and $version -eq '0.9.4+gpu.1' -and $file.VersionInfo.FileVersion -eq '0.9.4.1') {
        $version = '0.9.4'
    }
    if ($file.VersionInfo.OriginalFilename -ne 'BotHead.dll' -or $version -notmatch '^\d+\.\d+\.\d+$') { throw '不是可识别的 BotHead 版本。' }
    $manifest = [IO.File]::ReadAllText($path + '.sha256').Trim()
    if ($manifest -ne ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash + '  BotHead.exe')) { throw 'BotHead.exe 校验失败。' }
    return [version]$version
}

function Assert-BotHeadIdle {
    foreach ($p in (Get-Process -Name BotHead -ErrorAction SilentlyContinue)) {
        if ($p.Path -eq $exe) { throw '当前目录还有 BotHead 托盘或对话工具在运行。请先等工作完成，再退出这一版后重试。没有关闭任何进程。' }
    }
}

$before = Get-BotHeadVersion $exe
if (!$Package) {
    Add-Type -AssemblyName System.Windows.Forms
    $pick = New-Object System.Windows.Forms.OpenFileDialog
    $pick.Title = '选择可信的新版 Windows 压缩包，保留当前程序位置'
    $pick.Filter = 'BotHead Windows x64|*win-x64.zip'
    try {
        if ($pick.ShowDialog() -ne 'OK') { return }
        $Package = $pick.FileName
    } finally { $pick.Dispose() }
}
$zipPath = (Get-Item -LiteralPath $Package).FullName
if (Test-Path -LiteralPath ($zipPath + '.sha256')) {
    $digest = [IO.File]::ReadAllText($zipPath + '.sha256').Trim().Split(' ')[0]
    if ($digest -ne (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash) { throw '压缩包校验失败。' }
}
Assert-BotHeadIdle
Add-Type -AssemblyName System.IO.Compression.FileSystem
$work = Join-Path $root ('.update-' + [Guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'new'
$backup = Join-Path $work 'previous'
$known = @('BotHead.exe','BotHead.exe.sha256','主机工作台.cmd','本机体验.cmd','电脑与小屏.cmd',
    '开始使用.txt','README.md','SECURITY.md','THIRD_PARTY.md','LICENSE','adapters/Setup.ps1',
    'adapters/colab/requirements.txt','Update-BotHead.ps1','原位更新.cmd')
$files = @{}
function Install-BotHeadUpdate {
    $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $total = 0
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            $total += $entry.Length
            if ($total -gt 512MB -or $files.Count -ge 300 -or $files.ContainsKey($name) -or
                ($name -notin $known -and $name -notmatch '^(?:docs/[\w-]+\.md|docs/images/[\w-]+\.png|licenses/[\w.-]+\.(md|txt))\z')) {
                throw '压缩包含意外文件或文件过大，未更新。'
            }
            $target = Join-Path $root $name
            for ($p = $target; $p -ne $root; $p = [IO.Path]::GetDirectoryName($p)) {
                if (!$p -or !$p.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)) { throw '目标路径异常。' }
                if ((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw '目标含链接，未更新。' }
            }
            $files[$name] = $entry
        }
        foreach ($required in @('BotHead.exe','BotHead.exe.sha256','主机工作台.cmd','adapters/Setup.ps1','docs/START.md')) {
            if (!$files.ContainsKey($required)) { throw '请使用完整的 Windows 发行包。' }
        }
        foreach ($name in $files.Keys) {
            $tmp = Join-Path $stage $name
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($tmp))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($files[$name],$tmp)
        }
    } finally { $zip.Dispose() }
    $after = Get-BotHeadVersion (Join-Path $stage 'BotHead.exe')
    if ($after -le $before) { throw "当前版本 $before，请选择比它更新的版本。" }
    Assert-BotHeadIdle
    if ((Get-BotHeadVersion $exe) -ne $before) { throw '版本已变化，请重新检查。' }
    # Switch the executable last. A lock or write failure restores earlier files.
    $changed = New-Object 'System.Collections.Generic.Stack[string]'
    try {
        foreach ($name in (@($files.Keys | Where-Object { $_ -ne 'BotHead.exe' }) + 'BotHead.exe')) {
            $tmp = Join-Path $stage $name
            $dest = Join-Path $root $name
            $old = Join-Path $backup $name
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
            if ([IO.File]::Exists($dest)) {
                if ((Get-FileHash -LiteralPath $dest).Hash -eq (Get-FileHash -LiteralPath $tmp).Hash) { continue }
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($old))
                [IO.File]::Replace($tmp,$dest,$old)
            } else { [IO.File]::Move($tmp,$dest) }
            $changed.Push($name)
        }
        if ((Get-BotHeadVersion $exe) -ne $after) { throw '更新后校验失败。' }
        # Keep original, unmodified retired launchers in the rollback folder.
        $retired = @{
            '电脑与小屏.cmd' = '2F57691D8E24FD1F491A7FA7A1F4419F9BEB2EFED12A7A778DDD27D0D28BAF16'
            '本机体验.cmd' = '38B53DF00E6DB7417F2251BA49550CE9B380711C494A3EA9F9364789F813314F'
        }
        foreach ($name in $retired.Keys) {
            $dest = Join-Path $root $name
            if ($files.ContainsKey($name) -or ![IO.File]::Exists($dest)) { continue }
            $item = Get-Item -LiteralPath $dest -Force
            if ($item.DirectoryName -ne $root -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (Get-FileHash -LiteralPath $dest).Hash -ne $retired[$name]) { continue }
            $old = [IO.Path]::GetFullPath((Join-Path $backup $name))
            if ([IO.Path]::GetDirectoryName($old) -ne $backup -or !($old.StartsWith(($root + '\'),[StringComparison]::OrdinalIgnoreCase))) { throw '备份路径无效。' }
            [IO.File]::Move($dest,$old)
            $changed.Push($name)
        }
    } catch {
        while ($changed.Count) {
            $name = $changed.Pop()
            $old = Join-Path $backup $name
            $dest = Join-Path $root $name
            if ([IO.File]::Exists($old)) {
                if ([IO.File]::Exists($dest)) { [IO.File]::Replace($old,$dest,(Join-Path $stage $name)) }
                else { [IO.File]::Move($old,$dest) }
            }
            else { [IO.File]::Move($dest,(Join-Path $stage $name)) }
        }
        throw
    }
    Write-Host "BotHead $before → $after。仍从原来的快捷方式启动。"
    Write-Host "旧版备份在 $backup"
}

# Only discard staging files created by this invocation. Never remove the backup.
$gate = [Threading.Mutex]::new($false,'Local\BotHead.InPlaceUpdate')
try {
    try { $held = $gate.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held = $true }
    if (!$held) { throw '另一项更新正在进行。' }
    Install-BotHeadUpdate
} finally {
    if ($held) { $gate.ReleaseMutex() }
    $gate.Dispose()
    if ([IO.Directory]::Exists($stage)) {
        foreach ($name in $files.Keys) {
            $tmp = Join-Path $stage $name
            if ([IO.File]::Exists($tmp)) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
        }
        foreach ($sub in @('docs/images','docs','licenses','adapters/colab','adapters')) {
            try { [IO.Directory]::Delete((Join-Path $stage $sub)) } catch [IO.IOException] {}
        }
        try { [IO.Directory]::Delete($stage) } catch [IO.IOException] {}
        if (![IO.Directory]::Exists($backup)) { try { [IO.Directory]::Delete($work) } catch [IO.IOException] {} }
    }
}
