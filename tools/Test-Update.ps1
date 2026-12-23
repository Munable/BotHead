# Run from PowerShell 7 with two trusted archives. All tests run in a fresh local copy.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OldZip, [Parameter(Mandatory)][string]$NewZip)
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ('BotHead 升级 ' + [Guid]::NewGuid().ToString('N'))
$old = (Get-Item -LiteralPath $OldZip).FullName
$new = (Get-Item -LiteralPath $NewZip).FullName
Expand-Archive -LiteralPath $old -DestinationPath $root
$script = Join-Path $root 'Update-BotHead.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Update-BotHead.ps1') -Destination $script -Force
$exe = Join-Path $root 'BotHead.exe'
$prev = (Get-FileHash -LiteralPath $exe).Hash
$marker = Join-Path $root 'personal.txt'
Set-Content -LiteralPath $marker -Value 'unchanged'
function Get-InstalledSnapshot {
    $items = Get-ChildItem -LiteralPath $root -File -Recurse | Where-Object { $_.FullName -notmatch '\\\.update-' } | Sort-Object FullName
    return ($items | ForEach-Object { $_.FullName + ':' + (Get-FileHash -LiteralPath $_.FullName).Hash }) -join '|'
}
function Assert-Upgrade([string]$zip, [bool]$success, [string]$reason='') {
    $log = & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -STA -File $script -Package $zip 2>&1 | Out-String
    if (($LASTEXITCODE -eq 0) -ne $success -or ($reason -and !$log.Contains($reason))) { throw "Unexpected updater result. $log" }
    if (Get-ChildItem -LiteralPath $root -Directory -Force -Filter '.update-*' | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'new') }) { throw 'Staging left over' }
    if ((Get-Content -LiteralPath $marker) -ne 'unchanged') { throw 'Personal file modified' }
}
$clean = Get-InstalledSnapshot
$psi = [Diagnostics.ProcessStartInfo]::new($exe,'--mcp')
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.RedirectStandardInput = $true
$agent = [Diagnostics.Process]::Start($psi)
try {
    Assert-Upgrade $new $false 'BotHead 托盘'
    if ($agent.HasExited -or (Get-InstalledSnapshot) -ne $clean) { throw 'Running client interrupted' }
    'PASS 1  active MCP client left running'
} finally { $agent.StandardInput.Close(); [void]$agent.WaitForExit(12000); $agent.Dispose() }
$bad = Join-Path $root 'broken.zip'
$zip = [IO.Compression.ZipFile]::Open($bad,'Create')
try { [void]$zip.CreateEntry('../outside.txt') } finally { $zip.Dispose() }
Assert-Upgrade $bad $false '意外文件'
'PASS 2  rejected unexpected archive path'
Set-Content -LiteralPath ($bad+'.sha256') -Value ('0'*64)
Assert-Upgrade $bad $false '压缩包校验失败'
'PASS 3  rejected invalid checksum'
$clean = Get-InstalledSnapshot
$lock = [IO.File]::Open($exe,'Open','Read','Read')
try { Assert-Upgrade $new $false 'Replace' } finally { $lock.Dispose() }
if ((Get-InstalledSnapshot) -ne $clean) { throw 'Rollback changed an installed file' }
'PASS 4  locked executable rolled back every file'
Assert-Upgrade $new $true
$after = (Get-FileHash -LiteralPath $exe).Hash
$history = @(Get-ChildItem -LiteralPath $root -Force -Directory -Filter '.update-*' | ForEach-Object { Join-Path $_.FullName 'previous\BotHead.exe' } | Where-Object { Test-Path -LiteralPath $_ })
if ($prev -eq $after -or $history.Count -ne 1 -or (Get-FileHash -LiteralPath $history[0]).Hash -ne $prev) { throw 'Old version not preserved' }
'PASS 5  same path, new binary, old version backed up'
$clean = Get-InstalledSnapshot
Assert-Upgrade $new $false '更新的版本'
Assert-Upgrade $old $false '更新的版本'
if ((Get-InstalledSnapshot) -ne $clean) { throw 'Downgrade or duplicate install modified files' }
'PASS 6  same release and downgrade refused'
"PASS $root"
exit 0
